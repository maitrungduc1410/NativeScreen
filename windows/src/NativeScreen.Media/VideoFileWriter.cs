using System.Runtime.InteropServices;
using Vortice.MediaFoundation;

namespace NativeScreen.Media;

/// <summary>
/// H.264 or HEVC in MP4 through IMFSinkWriter, hardware transforms enabled, BT.709 limited tags.
/// Fragmented output (recordings) survives a crash; plain output (exports) is written on Finish.
/// </summary>
public sealed class VideoFileWriter : IDisposable
{
    private const uint Bt709Primaries = 2;
    private const uint Bt709Transfer = 5;
    private const uint Bt709Matrix = 1;
    private const uint NominalRange16To235 = 2;
    private const double GopSeconds = 2;
    private const uint H264BaselineProfile = 66;
    private const int MaximumVideoBacklog = 30;

    /// <summary>MF_E_TOPO_CODEC_NOT_FOUND: this PC has no encoder for the codec at this size.</summary>
    public const int CodecNotFound = unchecked((int)0xC00D5212);

    private readonly IMFSinkWriter writer;
    private readonly DecodeAccelerator? accelerator;
    private readonly int videoStream;
    private readonly int audioStream = -1;
    private readonly string path;
    private readonly int frameBytes;
    private bool finished;
    private bool failed;

    // The newest video frame, written once the next one arrives (see WriteFrame).
    private IMFSample? pendingVideo;

    /// <summary>
    /// Recordings set this: a failed write is reported here once and later samples are dropped, and the file keeps its
    /// complete fragments. Without it a failed write throws, as an export needs.
    /// </summary>
    public Action<string>? WriteFailed { get; set; }

    public VideoFileWriter(string path, int width, int height, int fps, int bitrate, bool hevc, bool fragmented, AudioFormat? audio = null, VideoEncoderTuning? tuning = null)
    {
        if (width % 2 != 0 || height % 2 != 0)
        {
            throw new ArgumentException("NV12 needs even dimensions.");
        }

        this.path = path;
        frameBytes = width * height * 3 / 2;
        MediaFoundationRuntime.EnsureStarted();
        using var attributes = MediaFactory.MFCreateAttributes(4);
        // NS_NO_HEVC=1 plays a PC whose graphics card has no HEVC encoder.
        var hardware = tuning?.Hardware != false && !(hevc && Environment.GetEnvironmentVariable("NS_NO_HEVC") == "1");
        attributes.Set(SinkWriterAttributeKeys.ReadwriteEnableHardwareTransforms, hardware);
        accelerator = hardware ? DecodeAccelerator.TryCreate() : null;
        if (accelerator is not null)
        {
            attributes.Set(SinkWriterAttributeKeys.D3DManager, accelerator.Manager);
        }

        if (fragmented)
        {
            attributes.Set(TranscodeAttributeKeys.TranscodeContainertype, TranscodeContainerTypeGuids.Fmpeg4);
            // A live source cannot wait for the encoder. MF_SINK_WRITER_DISABLE_THROTTLING.
            attributes.Set(new Guid("08B845D8-2B74-4AFE-9D53-BE16D2D5AE4F"), true);
        }

        try
        {
            writer = MediaFactory.MFCreateSinkWriterFromURL(path, null, attributes);
        }
        catch
        {
            accelerator?.Dispose();
            throw;
        }

        try
        {
            (videoStream, audioStream) = AddStreams(width, height, fps, bitrate, hevc, fragmented, audio, tuning);
            writer.BeginWriting();
        }
        catch
        {
            // Nobody gets this object, so nobody could close it: the file would stay open until a collection.
            Cancel();
            throw;
        }
    }

