using NativeScreen.Core;

namespace NativeScreen.Rendering.Tests;

/// <summary>
/// Wait and progress turn with the timeline time (spec/06 ADR-117), and a cursor kept as a picture is drawn as it was
/// (ADR-116). <c>NS_DUMP_FRAMES</c> writes the frames to look at.
/// </summary>
public sealed class CursorKindRenderingTests
{
    private sealed class OneFrame(VideoFrame frame) : IVideoFrameSource
    {
        public VideoFrame? FrameAt(double sourceMs) => frame;
    }

    private const int Width = 640;
    private const int Height = 360;

    private static ProjectDocument Plain(string themeId)
    {
        var document = new ProjectDocument();
        document.Timeline.Slices = [new ClipSlice { Id = "s", SourceStartMs = 0, SourceEndMs = 4000 }];
        document.Camera.Enabled = false;
        document.Canvas.PaddingRatio = 0;
        document.FrameStyle.BorderRadius = 0;
        document.FrameStyle.Inset.Enabled = false;
        document.FrameStyle.Shadow.Enabled = false;
        document.Background.Type = BackgroundType.Solid;
        document.Background.SolidColor = "#808080";
        document.Motion.MotionBlurIntensity = 0;
        document.Cursor.Scale = 6;
        document.Cursor.VelocityRotationEnabled = false;
        document.Cursor.ThemeId = themeId;
        return document;
    }

    private static byte[] Frame(FrameCompositor compositor, ProjectDocument document, string kind, double timelineMs, string dump, string? package = null)
    {
        var pixels = new byte[1920 * 1080 * 3 / 2];
        pixels.AsSpan(0, 1920 * 1080).Fill(126);
        pixels.AsSpan(1920 * 1080).Fill(128);
        var frame = new VideoFrame(pixels, 1920, 1080, 0);
        IReadOnlyList<CursorSampleEvent> cursor = [new() { T = 0, X = 0.5, Y = 0.5, C = kind }, new() { T = 4000, X = 0.5, Y = 0.5, C = kind }];
        var trajectory = new PlaybackTrajectorySolver(4000, cursor, [], document);
        var layer = compositor.Compose(
            new ComposeRequest
            {
                Document = document,
                Trajectory = trajectory,
                SourceMs = timelineMs,
                TimelineMs = timelineMs,
                ScreenSource = new OneFrame(frame),
                ScreenWidth = 1920,
                ScreenHeight = 1080,
                ExportQuality = true,
                PackageDirectory = package
            },
            Width,
            Height);
        var image = ImageTexture.ReadBack(compositor.Device, compositor.Context, layer.Texture, Width, Height);
        if (Environment.GetEnvironmentVariable("NS_DUMP_FRAMES") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            ImageTexture.Save(image, Width, Height, Path.Combine(folder, dump + ".png"), false);
        }

        return image;
    }

    private static int Differing(byte[] a, byte[] b)
    {
        var count = 0;
        for (var i = 0; i < a.Length; i += 4)
        {
            if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 24)
            {
                count++;
            }
        }

