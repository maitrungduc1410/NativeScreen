using NativeScreen.Core;

namespace NativeScreen.Core.Tests;

/// <summary>Port of checkCroppedExportSize in MotionRegressionChecks.swift (spec/06 ADR-132, issues #4 and #5).</summary>
public sealed class CroppedExportSizeTests
{
    private static void AssertPixels(Rect01 crop, double x, double y, double width, double height)
    {
        Assert.Equal(x, crop.X * 1920, 4);
        Assert.Equal(y, crop.Y * 1080, 4);
        Assert.Equal(width, crop.Width * 1920, 4);
        Assert.Equal(height, crop.Height * 1080, 4);
    }

    [Fact]
    public void ACropSnapsToWholeEvenPixelsInsideWhatWasPicked()
    {
        var taskbar = new Rect01(0, 0, 1, 1040.4 / 1080).SnappedToPixels(1920, 1080);
        AssertPixels(taskbar, 0, 0, 1920, 1040);
        Assert.False(double.IsNegative(taskbar.X));
        var inner = new Rect01(10.4 / 1920, 20.6 / 1080, 1801.2 / 1920, 901.9 / 1080).SnappedToPixels(1920, 1080);
        AssertPixels(inner, 11, 21, 1800, 900);
        AssertPixels(inner.SnappedToPixels(1920, 1080), 11, 21, 1800, 900);
        // Too small to snap, and the whole picture with an odd size.
        AssertPixels(new Rect01(0.1, 0.1, 15.5 / 1920, 0.5).SnappedToPixels(1920, 1080), 192, 108, 15.5, 540);
        Assert.Equal(1, new Rect01(0, 0, 1, 1).SnappedToPixels(1921, 1081).Width);
    }

    [Fact]
    public void TheSessionSnapsACropOnLoadAndOnEdit()
    {
        var document = new ProjectDocument();
        document.Canvas.CropRect01 = new Rect01(0, 7.5 / 1080, 1, 1040.7 / 1080);
        var session = new EditorSession(document, 4000) { SourceWidth = 1920, SourceHeight = 1080 };
        AssertPixels(session.Document.Canvas.CropRect01, 0, 8, 1920, 1040);
        Assert.False(session.History.CanUndo);
        session.Mutate(edit => edit.Canvas.CropRect01 = new Rect01(0, 0, 1, 1000.9 / 1080));
        AssertPixels(session.Document.Canvas.CropRect01, 0, 0, 1920, 1000);
        session.Mutate(edit => edit.Canvas.CropRect01.Height = 900.9 / 1080);
        AssertPixels(session.Document.Canvas.CropRect01, 0, 0, 1920, 900);
        session.Mutate(edit => edit.Camera.CropRect01 = new Rect01(0, 0, 1, 0.70001));
        Assert.Equal(0.70001, session.Document.Camera.CropRect01.Height);

        // Without the real source size there is nothing to snap to.
        document.Canvas.CropRect01 = new Rect01(0, 0, 1, 0.70001);
        Assert.Equal(0.70001, new EditorSession(document, 4000).Document.Canvas.CropRect01.Height);
    }

    [Fact]
    public void OnlyACropCloseToTheChosenResolutionKeepsItsOwnSize()
    {
        var document = new ProjectDocument();
        document.Canvas.AspectRatioMode = AspectRatioMode.Auto;
        document.Canvas.PaddingRatio = 0;
        document.Canvas.CropRect01 = new Rect01(0, 0, 1, 1040.0 / 1080);
        (int Width, int Height) Size(int height, bool cameraOnly = false) =>
            new ExportSettings { ResolutionHeight = height }.SizeDetails(document, 1920, 1080, cameraOnly: cameraOnly).Output;

        Assert.Equal((1920, 1040), Size(1080));
        Assert.Equal(2160, Size(2160).Height);
        Assert.Equal(720, Size(720).Height);

        document.FrameStyle.DeviceMockup.Enabled = true;
        Assert.Equal(1080, Size(1080).Height);
        Assert.Equal((1920, 1040), Size(1080, cameraOnly: true));
        document.FrameStyle.DeviceMockup.Enabled = false;

        document.Canvas.CropRect01 = new Rect01(0, 0, 1, 900.0 / 1080);
        Assert.Equal(1080, Size(1080).Height);
        document.Canvas.CropRect01 = new Rect01(0, 0, 1, 1040.0 / 1080);
        document.Canvas.PaddingRatio = 0.1;
        Assert.Equal(1080, Size(1080).Height);
        document.Canvas.PaddingRatio = 0;
        document.Canvas.AspectRatioMode = AspectRatioMode.Preset;
        Assert.Equal((1920, 1080), Size(1080));

        // An uncropped window.
        document.Canvas.AspectRatioMode = AspectRatioMode.Auto;
        document.Canvas.CropRect01 = new Rect01(0, 0, 1, 1);
        Assert.Equal((1500, 1000), new ExportSettings { ResolutionHeight = 1080 }.SizeDetails(document, 1500, 1000).Output);
    }

    [Fact]
    public void RemovingAllZoomsClearsTheTrackAndTheSelection()
    {
        var document = new ProjectDocument();
        document.Timeline.Zooms.Add(new ZoomBlock { Id = "a", SourceStartMs = 0, SourceEndMs = 1000 });
        document.Timeline.Zooms.Add(new ZoomBlock { Id = "b", SourceStartMs = 2000, SourceEndMs = 3000 });
        var session = new EditorSession(document, 4000);
        session.SelectZoom("a");
        session.DeleteAllZooms();
        Assert.Empty(session.Document.Timeline.Zooms);
        Assert.Null(session.SelectedZoomId);
        session.Undo();
        Assert.Equal(2, session.Document.Timeline.Zooms.Count);
        Assert.False(session.History.CanUndo);
    }

    [Fact]
    public void RemovedShortcutsStayRemovedAfterAReloadAndComeBackWithOneUndo()
    {
        var keys = new List<KeyStrokeEvent>
        {
            new() { T = 600, Kind = "shortcut", Modifiers = ["Ctrl"], Key = "K" },
            new() { T = 3200, Kind = "shortcut", Modifiers = ["Ctrl"], Key = "S" }
        };
        var document = new ProjectDocument();
        document.Captions.ShortcutTracks.Add(new ShortcutTrackConfig { Id = "default-shortcuts-track" });
        Assert.NotNull(TimelineEdits.AddCustomShortcut(document, ShortcutEngine.Detect(document, keys), null, 6000, 10000));
        var session = new EditorSession(document, 10000) { KeyEvents = keys };
        Assert.Equal(3, session.Shortcuts().Count);
        session.SetAllShortcutsHidden(true);
        session.SelectShortcut(session.Shortcuts()[0].Id);
        session.DeleteAllShortcuts();
        Assert.Empty(session.Shortcuts());
        Assert.Null(session.SelectedShortcutId);
        var captions = session.Document.Captions;
        Assert.Empty(captions.ShortcutTracks);
        Assert.Empty(captions.CustomShortcuts);
        Assert.Empty(captions.HiddenShortcutStartMs);
        // Only recorded ones are remembered.
        Assert.Equal(2, captions.DeletedShortcutStartMs.Count);
        Assert.Empty(new EditorSession(session.Document, 10000) { KeyEvents = keys }.Shortcuts());
        session.Undo();
        Assert.Equal(3, session.Shortcuts().Count);
    }
}
