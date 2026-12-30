using NativeScreen.Core;
using NativeScreen.Media;
using NativeScreen.Rendering;

namespace NativeScreen.Export;

public readonly record struct ExportProgress(int Encoded, int Total);

/// <summary>What an export reads. The document is a frozen copy, so editing can continue during the export.</summary>
public sealed record ExportSource(
    ProjectDocument Document,
    string? PackageDirectory,
    RecordingTracksMetadata Tracks,
    double SourceDurationMs,
    double SourceWidth,
    double SourceHeight,
    bool HasCamera,
    IReadOnlyList<CursorSampleEvent> CursorEvents,
    IReadOnlyList<ClickEvent> ClickEvents,
    IReadOnlyList<ShortcutCluster> Shortcuts,
    Task<FaceTrack?>? FaceTrack = null,
    Func<IPersonMaskSource?>? PersonMasks = null,
    bool CameraOnly = false,
    MotionPointSize? PointSize = null,
    Task<IReadOnlyList<double>>? HoverChanges = null,
    Task<PrivateCover?>? PrivateCover = null)
{
    /// <summary>
    /// The size of the exported picture and how it comes about (spec/06 ADR-134). An answer of the HEVC encoder can change it:
    /// <see cref="CodecPasses.CanEncodeAsync"/> gets all of them.
    /// </summary>
    public ExportSizeDetails SizeDetails(ExportSettings settings) => settings.SizeDetails(Document, SourceWidth, SourceHeight, HasCamera, CameraOnly, HevcProbe(settings));

    public (int Width, int Height) OutputSize(ExportSettings settings) => SizeDetails(settings).Output;

    /// <summary>What is known about this PC's HEVC encoder, for settings that make only an HEVC file.</summary>
    public static HevcSizeProbe? HevcProbe(ExportSettings settings) =>
        settings.Format == ExportFormat.Mp4 && settings.Mp4Codec == Mp4CodecOption.H265 ? HevcEncoder.Known : null;
}

/// <summary>The scan for Hide sensitive data or Hide faces failed, so the file would show what should be hidden.</summary>
public sealed class PrivateScanException() : IOException("The recording could not be checked for sensitive data. Try again, or turn off Hide sensitive data and Hide faces.");

