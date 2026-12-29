using System.Text.Json;
using System.Text.Json.Nodes;

namespace NativeScreen.Core.Tests;

public sealed class AnnotationModelTests
{
    // What the macOS app writes for every annotation kind and the new camera and cursor fields (spec/02).
    private const string MacTimeline = """
    {
      "annotationTracks": [
        {
          "id": "track-a", "name": "Annotations", "isHidden": false,
          "items": [
            { "id": "t1", "sourceStartMs": 0, "sourceEndMs": 2000, "kind": "text", "anchor": "canvas", "text": "Hello", "fontSizeRatio": 0.5, "color": "#FFFFFF", "enter": "typewriter", "exit": "fade", "animationMs": 300, "futureField": 7 },
            { "id": "a1", "sourceStartMs": 1000, "sourceEndMs": 3000, "kind": "arrow", "from01": { "x": 0.3, "y": 0.8 }, "to01": { "x": 0.4, "y": 0.6 }, "bend": 2 },
            { "id": "p1", "sourceStartMs": 5000, "sourceEndMs": 6000, "kind": "pen", "points01": [{ "x": 0, "y": 0 }, { "x": 1, "y": 1 }, { "x": 0.5, "y": 0.5 }], "pointTimesMs": [0, 10, 20], "strokeStarts": [2, 0, 9], "highlighter": true },
            { "id": "s1", "sourceStartMs": 5500, "sourceEndMs": 7000, "kind": "step", "rotationDegrees": 540, "keyframes": [{ "sourceMs": 6000, "position01": { "x": 0.2, "y": 0.2 }, "from01": { "x": 0, "y": 0 }, "to01": { "x": 0, "y": 0 }, "size01": { "width": 0.1, "height": 0.1 }, "rotationDegrees": 0 }, { "sourceMs": 5600, "position01": { "x": 0.1, "y": 0.1 }, "from01": { "x": 0, "y": 0 }, "to01": { "x": 0, "y": 0 }, "size01": { "width": 0.1, "height": 0.1 }, "rotationDegrees": 0 }] }
          ]
        }
      ]
    }
    """;

    [Fact]
    public void MacItemsReadWithTheSwiftDefaultsAndLimits()
    {
        var timeline = ProjectJson.Deserialize<TimelineConfig>(MacTimeline);
        var items = timeline.AnnotationTracks[0].Items;
        Assert.Equal(AnnotationItem.FontSizeMax, items[0].FontSizeRatio);
        Assert.Equal(AnnotationAnchor.Canvas, items[0].Anchor);
        Assert.Equal(AnnotationAnimation.Typewriter, items[0].Enter);
        Assert.Equal(AnnotationItem.BendMax, items[1].Bend);
        Assert.Equal(AnnotationItem.DefaultArrowColor, items[1].Color);
        Assert.Equal([2], items[2].StrokeStarts);
        Assert.True(items[2].Highlighter);
        Assert.Equal(180, items[3].RotationDegrees);
        Assert.Equal(5600, items[3].Keyframes[0].SourceMs);

        // An unknown field survives, and the arrow's color is written out.
        var written = JsonNode.Parse(ProjectJson.Serialize(timeline))!["annotationTracks"]![0]!["items"]!;
        Assert.Equal(7, written[0]!["futureField"]!.GetValue<int>());
        Assert.Equal("#FF5A36", written[1]!["color"]!.GetValue<string>());
    }

    [Fact]
    public void OverlappingItemsAreRepackedKeepingTheFirstTrack()
    {
        var timeline = ProjectJson.Deserialize<TimelineConfig>(MacTimeline);
        // Track has 0-2000, 1000-3000 (overlap), 5000-6000 and 5500-7000 (overlap).
        Assert.True(AnnotationTrack.RepackOverlapping(timeline.AnnotationTracks));
        Assert.Equal(2, timeline.AnnotationTracks.Count);
        Assert.Equal("track-a", timeline.AnnotationTracks[0].Id);
        Assert.Equal("Annotations 2", timeline.AnnotationTracks[1].Name);
        Assert.Equal(["t1", "p1"], timeline.AnnotationTracks[0].Items.Select(item => item.Id));
        Assert.False(AnnotationTrack.RepackOverlapping(timeline.AnnotationTracks));
    }

