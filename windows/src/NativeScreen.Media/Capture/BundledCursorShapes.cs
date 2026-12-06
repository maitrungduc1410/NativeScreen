namespace NativeScreen.Media;

/// <summary>
/// Cursors a web page can ask for that Windows does not have (grab, copy, alias, zoom, column and row resize, cell, vertical
/// text). Browsers draw them from their own resources, so each one has a new handle and resource id per browser and version,
/// but the same 32 × 32 picture. They are known by the dark pixels of that picture and recorded as the kind macOS writes, so
/// the theme draws them instead of a scaled bitmap (spec/06 ADR-118).
/// </summary>
internal static class BundledCursorShapes
{
    public const int Grid = 32;

    /// <summary>Largest distance still accepted: a scale of 125 % or 175 % doubles or drops some lines of the 32 × 32 picture.</summary>
    private const double MaxDistance = 0.15;

    /// <summary>Largest share of dark cells that differ cell for cell.</summary>
    private const double MaxDifferent = 0.55;

    /// <summary>Base64 of the dark mask (one bit per grid cell, rows from the top, lowest bit first) and the kind it records as.</summary>
    private static readonly (string Mask, string Kind)[] Known =
    [
        // alias
        ("AAAAAAAAAAAAAAAAAAAeAIABHACAAh4AgAQXAIAIAwCAEAEAgCACAIBAAACAgAAAgAABAIAAAgCAwAcAgEgAAIBMAACAmgAAgJEAAIAgAQAAIAEAAEACAABAAgAAgAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "link"),
        // cell
        ("8AMAABAGAAAQBgAAEAYAAB8+AAABYAAAAWAAAAFgAAABYAAAH34AAB5+AAAQBgAAEAYAAPAHAADgBwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "crosshair"),
        // col-resize
        ("AAoAAAAKAAAACgAAAAoAAAAKAAAICgIADAoGAAYKDAB/yh8ABgoMAAwKBgAICgIAAAoAAAAKAAAACgAAAAoAAAAKAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "resizeLeftRight"),
        // copy
        ("AAAAAAAAAAAAAAAAAAAAAIABBACAAgQAgAQfAIAIBACAEAQAgCAAAIBAAACAgAAAgAABAIAAAgCAwAcAgEgAAIBMAACAmgAAgJEAAIAgAQAAIAEAAEACAABAAgAAgAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "copy"),
        // grab
        ("AAAAAAAAAAAAAAAAADAAAADLAQCATAIAgEwCAIBIDgAASRIAAEkSAABJEgBwARIAiAEIAAgACAAQAggAIAAEAEAABACAAAIAAAECAAABAQAA/gAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "openHand"),
        // grabbing
        ("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAwAAAAzgEAAEkCAABJBgAAAQoAgAEIAEAACABAAggAQAAEAEAABACAAAIAAAECAAABAQAA/gAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "closedHand"),
        // row-resize
        ("AAEAAIADAADABwAAYA0AAAABAAAAAQAAAAEAAAAAAAAAAAAA//8BAAAAAAD//wEAAAAAAAAAAAAAAQAAAAEAAAABAABgDQAAwAcAAIADAAAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "resizeUpDown"),
        // vertical-text
        ("AQACAAEAAgABAAIA/v8BAAEAAgABAAIAAQACAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "iBeam"),
        // zoom-in
        ("8AAAAAwDAAACBAAAYgQAAGEIAAD5CQAA+QkAAGEIAABiBAAAAgQAAAwPAADwHAAAADgAAABwAAAA4AAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "zoomIn"),
        // zoom-out
        ("8AAAAAwDAAACBAAAAgQAAAEIAAD5CQAA+QkAAAEIAAACBAAAAgQAAAwPAADwHAAAADgAAABwAAAA4AAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "zoomOut"),
    ];

    private static readonly (uint[] Rows, uint[] Grown, string Kind)[] References = Array.ConvertAll(Known, item =>
    {
        var rows = Rows(Convert.FromBase64String(item.Mask));
        return (rows, Grown(rows), item.Kind);
    });

    /// <summary>Opaque dark pixels of a square picture (straight BGRA), sampled on a 32 × 32 grid.</summary>
    public static byte[] DarkMask(byte[] bgra, int width, int height)
    {
        var mask = new byte[Grid * Grid / 8];
        for (var y = 0; y < Grid; y++)
        {
            var sy = (int)((y + 0.5) * height / Grid);
            for (var x = 0; x < Grid; x++)
            {
                var sx = (int)((x + 0.5) * width / Grid);
                var o = (sy * width + sx) * 4;
                var luminance = (bgra[o] * 29 + bgra[o + 1] * 150 + bgra[o + 2] * 77) >> 8;
                if (bgra[o + 3] >= 128 && luminance < 128)
                {
                    var bit = y * Grid + x;
                    mask[bit >> 3] |= (byte)(1 << (bit & 7));
                }
            }
        }

        return mask;
    }

    /// <summary>The recorded kind of a picture that is one of these cursors, or null.</summary>
    public static string? KindOf(byte[] bgra, int width, int height)
    {
        if (width != height || width < Grid / 2)
        {
            return null;
        }

        var mask = DarkMask(bgra, width, height);
        var (kind, best, second) = Nearest(mask);
        // Close to one and closer to it than to any other: zoom in and out differ only in the plus's upright bar. Cell for cell it
        // must still be mostly the same picture, or any small round cursor is near the cell cross once lines may move.
        return kind is not null && best <= MaxDistance && best < second && Differing(mask, kind) <= MaxDifferent ? kind : null;
    }

    /// <summary>Share of dark cells in either mask that only one has.</summary>
    internal static double Differing(byte[] mask, string kind)
    {
        var rows = Rows(mask);
        var reference = Array.Find(References, item => item.Kind == kind).Rows;
        var differing = 0;
        var either = 0;
        for (var y = 0; y < Grid; y++)
        {
            differing += System.Numerics.BitOperations.PopCount(rows[y] ^ reference[y]);
            either += System.Numerics.BitOperations.PopCount(rows[y] | reference[y]);
        }

        return either == 0 ? 0 : differing / (double)either;
    }

    /// <summary>
    /// The closest reference, its distance and the distance to the next closest. The distance is the share of dark cells with
    /// no dark cell of the other mask next to them: a scale that is not a whole number moves, doubles or drops lines by one
    /// cell, and the sparse vertical I-beam must not be near every small cursor.
    /// </summary>
    internal static (string? Kind, double Best, double Second) Nearest(byte[] mask)
    {
        var rows = Rows(mask);
        var grown = Grown(rows);
        var best = double.MaxValue;
        var second = double.MaxValue;
        string? kind = null;
        foreach (var (reference, referenceGrown, name) in References)
        {
            var distance = Distance(rows, grown, reference, referenceGrown);
            if (distance < best)
            {
                second = best;
                best = distance;
                kind = name;
            }
            else if (distance < second)
            {
                second = distance;
            }
        }

        return (kind, best, second);
    }

    private static uint[] Rows(byte[] mask)
    {
        var rows = new uint[Grid];
        for (var y = 0; y < Grid; y++)
        {
            rows[y] = BitConverter.ToUInt32(mask, y * 4);
        }

        return rows;
    }

    /// <summary>Each dark cell and its eight neighbors.</summary>
    private static uint[] Grown(uint[] rows)
    {
        var wide = new uint[Grid];
        for (var y = 0; y < Grid; y++)
        {
            wide[y] = rows[y] | rows[y] << 1 | rows[y] >> 1;
        }

        var grown = new uint[Grid];
        for (var y = 0; y < Grid; y++)
        {
            grown[y] = wide[y] | (y > 0 ? wide[y - 1] : 0) | (y < Grid - 1 ? wide[y + 1] : 0);
        }

        return grown;
    }

    private static double Distance(uint[] a, uint[] aGrown, uint[] b, uint[] bGrown)
    {
        var unmatched = 0;
        var total = 0;
        for (var y = 0; y < Grid; y++)
        {
            unmatched += System.Numerics.BitOperations.PopCount(a[y] & ~bGrown[y]) + System.Numerics.BitOperations.PopCount(b[y] & ~aGrown[y]);
            total += System.Numerics.BitOperations.PopCount(a[y]) + System.Numerics.BitOperations.PopCount(b[y]);
        }

        return total == 0 ? 0 : unmatched / (double)total;
    }
}
