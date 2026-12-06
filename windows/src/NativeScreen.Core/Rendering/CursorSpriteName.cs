namespace NativeScreen.Core;

public readonly record struct CursorSpriteName(string SetId, string Kind, int Variant, double HotspotX, double HotspotY)
{
    /// <summary>Theme of a new project and the built-in presets: the light Windows cursors (spec/06 ADR-114; macOS starts on `classic`).</summary>
    public const string DefaultThemeId = "classic-light";

    /// <summary>
    /// Theme for a saved config without one and for ids this build does not know. The same on both platforms, so a project
    /// still looks the same wherever it is opened.
    /// </summary>
    public const string FallbackThemeId = "classic-dark";

    public static readonly string[] PreferredThemeOrder =
        ["classic", "classic-dark", "classic-light", "rounded", "dart", "dart-color", "outline", "ring", "pixel", "touch"];

    public static string NormalizeThemeId(string? themeId)
    {
        if (themeId is not null && Array.IndexOf(PreferredThemeOrder, themeId) >= 0)
        {
            return themeId;
        }

        return themeId?.StartsWith("touch", StringComparison.Ordinal) == true ? "touch" : FallbackThemeId;
    }

    /// <summary>Color name of a pointer variant, as `tools/generate_cursor_assets.py` draws it; null for themes with one.</summary>
    public static string? VariantName(string themeId, int variantNumber)
    {
        string[] names = themeId switch
        {
            "rounded" => ["Dark", "Light", "Purple", "Blue"],
            "dart-color" or "ring" => ["Purple", "Blue", "Coral", "Green"],
            "dart" or "outline" or "pixel" or "touch" => ["Dark", "Light"],
            _ => []
        };
        return variantNumber >= 1 && variantNumber <= names.Length ? names[variantNumber - 1] : null;
    }

    public static CursorSpriteName Parse(string fileName, string setId)
    {
        var baseName = fileName;
        while (baseName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            baseName = baseName[..^4];
        }

        var parts = baseName.Split("__", StringSplitOptions.None);
        if (parts.Length != 2)
        {
            throw new FormatException($"Cursor file '{fileName}' is not kind-variant__hotspot.svg.");
        }

        var idPieces = parts[0].Split('-');
        var hotspot = parts[1].Split('-');
        var kind = idPieces[0];
        var variant = idPieces.Length > 1 && int.TryParse(idPieces[^1], out var number) ? number : 1;
        var hx = hotspot.Length > 0 && double.TryParse(hotspot[0], out var x) ? x : 14;
        var hy = hotspot.Length > 1 && double.TryParse(hotspot[1], out var y) ? y : 10;
        return new CursorSpriteName(setId, kind, variant, hx / 100.0, hy / 100.0);
    }
}
