namespace NativeScreen.Core;

/// <summary>One cursor kept as a picture, as `cursor-images.json` lists it (spec/02 §3.1).</summary>
public sealed class RecordedCursorImage
{
    public string Id { get; set; } = "";

    /// <summary>Relative to the telemetry folder.</summary>
    public string File { get; set; } = "";

    /// <summary>The tip, from the picture's top left.</summary>
    public Point01 Hotspot01 { get; set; } = Point01.Zero;

    /// <summary>Size on screen in points (DIPs on Windows), so a recorded cursor keeps its size next to the theme arrow.</summary>
    public double PointWidth { get; set; }

    public double PointHeight { get; set; }
}
