using System.Text.Json;
using NativeScreen.Core;

namespace NativeScreen.Core.Tests;

/// <summary>Port of checkOriginalExportSize in MotionRegressionChecks.swift (spec/06 ADR-134, issue #4): sizes and limits.</summary>
public sealed class OriginalExportSizeTests
{
    private static ProjectDocument Document(double padding = 0, AspectRatioMode mode = AspectRatioMode.Auto)
    {
        var document = new ProjectDocument();
        document.Canvas.AspectRatioMode = mode;
        document.Canvas.AspectRatioPreset = AspectRatioPreset.Widescreen16x9;
        document.Canvas.PaddingRatio = padding;
        return document;
    }

    private static ExportSizeDetails Original(ProjectDocument document, int width, int height, Action<ExportSettings>? edit = null, HevcSizeProbe? hevc = null, bool hasCamera = false, bool cameraOnly = false)
    {
        var settings = new ExportSettings { ResolutionHeight = ExportSettings.OriginalSize };
        edit?.Invoke(settings);
        settings.Normalize();
        return settings.SizeDetails(document, width, height, hasCamera, cameraOnly, hevc);
    }

    private static void Hevc(ExportSettings settings) => settings.Mp4Codec = Mp4CodecOption.H265;

    [Theory]
    [InlineData(0, false, 1080, 1920, 1080)]
    [InlineData(0, false, 960, 1920, 960)]
    [InlineData(0.1, true, 1080, 2304, 1296)]
    [InlineData(0.1, false, 960, 2112, 1152)]
    [InlineData(0, true, 960, 1920, 1080)]
    public void TheRecordingKeepsItsPixels(double padding, bool widescreen, int rows, int width, int height)
    {
        var document = Document(padding, widescreen ? AspectRatioMode.Preset : AspectRatioMode.Auto);
        document.Canvas.CropRect01 = new Rect01(0, 0, 1, rows / 1080.0);
        var details = Original(document, 1920, 1080);
        Assert.Equal((width, height), details.Output);
        Assert.Equal(ExportSizeRule.Chosen, details.Rule);
        Assert.True(details.KeepsPixels);
        Assert.Equal((1920, rows), details.Picture);
        Assert.Equal(Math.Floor(details.ScreenRect.X), details.ScreenRect.X);
    }

    [Fact]
    public void ALargeVideoStaysInsideTheFormat()
    {
        var padded = Document(0.1, AspectRatioMode.Preset);
        var h264 = Original(padded, 3840, 2160);
        Assert.Equal((ExportSizeRule.Limited, (4608, 2592), (4096, 2304)), (h264.Rule, h264.InsteadOf, h264.Output));
        Assert.Equal((4096, 2304), Original(padded, 3840, 2160, settings => settings.Mp4Codec = Mp4CodecOption.Both).Output);
        var hevc = Original(padded, 3840, 2160, Hevc);
        Assert.Equal((ExportSizeRule.Chosen, (4608, 2592)), (hevc.Rule, hevc.Output));
        var gif = Original(padded, 3840, 2160, settings => settings.Format = ExportFormat.Gif);
        Assert.Equal((ExportSizeRule.Limited, (1920, 1080)), (gif.Rule, gif.Output));
        Assert.Equal((5120, 1440), Original(Document(), 5120, 1440).Output);
        // 3754x2512 would fit by pixels, not by blocks.
        Assert.Equal((3744, 2506), Original(Document(0.1), 3456, 2170).Output);
        Assert.Equal((3890, 2604), Original(Document(0.1), 3456, 2170, Hevc).Output);
    }

    [Fact]
    public void AnH264VideoNeverHasMoreBlocksThanLevel52()
    {
        for (var width = 3000; width <= 6000; width += 38)
        {
            foreach (var height in new[] { 900, 1440, 2170, 2400, 3384, 4100 })
            {
                foreach (var padding in new[] { 0, 0.03, 0.1 })
                {
                    var (w, h) = Original(Document(padding), width, height).Output;
                    Assert.True((w + 15) / 16 * ((h + 15) / 16) <= 36_864 && w % 2 == 0 && h % 2 == 0, $"{width}x{height}: {w}x{h}");
                }
            }
        }
    }