        return count;
    }

    [Theory]
    [InlineData("classic", "wait")]
    [InlineData("rounded", "progress")]
    [InlineData("pixel", "wait")]
    public void TheRingTurnsOncePerSecond(string themeId, string kind)
    {
        using var compositor = new FrameCompositor();
        var document = Plain(themeId);
        var start = Frame(compositor, document, kind, 0, $"spinner-{themeId}-{kind}-0");
        var eighth = Frame(compositor, document, kind, 125, $"spinner-{themeId}-{kind}-125");
        var round = Frame(compositor, document, kind, 1000, $"spinner-{themeId}-{kind}-1000");

        Assert.True(Differing(start, eighth) > 50, "the ring did not move");
        Assert.True(Differing(start, round) < 5, "a whole turn should land where it started");
    }

    [Fact]
    public void ARecordedPictureIsDrawnUnlessTurnedOff()
    {
        var package = Directory.CreateTempSubdirectory("ns-recorded-cursor-");
        try
        {
            // A 16 × 16 red square with its tip at the top left, 16 points on screen.
            var telemetry = Path.Combine(package.FullName, "recording", "telemetry");
            Directory.CreateDirectory(Path.Combine(telemetry, RecordedCursorImageIndex.FolderName));
            var bgra = new byte[16 * 16 * 4];
            for (var i = 0; i < bgra.Length; i += 4)
            {
                bgra[i + 2] = 255;
                bgra[i + 3] = 255;
            }

            var id = RecordedCursorImageIndex.Signature(bgra, 16);
            var file = $"{RecordedCursorImageIndex.FolderName}/{id}.png";
            File.WriteAllBytes(Path.Combine(telemetry, file), PngFile.Encode(bgra, 16, 16));
            var index = new RecordedCursorImageIndex { Images = [new RecordedCursorImage { Id = id, File = file, Hotspot01 = Point01.Zero, PointWidth = 16, PointHeight = 16 }] };
            File.WriteAllText(Path.Combine(telemetry, RecordedCursorImageIndex.FileName), ProjectJson.Serialize(index));

            using var compositor = new FrameCompositor();
            var document = Plain("classic");
            var kept = Frame(compositor, document, RecordedCursorImageIndex.KindPrefix + id, 500, "recorded-kept", package.FullName);
            document.Cursor.KeepRecordedCursors = false;
            var arrow = Frame(compositor, document, RecordedCursorImageIndex.KindPrefix + id, 500, "recorded-off", package.FullName);

            // Red starts at the tip (the middle of the frame) and goes right and down; the arrow has no red.
            static bool Red(byte[] image, int x, int y) => image[(y * Width + x) * 4 + 2] > 200 && image[(y * Width + x) * 4 + 1] < 60;
            Assert.True(Red(kept, Width / 2 + 4, Height / 2 + 4));
            Assert.False(Red(kept, Width / 2 - 4, Height / 2 - 4));
            Assert.False(Red(arrow, Width / 2 + 4, Height / 2 + 4));
        }
        finally
        {
            package.Delete(recursive: true);
        }
    }

    [Fact]
    public void NoCursorOnScreenDrawsNothing()
    {
        var package = Directory.CreateTempSubdirectory("ns-hidden-cursor-");
        try
        {
            // What the Windows recorder writes when no cursor is showing (spec/06 ADR-118): one clear pixel.
            var telemetry = Path.Combine(package.FullName, "recording", "telemetry");
            Directory.CreateDirectory(Path.Combine(telemetry, RecordedCursorImageIndex.FolderName));
            var clear = new byte[4];
            var id = RecordedCursorImageIndex.Signature(clear, 1);
            var file = $"{RecordedCursorImageIndex.FolderName}/{id}.png";
            File.WriteAllBytes(Path.Combine(telemetry, file), PngFile.Encode(clear, 1, 1));
            var index = new RecordedCursorImageIndex { Images = [new RecordedCursorImage { Id = id, File = file, Hotspot01 = Point01.Zero, PointWidth = 1, PointHeight = 1 }] };
            File.WriteAllText(Path.Combine(telemetry, RecordedCursorImageIndex.FileName), ProjectJson.Serialize(index));

            using var compositor = new FrameCompositor();
            var document = Plain("classic");
            var hidden = Frame(compositor, document, RecordedCursorImageIndex.KindPrefix + id, 500, "hidden", package.FullName);
            var arrow = Frame(compositor, document, "arrow", 500, "hidden-arrow", package.FullName);
            document.Cursor.Hidden = true;
            var none = Frame(compositor, document, "arrow", 500, "hidden-off", package.FullName);

            Assert.True(Differing(arrow, none) > 50, "the arrow should show");
            Assert.True(Differing(hidden, none) < 5, "no cursor should be drawn");
        }
        finally
        {
            package.Delete(recursive: true);
        }
    }
}