    private (int Video, int Audio) AddStreams(int width, int height, int fps, int bitrate, bool hevc, bool fragmented, AudioFormat? audio, VideoEncoderTuning? tuning)
    {
        using var output = MediaFactory.MFCreateMediaType();
        output.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        output.Set(MediaTypeAttributeKeys.Subtype, hevc ? VideoFormats.Hevc : VideoFormats.H264);
        output.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)bitrate);
        output.Set(MediaTypeAttributeKeys.FrameSize, Pack(width, height));
        output.Set(MediaTypeAttributeKeys.FrameRate, Pack(fps, 1));
        output.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pack(1, 1));
        output.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
        output.Set(MediaTypeAttributeKeys.MaxKeyframeSpacing, (uint)(fps * GopSeconds));
        if (fragmented && !hevc)
        {
            // No B-frames: with reordering, a clip with gaps between frames reads back with each frame at the next one's time.
            output.Set(MediaTypeAttributeKeys.Mpeg2Profile, H264BaselineProfile);
        }
        else if (!hevc && tuning is not null)
        {
            output.Set(MediaTypeAttributeKeys.Mpeg2Profile, tuning.Profile);
        }

        SetBt709(output);
        var video = writer.AddStream(output);

        using var input = MediaFactory.MFCreateMediaType();
        input.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        input.Set(MediaTypeAttributeKeys.Subtype, VideoFormats.Nv12);
        input.Set(MediaTypeAttributeKeys.FrameSize, Pack(width, height));
        input.Set(MediaTypeAttributeKeys.FrameRate, Pack(fps, 1));
        input.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pack(1, 1));
        input.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)VideoInterlaceMode.Progressive);
        input.Set(MediaTypeAttributeKeys.DefaultStride, (uint)width);
        SetBt709(input);
        using var encoder = tuning?.CreateParameters();
        try
        {
            writer.SetInputMediaType(video, input, encoder);
        }
        catch (SharpGen.Runtime.SharpGenException exception) when (encoder is not null && exception.HResult != CodecNotFound)
        {
            // An encoder that refuses the parameters still works with its own defaults.
            writer.SetInputMediaType(video, input, null);
        }

        var sound = -1;

        if (audio is { } format)
        {
            using var aac = MediaFactory.MFCreateMediaType();
            aac.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
            aac.Set(MediaTypeAttributeKeys.Subtype, AudioFormats.Aac);
            aac.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)format.SampleRate);
            aac.Set(MediaTypeAttributeKeys.AudioNumChannels, (uint)format.Channels);
            aac.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
            aac.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, (uint)(format.BitsPerSecond / 8));
            sound = writer.AddStream(aac);
            using var pcm = format.CreatePcmType();
            writer.SetInputMediaType(sound, pcm, null);
        }

        return (video, sound);
    }

    /// <summary>Video samples given to the writer and not yet encoded. Null when the writer cannot say.</summary>
    public long? VideoBacklog
    {
        get
        {
            lock (writer)
            {
                if (finished || failed)
                {
                    return 0;
                }

                return ReadBacklog();
            }
        }
    }

    // The wrapper leaves the structure's size at zero, which the call refuses. GetStatistics is the 14th entry of IMFSinkWriter.
    private unsafe long? ReadBacklog()
    {
        var statistics = new SinkWriterStatistics { Cb = sizeof(SinkWriterStatistics) };
        var getStatistics = (delegate* unmanaged[Stdcall]<nint, int, SinkWriterStatistics*, int>)(*(nint**)writer.NativePointer)[13];
        if (getStatistics(writer.NativePointer, videoStream, &statistics) < 0)
        {
            return null;
        }

        return (long)statistics.NumSamplesReceived - (long)statistics.NumSamplesEncoded;
    }

    /// <summary>A live recording turns throttling off, so nothing else bounds the encoder's queue, at up to 12 MB a frame.</summary>
    public bool IsVideoBacklogged => VideoBacklog > MaximumVideoBacklog;

    /// <summary>Tightly packed NV12: width × height luma, then interleaved chroma.</summary>
    public void WriteFrame(ReadOnlySpan<byte> nv12, double presentationMs, double durationMs)
    {
        if (nv12.Length < frameBytes)
        {
            throw new ArgumentException("Frame is smaller than the configured size.");
        }

        // Each frame is held until the next one comes and then written with the real time between them. A fragmented file
        // has no decode time per fragment, so its times are the sum of the durations: MF takes a duration from the next
        // sample's time, but for the last frame of a fragment it uses the duration given here. A recording sends frames only
        // when the screen changes (and repeats them every 250 ms), so a fragment ending on a still moment lost up to 233 ms
        // and the rest of the video ran ahead of the cursor (spec/06 ADR-110).
        lock (writer)
        {
            if (finished || failed)
            {
                return;
            }

            var sample = SinkWriterSamples.Create(nv12[..frameBytes], presentationMs, durationMs);
            if (pendingVideo is { } previous)
            {
                previous.SampleDuration = Math.Max(1, sample.SampleTime - previous.SampleTime);
                WritePending(previous);
            }

            pendingVideo = sample;
        }
    }

    // Called with the writer locked.
    private void WritePending(IMFSample sample)
    {
        try
        {
            writer.WriteSample(videoStream, sample);
        }
        catch (SharpGen.Runtime.SharpGenException exception) when (WriteFailed is not null)
        {
            failed = true;
            WriteFailed($"0x{exception.HResult:X8}");
        }
        finally
        {
            sample.Dispose();
            if (ReferenceEquals(sample, pendingVideo))
            {
                pendingVideo = null;
            }
        }
    }

    /// <summary>Interleaved 16-bit PCM in the format given at construction.</summary>
    public void WriteAudio(ReadOnlySpan<byte> pcm, double presentationMs, double durationMs)
    {
        if (audioStream >= 0 && pcm.Length > 0)
        {
            Write(audioStream, pcm, presentationMs, durationMs);
        }
    }

    public void Finish()
    {
        lock (writer)
        {
            if (pendingVideo is { } last && !failed)
            {
                WritePending(last);
            }

            if (!finished && !failed)
            {
                finished = true;
                writer.Finalize();
            }
        }
    }

    /// <summary>Stops immediately and removes the partial file.</summary>
    public void Cancel()
    {
        finished = true;
        pendingVideo?.Dispose();
        pendingVideo = null;
        writer.Dispose();
        accelerator?.Dispose();
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public void Dispose()
    {
        if (!finished)
        {
            Finish();
        }

        writer.Dispose();
        accelerator?.Dispose();
    }

    private void Write(int stream, ReadOnlySpan<byte> data, double presentationMs, double durationMs)
    {
        // Screen and system audio arrive on different threads; a sample must not be written after Finish.
        lock (writer)
        {
            if (finished || failed)
            {
                return;
            }

            try
            {
                SinkWriterSamples.Write(writer, stream, data, presentationMs, durationMs);
            }
            catch (SharpGen.Runtime.SharpGenException exception) when (WriteFailed is not null)
            {
                failed = true;
                WriteFailed($"0x{exception.HResult:X8}");
            }
        }
    }

    private static void SetBt709(IMFMediaType type)
    {
        type.Set(MediaTypeAttributeKeys.VideoPrimaries, Bt709Primaries);
        type.Set(MediaTypeAttributeKeys.TransferFunction, Bt709Transfer);
        type.Set(MediaTypeAttributeKeys.YuvMatrix, Bt709Matrix);
        type.Set(MediaTypeAttributeKeys.VideoNominalRange, NominalRange16To235);
    }

    private static ulong Pack(int high, int low) => ((ulong)high << 32) | (uint)low;
}

