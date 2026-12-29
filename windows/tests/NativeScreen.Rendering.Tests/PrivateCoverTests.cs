using NativeScreen.Core;
using NativeScreen.Export;

namespace NativeScreen.Rendering.Tests;

/// <summary>Hide sensitive data and Hide faces in the picture (spec/06 ADR-127).</summary>
public sealed class PrivateCoverTests
{
    private const int Width = 1920;
    private const int Height = 1080;

    private sealed class OneFrame(VideoFrame frame) : IVideoFrameSource
    {
        public VideoFrame? FrameAt(double sourceMs) => frame;
    }

    // Letters are about this coarse: 6-pixel blocks of black and white.
    private static VideoFrame Page(double ms = 100)
    {
        var pixels = new byte[Width * Height * 3 / 2];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                pixels[y * Width + x] = ((x / 6 * 7919 + y / 6 * 104729) % 13) < 6 ? (byte)30 : (byte)220;
            }
        }

        pixels.AsSpan(Width * Height).Fill(128);
        return new VideoFrame(pixels, Width, Height, ms);
    }

    private static PrivateRegion At(double x, double y, double width, double height, double startMs = 0, double endMs = 1000) =>
        new() { StartMs = startMs, EndMs = endMs, Points = [[startMs, x, y, width, height]] };

    private static byte[] Compose(PrivateCover? cover, Action<ProjectDocument>? change = null, bool cameraOnly = false, VideoFrame? frame = null, double sourceMs = 100)
    {
        using var compositor = new FrameCompositor();
        var document = new ProjectDocument();
        document.Canvas.PaddingRatio = 0;
        document.FrameStyle.BorderRadius = 0;
        change?.Invoke(document);
        var layer = compositor.Compose(
            new ComposeRequest
            {
                Document = document,
                Trajectory = new PlaybackTrajectorySolver(1000, [], [], document),
                SourceMs = sourceMs,
                ScreenSource = new OneFrame(frame ?? Page()),
                ScreenWidth = Width,
                ScreenHeight = Height,
                CameraOnly = cameraOnly,
                PrivateCover = cover
            },
            Width,
            Height);
        return ImageTexture.ReadBack(compositor.Device, compositor.Context, layer.Texture, Width, Height);
    }

    private static int Contrast(byte[] pixels, double x, double y, double width, double height)
    {
        var (low, high) = (255, 0);
        for (var row = (int)(y * Height); row < (int)((y + height) * Height); row++)
        {
            for (var column = (int)(x * Width); column < (int)((x + width) * Width); column++)
            {
                var value = pixels[(row * Width + column) * 4 + 1];
                (low, high) = (Math.Min(low, value), Math.Max(high, value));
            }
        }

        return high - low;
    }

    private static bool Same(byte[] a, byte[] b, double x, double y, double width, double height)
    {
        for (var row = (int)(y * Height); row < (int)((y + height) * Height); row++)
        {
            var at = (row * Width + (int)(x * Width)) * 4;
            var count = (int)(width * Width) * 4;
            if (!a.AsSpan(at, count).SequenceEqual(b.AsSpan(at, count)))
            {
                return false;
            }
        }

        return true;
    }

    [Fact]
    public void TextIsUnreadableInItsBoxesAndUntouchedAround()
    {
        var plain = Compose(null);
        var covered = Compose(new PrivateCover([At(0.1, 0.1, 0.2, 0.03), At(0.6, 0.8, 0.3, 0.04)], null));
        Assert.True(Contrast(plain, 0.11, 0.105, 0.18, 0.02) > 150);
        Assert.InRange(Contrast(covered, 0.11, 0.105, 0.18, 0.02), 0, 25);
        Assert.InRange(Contrast(covered, 0.61, 0.805, 0.28, 0.03), 0, 25);
        Assert.True(Same(plain, covered, 0, 0, 1, 0.098));
        Assert.True(Same(plain, covered, 0, 0.135, 1, 0.66));
        Assert.True(Same(plain, covered, 0.302, 0.1, 0.69, 0.03));
    }

    [Fact]
    public void AFaceIsACircle()
    {
        var plain = Compose(null);
        // 0.2 of the height is 216 pixels, and as many are 0.1125 of the width.
        var covered = Compose(new PrivateCover(null, [At(0.4, 0.4, 0.1125, 0.2)]));
        Assert.InRange(Contrast(covered, 0.44, 0.47, 0.03, 0.06), 0, 60);
        Assert.True(Same(plain, covered, 0.4, 0.4, 0.012, 0.02));
        Assert.False(Same(plain, covered, 0.45, 0.4, 0.012, 0.02));
    }

    [Fact]
    public void TheVideoFrameOnScreenDecidesNotTheTimeAskedFor()
    {
        // The frame of 300 ms is still shown at 420 ms, when the line has already left.
        var cover = new PrivateCover([At(0.1, 0.1, 0.2, 0.03, 0, 400)], null);
        Assert.InRange(Contrast(Compose(cover, frame: Page(300), sourceMs: 420), 0.11, 0.105, 0.18, 0.02), 0, 25);
        Assert.True(Contrast(Compose(cover, frame: Page(420), sourceMs: 420), 0.11, 0.105, 0.18, 0.02) > 150);
    }

    [Fact]
    public void AnEmptyResultChangesNothing() => Assert.Equal(Compose(null), Compose(new PrivateCover([], [])));

    [Theory]
    [InlineData(false, 0.7)]
    [InlineData(true, 0.1)]
    public void ACameraOnlyPictureIsCoveredWhereItIsDrawn(bool mirror, double x)
    {
        // The scan saw the text at the left. Without `Mirror` the picture is drawn turned around (spec/07 Pass 2).
        var cover = new PrivateCover([At(0.1, 0.4, 0.2, 0.04)], null);
        void Change(ProjectDocument document) => document.Camera.Mirror = mirror;
        var plain = Compose(null, Change, cameraOnly: true);
        var covered = Compose(cover, Change, cameraOnly: true);
        Assert.InRange(Contrast(covered, x + 0.01, 0.41, 0.18, 0.02), 0, 25);
        Assert.True(Same(plain, covered, 0.8 - x + 0.002, 0.4, 0.19, 0.04));
    }

    [Fact]
    public async Task AnExportWaitsForTheScanAndFailsWithIt()
    {
        var directory = Directory.CreateTempSubdirectory("ns-private-").FullName;
        try
        {
            var output = Path.Combine(directory, "out.mp4");
            var scan = new TaskCompletionSource<PrivateCover?>();
            var source = new ExportSource(new ProjectDocument(), null, new RecordingTracksMetadata(), 500, Width, Height, false, [], [], [], PrivateCover: scan.Task);
            var export = new ProjectExporter(source).RunAsync(output, new ExportSettings { Fps = 30, ResolutionHeight = 720 }, null, CancellationToken.None);
            Assert.NotSame(export, await Task.WhenAny(export, Task.Delay(300)));
            scan.SetException(new PrivateScanException());
            await Assert.ThrowsAsync<PrivateScanException>(() => export);
            Assert.False(File.Exists(output));

            // Cancelling does not wait for the scan.
            using var cancel = new CancellationTokenSource();
            var waiting = new ProjectExporter(source with { PrivateCover = new TaskCompletionSource<PrivateCover?>().Task }).RunAsync(output, new ExportSettings { Fps = 30, ResolutionHeight = 720 }, null, cancel.Token);
            cancel.CancelAfter(100);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
