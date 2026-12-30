using NativeScreen.Core;
using NativeScreen.Export;
using NativeScreen.Media;

namespace NativeScreen.Rendering.Tests;

/// <summary>What an export does with a codec this PC may not have, and what the encoder's settings give (spec/06 ADR-129).</summary>
public sealed class ExportCodecTests : IDisposable
{
    private const int Width = 1280;
    private const int Height = 720;
    private readonly string directory = Directory.CreateTempSubdirectory("ns-codec-").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    private static ExportSettings Both => new() { Mp4Codec = Mp4CodecOption.Both };

    // Detail everywhere, moving, so a broken picture cannot pass for a flat one.
    private static byte[] Picture(int index)
    {
        var nv12 = new byte[Width * Height * 3 / 2];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                nv12[y * Width + x] = (byte)(((x + index * 3) / 6 + y / 9) % 3 == 0 ? 200 : 40);
            }
        }

        nv12.AsSpan(Width * Height).Fill(128);
        return nv12;
    }

    [Theory]
    [InlineData(false, 85)]
    [InlineData(false, null)]
    [InlineData(true, 85)]
    [InlineData(true, null)]
    public async Task EveryEncoderSettingWritesAReadablePicture(bool hevc, int? quality)
    {
        if (hevc && !await HevcEncoder.IsAvailableAsync(Width, Height, 30))
        {
            return;
        }

        var file = Path.Combine(directory, "out.mp4");
        using (var writer = new VideoFileWriter(file, Width, Height, 30, 6_000_000, hevc, fragmented: false, null, new VideoEncoderTuning { Quality = (uint?)quality }))
        {
            for (var index = 0; index < 40; index++)
            {
                writer.WriteFrame(Picture(index), index * 1000.0 / 30, 1000.0 / 30);
            }

            writer.Finish();
        }

        using var reader = Open(file, hevc);
        if (reader is null)
        {
            return;
        }

        var count = 0;
        while (reader.ReadNext() is { } frame)
        {
            var expected = Picture(count++);
            var difference = 0L;
            for (var index = 0; index < Width * Height; index++)
            {
                difference += Math.Abs(expected[index] - frame.Nv12[index]);
            }

            Assert.True(difference / (double)(Width * Height) < 12, $"frame {count}: mean difference {difference / (double)(Width * Height):F1}");
        }

        Assert.Equal(40, count);
    }

    /// <summary>Null when Windows has no HEVC decoder (an optional Store extension): the picture cannot be checked then, only that it was written.</summary>
    private static VideoFileReader? Open(string file, bool hevc)
    {
        try
        {
            return new VideoFileReader(file);
        }
        catch (SharpGen.Runtime.SharpGenException exception) when (hevc && exception.HResult == VideoFileWriter.CodecNotFound)
        {
            return null;
        }
    }

    [Fact]
    public void AWriterThatCannotStartLeavesNoFileBehind()
    {
        var file = Path.Combine(directory, "none.mp4");

        // No encoder takes a picture this large.
        Assert.ThrowsAny<SharpGen.Runtime.SharpGenException>(() => new VideoFileWriter(file, 32_768, 32_768, 30, 6_000_000, true, false, AudioMixer.OutputFormat, new VideoEncoderTuning { Hardware = false }));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task AFailingHevcPassKeepsTheH264File()
    {
        var path = Path.Combine(directory, "clip.mp4");
        var codecs = new List<Mp4CodecOption>();
        var failure = await CodecPasses.RunAsync(path, Both, (file, settings, _) =>
        {
            codecs.Add(settings.Mp4Codec);
            File.WriteAllText(file, "partial");
            return settings.Mp4Codec == Mp4CodecOption.H265 ? Task.FromException(new InvalidOperationException("no encoder")) : Task.CompletedTask;
        }, CancellationToken.None);
        Assert.Equal("no encoder", failure?.Message);
        Assert.Equal([Mp4CodecOption.H264, Mp4CodecOption.H265], codecs);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(ExportArtifacts.CompanionPath(path)));
    }

    [Fact]
    public async Task AFailingH264PassAStopAndAFullDiskAreStillErrors()
    {
        var path = Path.Combine(directory, "clip.mp4");
        await Assert.ThrowsAsync<InvalidOperationException>(() => CodecPasses.RunAsync(path, Both, (_, _, _) => Task.FromException(new InvalidOperationException()), CancellationToken.None));
        await Assert.ThrowsAsync<OperationCanceledException>(() => CodecPasses.RunAsync(path, Both, (_, _, pass) => pass == 0 ? Task.CompletedTask : Task.FromException(new OperationCanceledException()), CancellationToken.None));
        var full = new IOException("full", unchecked((int)0x80070070));
        Assert.Same(full, await Assert.ThrowsAsync<IOException>(() => CodecPasses.RunAsync(path, Both, (_, _, pass) => pass == 0 ? Task.CompletedTask : Task.FromException(full), CancellationToken.None)));
    }

    [Fact]
    public async Task OnlyHevcIsChecked()
    {
        Assert.True(await CodecPasses.CanEncodeAsync(new ExportSettings(), () => (1920, 1080)));
        Assert.True(await CodecPasses.CanEncodeAsync(new ExportSettings { Format = ExportFormat.Gif, Mp4Codec = Mp4CodecOption.H265 }, () => (1920, 1080)));
        Assert.False(await HevcEncoder.IsAvailableAsync(32_768, 32_768, 30));
        Assert.False(HevcEncoder.Known(32_768, 32_768, 30));
    }

    [Fact]
    public async Task ASizeThatShrinksAfterANoIsTriedAgain()
    {
        var sizes = new Queue<(int, int)>([(32_768, 32_768), (32_766, 32_766), (32_766, 32_766)]);
        Assert.False(await CodecPasses.CanEncodeAsync(new ExportSettings { Mp4Codec = Mp4CodecOption.H265 }, sizes.Dequeue));
        Assert.Empty(sizes);
    }
}