/// <summary>
/// What an export asks of the encoder beyond size and bitrate. The rate control is always named: left to its default, one
/// GPU vendor's HEVC encoder writes pictures no player can decode, and its H.264 encoder takes twice the bitrate
/// (spec/06 ADR-129). A recording passes none and keeps the encoder's defaults.
/// </summary>
public sealed record VideoEncoderTuning
{
    private const uint H264HighProfile = 100;
    private const uint UnconstrainedVbrMode = 2;
    private const uint QualityMode = 3;

    // CODECAPI_AVEncCommonRateControlMode and CODECAPI_AVEncCommonQuality.
    private static readonly Guid RateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    private static readonly Guid CommonQuality = new("fcbf57a3-7ea5-4b0c-9644-69b40c39c391");

    /// <summary>H.264 profile; HEVC has only Main here.</summary>
    public uint Profile { get; init; } = H264HighProfile;

    /// <summary>1 to 100: constant quality, difficult pictures take what they need. Null: the average bitrate.</summary>
    public uint? Quality { get; init; }

    /// <summary>False uses the software encoder, to compare the two.</summary>
    public bool Hardware { get; init; } = true;

    internal IMFAttributes CreateParameters()
    {
        var attributes = MediaFactory.MFCreateAttributes(2);
        attributes.Set(RateControlMode, Quality is null ? UnconstrainedVbrMode : QualityMode);
        if (Quality is { } quality)
        {
            attributes.Set(CommonQuality, quality);
        }

        return attributes;
    }
}

internal static class SinkWriterSamples
{
    public static void Write(IMFSinkWriter writer, int stream, ReadOnlySpan<byte> data, double presentationMs, double durationMs)
    {
        using var sample = Create(data, presentationMs, durationMs);
        writer.WriteSample(stream, sample);
    }

    /// <summary>A sample holding a copy of <paramref name="data"/>; the caller disposes it.</summary>
    public static unsafe IMFSample Create(ReadOnlySpan<byte> data, double presentationMs, double durationMs)
    {
        using var buffer = MediaFactory.MFCreateMemoryBuffer(data.Length);
        buffer.Lock(out var pointer, out _, out _);
        data.CopyTo(new Span<byte>((void*)pointer, data.Length));
        buffer.Unlock();
        buffer.CurrentLength = data.Length;
        var sample = MediaFactory.MFCreateSample();
        sample.AddBuffer(buffer);
        sample.SampleTime = (long)(presentationMs * 10_000);
        sample.SampleDuration = (long)(durationMs * 10_000);
        return sample;
    }
}

internal static class MediaFoundationRuntime
{
    private static int started;

    /// <summary>Started once per process and never shut down: sessions can outlive any single window.</summary>
    public static void EnsureStarted()
    {
        if (Interlocked.Exchange(ref started, 1) == 0)
        {
            MediaFactory.MFStartup();
        }
    }
}

public readonly record struct AudioFormat(int SampleRate, int Channels, int BitsPerSecond)
{
    internal IMFMediaType CreatePcmType()
    {
        var pcm = MediaFactory.MFCreateMediaType();
        pcm.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
        pcm.Set(MediaTypeAttributeKeys.Subtype, AudioFormats.Pcm);
        pcm.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)SampleRate);
        pcm.Set(MediaTypeAttributeKeys.AudioNumChannels, (uint)Channels);
        pcm.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
        pcm.Set(MediaTypeAttributeKeys.AudioBlockAlignment, (uint)(Channels * 2));
        pcm.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, (uint)(SampleRate * Channels * 2));
        return pcm;
    }
}
