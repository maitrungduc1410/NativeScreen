using System.Text.Json;
using System.Text.Json.Serialization;

namespace NativeScreen.Core;

/// <summary>A box in a video frame, top-left `[0, 1]`.</summary>
public readonly record struct PrivateBox(double X, double Y, double Width, double Height)
{
    [JsonIgnore]
    public double MaxX => X + Width;

    [JsonIgnore]
    public double MaxY => Y + Height;

    [JsonIgnore]
    public double MidX => X + Width / 2;

    [JsonIgnore]
    public double MidY => Y + Height / 2;

    public static PrivateBox Between(double left, double top, double right, double bottom) => new(left, top, right - left, bottom - top);

    public PrivateBox Union(PrivateBox other) =>
        Between(Math.Min(X, other.X), Math.Min(Y, other.Y), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));

    public bool Intersects(PrivateBox other) => X < other.MaxX && other.X < MaxX && Y < other.MaxY && other.Y < MaxY;

    /// <summary>Larger by this much on each side, cut to the frame. Null when nothing is left.</summary>
    public PrivateBox? Grown(double dx, double dy)
    {
        var box = Between(Math.Max(0, X - dx), Math.Max(0, Y - dy), Math.Min(1, MaxX + dx), Math.Min(1, MaxY + dy));
        return box.Width > 0 && box.Height > 0 ? box : null;
    }
}

/// <summary>
/// Where private text and faces are in a recording, for Hide sensitive data and Hide faces (spec/06 ADR-127). Scanned once and
/// kept in `assets/private-regions.json`, shared with macOS. The compositor covers them while the switch is on. They are not
/// timeline items: a page of settings scrolling by has a hundred of them, and nobody edits those by hand.
/// </summary>
public sealed record PrivateRegions
{
    public const int CurrentVersion = 2;

    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    [JsonPropertyName("version")]
    public int Version { get; init; } = CurrentVersion;

    /// <summary>The size of the screen video this was read from. Another size means another video.</summary>
    [JsonPropertyName("videoBytes")]
    public long VideoBytes { get; init; }

    /// <summary>What the text was searched for besides the built-in kinds.</summary>
    [JsonPropertyName("phrases")]
    public List<string> Phrases { get; init; } = [];

    /// <summary>Null when not scanned yet.</summary>
    [JsonPropertyName("text")]
    public List<PrivateRegion>? Text { get; init; }

    [JsonPropertyName("faces")]
    public List<PrivateRegion>? Faces { get; init; }

    private bool IsValid => Version == CurrentVersion
        && (Text ?? []).Concat(Faces ?? []).All(region => region.Points.Count > 0 && region.Points.TrueForAll(point => point.Length == 5));

    /// <summary>What an earlier scan of a video of this size found, or null.</summary>
    public static PrivateRegions? Load(string file, long videoBytes)
    {
        try
        {
            return File.Exists(file) && JsonSerializer.Deserialize<PrivateRegions>(File.ReadAllText(file), Options) is { IsValid: true } saved && saved.VideoBytes == videoBytes ? saved : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var partial = file + ".part";
        File.WriteAllText(partial, JsonSerializer.Serialize(this, Options));
        File.Move(partial, file, overwrite: true);
    }
}

/// <summary>One line of text, or one face, for as long as it can be seen. What the text says is not stored.</summary>
public sealed class PrivateRegion
{
    // A decoder may hand out the frame before or after the one asked for.
    private const double LeewayMs = 17;

    [JsonPropertyName("startMs")]
    public double StartMs { get; init; }

    [JsonPropertyName("endMs")]
    public double EndMs { get; init; }

    /// <summary>
    /// `[ms, x, y, width, height]` in order. A line of text stays at one point until the next, a face moves evenly from one to
    /// the next.
    /// </summary>
    [JsonPropertyName("points")]
    public List<double[]> Points { get; init; } = [];

    /// <summary>What to cover in the video frame shown at `ms`: more than one box while the line moves fast.</summary>
    public void AddBoxes(double ms, List<PrivateBox> boxes)
    {
        var (early, late) = (ms - LeewayMs, ms + LeewayMs);
        if (Points.Count == 0 || late < StartMs || early >= EndMs)
        {
            return;
        }

        var index = Math.Max(0, PointsUntil(late) - 1);
        boxes.Add(Box(Points[index]));
        while (index > 0 && Points[index][0] > early)
        {
            var earlier = Box(Points[--index]);
            if (boxes[^1].Intersects(earlier))
            {
                boxes[^1] = boxes[^1].Union(earlier);
            }
            else
            {
                boxes.Add(earlier);
            }
        }
    }

    /// <summary>The circle over a face in the frame shown at `ms`, as the box around it.</summary>
    public PrivateBox? CircleAt(double ms)
    {
        if (Points.Count == 0 || ms + LeewayMs < StartMs || ms - LeewayMs >= EndMs)
        {
            return null;
        }

        if (ms <= Points[0][0])
        {
            return Box(Points[0]);
        }

        if (ms >= Points[^1][0])
        {
            return Box(Points[^1]);
        }

        var low = PointsUntil(ms) - 1;
        var (a, b) = (Points[low], Points[low + 1]);
        var part = (ms - a[0]) / Math.Max(0.001, b[0] - a[0]);
        double At(int value) => a[value] + (b[value] - a[value]) * part;
        return new PrivateBox(At(1), At(2), At(3), At(4));
    }

    // How many points are not later than `ms`.
    private int PointsUntil(double ms)
    {
        var (low, high) = (0, Points.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Points[middle][0] <= ms)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private static PrivateBox Box(double[] point) => new(point[1], point[2], point[3], point[4]);
}

/// <summary>What the compositor covers: the regions of the switches that are on. Never changes, so any thread can read it.</summary>
public sealed record PrivateCover(IReadOnlyList<PrivateRegion>? Text, IReadOnlyList<PrivateRegion>? Faces)
{
    public List<PrivateBox> TextAt(double ms)
    {
        var boxes = new List<PrivateBox>();
        foreach (var region in Text ?? [])
        {
            region.AddBoxes(ms, boxes);
        }

        return boxes;
    }

    public List<PrivateBox> FacesAt(double ms)
    {
        var circles = new List<PrivateBox>();
        foreach (var region in Faces ?? [])
        {
            if (region.CircleAt(ms) is { } circle)
            {
                circles.Add(circle);
            }
        }

        return circles;
    }
}