/// <summary>
/// Sequential decode, compose, encode on its own thread and its own compositor, so a running export never touches the
/// preview's resources. Back pressure comes from the sink writer: one frame is composed for each one written.
/// </summary>
public sealed class ProjectExporter(ExportSource source)
{
    public Task RunAsync(string path, ExportSettings settings, IProgress<ExportProgress>? progress, CancellationToken cancel) =>
        Task.Factory.StartNew(() => Run(path, settings, progress, cancel), cancel, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>
    /// One composed frame as PNG or JPEG, on its own compositor like a video export. <paramref name="timelineMs"/> picks the
    /// occurrence of a reused source range (ADR-86); without it the first one is used.
    /// </summary>
    public Task ExportStillAsync(string path, double sourceMs, int resolutionHeight, bool jpeg, double? timelineMs = null) => Task.Run(() =>
    {
        var document = source.Document;
        var (width, height) = source.OutputSize(new ExportSettings { ResolutionHeight = resolutionHeight });
        using var compositor = new FrameCompositor();
        using var screen = OpenSequential(source.Tracks.DisplayVideo);
        using var webcam = OpenSequential(source.Tracks.WebcamVideo);
        var faceTrack = WaitForFaceTrack();
        var masks = source.PersonMasks?.Invoke();
        using var ownedMasks = masks as IDisposable;
        var cover = source.PrivateCover?.GetAwaiter().GetResult();
        var layer = compositor.Compose(
            new ComposeRequest
            {
                PrivateCover = cover,
                Document = document,
                Trajectory = Solve(document),
                SourceMs = sourceMs,
                TimelineMs = timelineMs,
                ScreenSource = screen,
                WebcamSource = webcam,
                ScreenWidth = (int)source.SourceWidth,
                ScreenHeight = (int)source.SourceHeight,
                HasCamera = source.HasCamera,
                ExportQuality = true,
                PackageDirectory = source.PackageDirectory,
                Shortcuts = source.Shortcuts,
                FaceTrack = faceTrack,
                PersonMasks = masks,
                CameraOnly = source.CameraOnly
            },
            width,
            height);
        ImageTexture.Save(ImageTexture.ReadBack(compositor.Device, compositor.Context, layer.Texture, width, height), width, height, path, jpeg);
    });

    // Motion runs on edited time: every exported frame passes its timeline time (ADR-86).
    // The cursor is planned around the hover highlights, which may still be scanning (spec/06 ADR-108).
    private PlaybackTrajectorySolver Solve(ProjectDocument document) =>
        new(source.SourceDurationMs, source.CursorEvents, source.ClickEvents, document, source.PointSize, hoverChangeTimesMs: source.HoverChanges?.GetAwaiter().GetResult());

    private PrivateCover? WaitForPrivateCover(CancellationToken cancel) =>
        source.PrivateCover?.WaitAsync(cancel).GetAwaiter().GetResult();

    private void Run(string path, ExportSettings settings, IProgress<ExportProgress>? progress, CancellationToken cancel)
    {
        var document = source.Document;
        var mapper = new NLETimeMapper(document.Timeline.Slices);
        var (width, height) = source.OutputSize(settings);
        var total = ExportPlan.FrameCount(mapper.TotalTimelineDurationMs, settings.Fps);
        var frameMs = 1000.0 / settings.Fps;
        var trajectory = Solve(document);
        // Before the file is created: a scan can still be running, and nothing private may get into the file.
        var cover = WaitForPrivateCover(cancel);

        using var compositor = new FrameCompositor();
        using var screen = OpenSequential(source.Tracks.DisplayVideo);
        using var webcam = OpenSequential(source.Tracks.WebcamVideo);
        var faceTrack = WaitForFaceTrack();
        var masks = source.PersonMasks?.Invoke();
        using var ownedMasks = masks as IDisposable;
        // Everything that can fail comes before the file is created, and the writer cleans up after its own failure.
        using var reader = settings.Format == ExportFormat.Gif ? new TextureReader(compositor.Device, width, height) : null;
        using var converter = settings.Format == ExportFormat.Gif ? null : new GpuNv12Converter(compositor.Device, compositor.Context, width, height);
        var nv12 = new byte[width * height * 3 / 2];
        using var audio = settings.Format == ExportFormat.Gif ? null : OpenAudio(mapper);
        var bitrate = ExportEstimator.TargetMp4Bitrate(settings.Compression, settings.Mp4Codec, width, height, settings.Fps);
        var writer = settings.Format == ExportFormat.Gif
            ? null
            : new VideoFileWriter(path, width, height, settings.Fps, bitrate, settings.Mp4Codec == Mp4CodecOption.H265, fragmented: false, audio is null ? null : AudioMixer.OutputFormat, Tuning(settings));
        var gif = settings.Format == ExportFormat.Gif ? new GifFileWriter(path, width, height, !settings.GifDisableLoop) : null;
        try
        {
            for (var index = 0; index < total; index++)
            {
                cancel.ThrowIfCancellationRequested();
                var timelineMs = index * frameMs;
                var layer = compositor.Compose(
                    new ComposeRequest
                    {
                        PrivateCover = cover,
                        Document = document,
                        Trajectory = trajectory,
                        SourceMs = mapper.SourceTime(timelineMs).SourceMs,
                        TimelineMs = timelineMs,
                        ScreenSource = screen,
                        WebcamSource = webcam,
                        ScreenWidth = (int)source.SourceWidth,
                        ScreenHeight = (int)source.SourceHeight,
                        HasCamera = source.HasCamera,
                        ExportQuality = true,
                        PackageDirectory = source.PackageDirectory,
                        Shortcuts = source.Shortcuts,
                        FaceTrack = faceTrack,
                        PersonMasks = masks,
                        CameraOnly = source.CameraOnly
                    },
                    width,
                    height);
                if (gif is not null)
                {
                    gif.WriteFrame(reader!.Read(compositor.Context, layer.Texture), GifFileWriter.DelayCentiseconds(index, settings.Fps));
                }
                else
                {
                    converter!.Convert(layer.View, nv12);
                    writer!.WriteFrame(nv12, timelineMs, frameMs);
                    audio?.WriteUpTo(writer, timelineMs + frameMs);
                }

                progress?.Report(new ExportProgress(index + 1, total));
            }

            writer?.Finish();
            gif?.Finish();
            writer?.Dispose();
            gif?.Dispose();
        }
        catch
        {
            writer?.Cancel();
            gif?.Cancel();
            throw;
        }
    }

    // Studio keeps one quality instead of one bitrate, as on macOS: a tight average starves the difficult pictures. At 85 the
    // files stay inside the size estimate (spec/06 ADR-129).
    private static VideoEncoderTuning Tuning(ExportSettings settings) =>
        new() { Quality = settings.Compression == ExportCompression.Studio ? 85u : null };

    // Exports wait for the scan, so a sticker is not missing from the start of the video.
    private FaceTrack? WaitForFaceTrack() => source.FaceTrack?.GetAwaiter().GetResult();

    private AudioMixer? OpenAudio(NLETimeMapper mapper)
    {
        if (source.PackageDirectory is null)
        {
            return null;
        }

        var mixer = new AudioMixer(source.Document, source.PackageDirectory, source.Tracks, mapper);
        if (mixer.HasAudio)
        {
            return mixer;
        }

        mixer.Dispose();
        return null;
    }

    private SequentialVideoSource? OpenSequential(string? track)
    {
        if (track is null || source.PackageDirectory is null)
        {
            return null;
        }

        var path = Path.Combine(source.PackageDirectory, "recording", track);
        return File.Exists(path) ? new SequentialVideoSource(path) : null;
    }
}