    [Fact]
    public void AnHevcEncoderThatStopsAt4096GetsASmallerVideo()
    {
        static bool? Stops(int width, int height, int fps) => Math.Max(width, height) <= 4096;
        static bool? StopsAtLevel51(int width, int height, int fps) => width * height <= 4096 * 2304;
        var details = Original(Document(0.1, AspectRatioMode.Preset), 3840, 2160, Hevc, Stops);
        Assert.Equal((ExportSizeRule.Limited, (4608, 2592), (4096, 2304)), (details.Rule, details.InsteadOf, details.Output));
        Assert.Equal((3890, 2604), Original(Document(0.1), 3456, 2170, Hevc, Stops).Output);
        Assert.Equal((3754, 2512), Original(Document(0.1), 3456, 2170, Hevc, StopsAtLevel51).Output);
        // Not tried yet: the full size is what gets tried.
        Assert.Equal((4608, 2592), Original(Document(0.1, AspectRatioMode.Preset), 3840, 2160, Hevc, (_, _, _) => null).Output);
    }

    [Fact]
    public void AFrameACameraAndAFillingPictureCount()
    {
        var framed = Document();
        framed.FrameStyle.DeviceMockup.Enabled = true;
        Assert.True(Original(framed, 1920, 1080).Output.Height > 1080);
        Assert.Equal((1920, 1080), Original(framed, 1920, 1080, cameraOnly: true).Output);

        var split = Document(0.07);
        split.Camera.Enabled = true;
        split.Camera.LayoutMode = CameraLayoutMode.SplitScreen;
        Assert.True(Original(split, 1920, 1080, hasCamera: true).Output.Width > Original(split, 1920, 1080).Output.Width);
        Assert.True(Original(split, 1920, 1080, hasCamera: true).KeepsPixels);

        // A camera-only picture that fills the canvas has no padding around it.
        var filling = Document(0.1, AspectRatioMode.Preset);
        filling.Camera.CameraOnlyFraming = Enum.GetValues<CameraOnlyFraming>().First(framing => framing.FillsCanvas());
        var details = Original(filling, 1920, 1080, cameraOnly: true);
        Assert.Equal((1920, 1080), details.Output);
        Assert.True(details.KeepsPixels);
    }

    [Fact]
    public void ThePanelNamesTheSizeACloseCropWouldHaveHad()
    {
        var document = Document();
        document.Canvas.CropRect01 = new Rect01(0, 0, 1, 1040.0 / 1080);
        var details = new ExportSettings { ResolutionHeight = 1080 }.SizeDetails(document, 1920, 1080);
        Assert.Equal((ExportSizeRule.KeptOwnSize, (1994, 1080), (1920, 1040)), (details.Rule, details.InsteadOf, details.Output));
    }

    [Fact]
    public void OriginalIsKeptWithEveryCompressionAndInTheSettings()
    {
        var web = new ExportSettings { ResolutionHeight = ExportSettings.OriginalSize, Compression = ExportCompression.Web };
        web.Normalize();
        Assert.True(web.IsOriginalSize());
        Assert.True(JsonSerializer.Deserialize<ExportSettings>(JsonSerializer.Serialize(web))!.IsOriginalSize());
        Assert.True(ProjectJson.Deserialize<ExportSettings>(ProjectJson.Serialize(web)).IsOriginalSize());
        web.Format = ExportFormat.Gif;
        web.Normalize();
        Assert.True(web.IsOriginalSize());
    }

    [Theory]
    [InlineData(ZoomMode.FollowCursor, false)]
    [InlineData(ZoomMode.FollowCursor, true)]
    [InlineData(ZoomMode.Manual, false)]
    [InlineData(ZoomMode.Manual, true)]
    public void AZoomAt100PercentKeepsThePictureInPlace(ZoomMode mode, bool instant)
    {
        // Issue #9: the picture moved toward the cursor and showed the background.
        var document = new ProjectDocument();
        document.Timeline.Slices = [new ClipSlice { Id = "s", SourceStartMs = 0, SourceEndMs = 12000 }];
        document.Camera.Enabled = false;
        document.Timeline.Zooms = [new ZoomBlock { Id = "z", SourceStartMs = 500, SourceEndMs = 4000, Scale = 1, Mode = mode, ManualCenter01 = new Point01(0.7, 0.4), InstantAnimation = instant }];
        var solver = new PlaybackTrajectorySolver(12000, [new CursorSampleEvent { T = 0, X = 0.7, Y = 0.4 }, new CursorSampleEvent { T = 12000, X = 0.7, Y = 0.4 }], [], document);
        for (var t = 0; t <= 6000; t += 50)
        {
            var camera = solver.EvaluateAtTimeline(t).Camera;
            Assert.Equal(1, camera.Scale);
            Assert.Equal(0.5, camera.Center01.X, 9);
            Assert.Equal(0.5, camera.Center01.Y, 9);
        }
    }
}