    [Fact]
    public void KeyframesEaseAndRotateTheShortWay()
    {
        var item = new AnnotationItem { Keyframes = [new AnnotationKeyframe { SourceMs = 0, RotationDegrees = 170 }, new AnnotationKeyframe { SourceMs = 1000, RotationDegrees = -170 }] };
        Assert.Equal(180, item.Resolved(500).RotationDegrees, 6);
        Assert.Equal(170, item.Resolved(-5).RotationDegrees, 6);
        var plain = new AnnotationItem();
        Assert.Same(plain, plain.Resolved(10));
    }

    [Fact]
    public void AnimationsMatchTheSwiftCurves()
    {
        var item = new AnnotationItem { SourceStartMs = 0, SourceEndMs = 1000, Enter = AnnotationAnimation.Pop, Exit = AnnotationAnimation.Rise, AnimationMs = 200 };
        var entering = item.AnimationState(100);
        Assert.InRange(entering.Scale, 0.9, 1.1);
        Assert.Equal(1, item.AnimationState(500).Opacity);
        Assert.True(item.AnimationState(950).OffsetY < 0);
    }

    [Fact]
    public void SeparateLengthsEasingAndDirectionsMatchTheSwiftCurves()
    {
        // One length: each is capped at half the item, as before.
        var item = new AnnotationItem { SourceStartMs = 0, SourceEndMs = 400, AnimationMs = 1000 };
        Assert.Equal(1, item.AnimationState(200).Opacity, 9);
        Assert.Equal(0.5, item.AnimationState(100).Opacity, 9);

        // Two lengths longer than the item shrink in proportion: 600 and 200 in 400 ms are 300 and 100.
        item.AnimationMs = 600;
        item.ExitMs = 200;
        Assert.Equal(0.5, item.AnimationState(150).Opacity, 9);
        Assert.Equal(0.5, item.AnimationState(350).Opacity, 9);

        item = new AnnotationItem { SourceStartMs = 0, SourceEndMs = 2000, AnimationMs = 400, Enter = AnnotationAnimation.Slide, Exit = AnnotationAnimation.Slide, EnterFrom = AnnotationDirection.Bottom, ExitTo = AnnotationDirection.Top, Easing = AnnotationEasing.Linear };
        var entering = item.AnimationState(100);
        Assert.Equal((0, 0.045), (Math.Round(entering.OffsetX, 9), Math.Round(entering.OffsetY, 9)));
        Assert.Equal(0.25, entering.Opacity, 9);
        Assert.Equal(-0.045, item.AnimationState(1900).OffsetY, 9);

        // Overshoot passes 1 in motion, never in opacity.
        item.Enter = AnnotationAnimation.Pop;
        item.Easing = AnnotationEasing.Overshoot;
        var peak = item.AnimationState(280);
        Assert.Equal(0.6 + 0.4 * (1 + 2.70158 * Math.Pow(-0.3, 3) + 1.70158 * 0.09), peak.Scale, 9);
        Assert.Equal(1, peak.Opacity, 9);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.2, 5)]
    [InlineData(0.34, 11)]
    [InlineData(0.6, 13)]
    [InlineData(0.9, 17)]
    [InlineData(1, null)]
    public void ATypewriterByWordShowsWholeWords(double reveal, int? expected)
    {
        var item = new AnnotationItem { Text = "Click  Save 👍🏽 now", TypewriterUnit = AnnotationTypewriterUnit.Word };
        // The words end after 5, 11, 13 (one character, though four UTF-16 units) and 17.
        Assert.Equal(expected, item.VisibleCharacterCount(reveal));
    }

    [Fact]
    public void LaterAnimationValuesReadAsTheDefaults()
    {
        var item = ProjectJson.Deserialize<AnnotationItem>("""{ "sourceStartMs": 0, "sourceEndMs": 900, "exitMs": 9000, "enterFrom": "spiral", "exitTo": "spiral", "easing": { "x": 1 }, "typewriterUnit": null }""");
        Assert.Equal((AnnotationDirection.Left, AnnotationDirection.Right, AnnotationEasing.Standard, AnnotationTypewriterUnit.Character), (item.EnterFrom, item.ExitTo, item.Easing, item.TypewriterUnit));
        Assert.Equal(AnnotationItem.AnimationMax, item.ExitMs);
        item.Easing = AnnotationEasing.EaseOut;
        item.ExitTo = AnnotationDirection.Top;
        item.ExitMs = null;
        var written = ProjectJson.Serialize(item);
        Assert.DoesNotContain("exitMs", written);
        Assert.Equal((AnnotationEasing.EaseOut, AnnotationDirection.Top), (ProjectJson.Deserialize<AnnotationItem>(written).Easing, ProjectJson.Deserialize<AnnotationItem>(written).ExitTo));
    }

    [Fact]
    public void DeviceRecordingsOpenAsDisplayAndCameraOnlyLoads()
    {
        var device = ProjectJson.Deserialize<CaptureTargetMetadata>("""{ "mode": "device" }""");
        Assert.Equal(CaptureTargetMode.Display, device.Mode);
        var camera = ProjectJson.Deserialize<CaptureTargetMetadata>("""{ "mode": "camera" }""");
        Assert.Equal(CaptureTargetMode.Camera, camera.Mode);
        Assert.Contains("\"camera\"", ProjectJson.Serialize(camera));
    }

    [Fact]
    public void PresetsKeepHowTheRecordingWasMade()
    {
        var document = new ProjectDocument();
        document.Camera.BackgroundRemoval = CameraBackgroundRemoval.GreenScreen;
        document.Camera.ChromaKeyColor = CameraConfig.BlueScreenColor;
        document.Camera.CameraOnlyFraming = CameraOnlyFraming.Cutout;
        var preset = new ProjectPreset { Camera = new CameraConfig { Mirror = true } };
        preset.Apply(document);
        Assert.True(document.Camera.Mirror);
        Assert.Equal(CameraBackgroundRemoval.GreenScreen, document.Camera.BackgroundRemoval);
        Assert.Equal(CameraConfig.BlueScreenColor, document.Camera.ChromaKeyColor);
        Assert.Equal(CameraOnlyFraming.Cutout, document.Camera.CameraOnlyFraming);
    }

    [Fact]
    public void CustomCursorsAndCameraFieldsRoundTrip()
    {
        var json = """{ "customPointer": { "imagePath": "assets/cursors/a.png", "hotspot01": { "x": 0.1, "y": 0.2 } } }""";
        var cursor = ProjectJson.Deserialize<CursorConfig>(json);
        Assert.Equal("assets/cursors/a.png", cursor.CustomPointer!.ImagePath);
        Assert.Null(cursor.CustomHand);
        var camera = ProjectJson.Deserialize<CameraConfig>("""{ "backgroundRemoval": "green-screen", "cameraOnlyFraming": "full-frame", "chromaSpill": 0 }""");
        Assert.Equal(CameraOnlyFraming.FullFrame, camera.CameraOnlyFraming);
        Assert.Equal(0, camera.ChromaSpill);
        Assert.Equal(0.4, camera.ChromaSimilarity);
        using var written = JsonDocument.Parse(ProjectJson.Serialize(camera));
        Assert.Equal("green-screen", written.RootElement.GetProperty("backgroundRemoval").GetString());
    }

    [Fact]
    public void ASingleClickWithThePenDrawsOnInsteadOfStayingHidden()
    {
        // One point at 0 ms: there is no drawing time to replay, so the dot draws on over the animation.
        var dot = new AnnotationItem { Kind = AnnotationKind.Pen, SourceStartMs = 0, SourceEndMs = 3000, Enter = AnnotationAnimation.Draw, AnimationMs = 300, Points01 = [new Point01(0.5, 0.5)], PointTimesMs = [0] };
        Assert.Equal(0, dot.AnimationState(0).DrawProgress, 6);
        Assert.Equal(1, dot.AnimationState(1000).DrawProgress, 6);

        // A stroke with drawing time still replays at the speed it was drawn.
        var stroke = new AnnotationItem { Kind = AnnotationKind.Pen, SourceStartMs = 0, SourceEndMs = 3000, Enter = AnnotationAnimation.Draw, AnimationMs = 300, Points01 = [new Point01(0, 0), new Point01(1, 1)], PointTimesMs = [0, 1000] };
        Assert.Equal(0.5, stroke.AnimationState(500).DrawProgress, 6);
    }
}
