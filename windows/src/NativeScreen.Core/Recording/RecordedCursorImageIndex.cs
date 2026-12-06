namespace NativeScreen.Core;

/// <summary>
/// Cursors the recorder did not recognize, kept as pictures (spec/02 §3.1, spec/06 ADR-116; RecordedCursorImages.swift).
/// `recording/telemetry/cursor-images.json` lists them; each picture is `recording/telemetry/cursors/&lt;id&gt;.png`, and a
/// cursor sample that shows one has `"c": "image:&lt;id&gt;"`.
/// </summary>
public sealed class RecordedCursorImageIndex
{
    public const string FileName = "cursor-images.json";
    public const string FolderName = "cursors";
    public const string KindPrefix = "image:";

    /// <summary>More would come from an animated cursor (a new picture every frame); past this the recorder writes `arrow`.</summary>
    public const int MaxImages = 32;

    public int Version { get; set; } = 1;
    public List<RecordedCursorImage> Images { get; set; } = [];

    /// <summary>The picture id in a recorded cursor kind, or null when the kind is not a picture.</summary>
    public static string? ImageId(string kind) =>
        kind.StartsWith(KindPrefix, StringComparison.Ordinal) ? kind[KindPrefix.Length..] : null;

    /// <summary>FNV-1a 64 over the picture's width and pixels, as 16 hex digits: the same cursor gets the same id.</summary>
    public static string Signature(ReadOnlySpan<byte> pixels, int width)
    {
        var hash = 0xcbf29ce484222325UL;
        Span<byte> size = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(size, width);
        foreach (var value in size)
        {
            hash = (hash ^ value) * 0x00000100000001b3UL;
        }

        foreach (var value in pixels)
        {
            hash = (hash ^ value) * 0x00000100000001b3UL;
        }

        return hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Reads the index next to the telemetry, or null when it is missing or unreadable.</summary>
    public static RecordedCursorImageIndex? Load(string telemetryDirectory)
    {
        try
        {
            var path = Path.Combine(telemetryDirectory, FileName);
            return File.Exists(path) ? ProjectJson.Deserialize<RecordedCursorImageIndex>(File.ReadAllText(path)) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
