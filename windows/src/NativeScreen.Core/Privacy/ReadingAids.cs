namespace NativeScreen.Core;

/// <summary>
/// Takes the underscores and equals signs out of a picture before Windows reads it (spec/06 ADR-127). Its text recognition stops
/// at some of them and reports nothing for the rest of the line, which is the part with the secret: `STRIPE_SECRET=sk_live_...`
/// came back as `STRIPE`. With a gap in their place it reads on. The places are returned, so the signs can be put back into the
/// text.
/// </summary>
public static class ReadingAids
{
    private const int Edge = 20;

    // What the compression of a video does to an even background.
    private const int Plain = 14;

    /// <summary>`Sign` is `_` or `=`. In pixels, right and bottom not included.</summary>
    public readonly record struct Mark(char Sign, int Left, int Top, int Right, int Bottom);

    /// <summary>Paints the signs in `luma` over with what is around them.</summary>
    public static List<Mark> TakeOut(Span<byte> luma, int width, int height)
    {
        var marks = new List<Mark>();
        for (var y = 3; y < height - 4; y++)
        {
            var row = luma.Slice(y * width, width);
            var above = luma.Slice((y - 1) * width, width);
            var further = luma.Slice((y - 2) * width, width);
            for (var x = 2; x < width - 2; x++)
            {
                // The row above has to be plain: the soft edge of a letter is not where a bar starts.
                if (Math.Abs(row[x] - above[x]) < Edge || Math.Abs(above[x] - further[x]) > Plain)
                {
                    continue;
                }

                var end = x + 1;
                while (end < width - 2 && Math.Abs(row[end] - above[end]) >= Edge && Math.Abs(row[end] - row[end - 1]) < 90 && Math.Abs(above[end] - above[x]) < Edge && Math.Abs(above[end] - further[end]) <= Plain)
                {
                    end++;
                }

                if (end - x >= 5 && Read(luma, width, height, x, end, y) is { } mark)
                {
                    marks.Add(mark);
                }

                x = end - 1;
            }
        }

        foreach (var mark in marks)
        {
            for (var y = mark.Top - 1; y <= mark.Bottom; y++)
            {
                for (var x = mark.Left - 1; x <= mark.Right; x++)
                {
                    luma[y * width + x] = luma[(mark.Top - 2) * width + Math.Clamp(x, mark.Left, mark.Right - 1)];
                }
            }
        }

        return marks;
    }

    private static Mark? Read(Span<byte> luma, int width, int height, int left, int right, int top)
    {
        var length = right - left;
        int back = luma[(top - 1) * width + left + length / 2];
        if (Bar(luma, width, height, left, right, top, back) is not { } bottom || length > (bottom - top) * 24)
        {
            return null;
        }

        // Nothing above it as far as the other bar of an equals sign would be.
        for (var y = Math.Max(0, top - length * 2 / 3); y < top - 1; y++)
        {
            if (HasInk(luma, width, height, left + 1, right - 1, y, back))
            {
                return null;
            }
        }

        // The other bar of an equals sign, of the same length and thickness.
        for (var other = bottom + 1; other <= bottom + length * 2 / 3 && other < height - 2; other++)
        {
            if (!HasInk(luma, width, height, left + 1, right - 1, other, back))
            {
                continue;
            }

            // Its first row can be a soft edge.
            if (Bar(luma, width, height, left, right, other, back) is not { } end || Math.Abs((end - other) - (bottom - top)) > 2)
            {
                return null;
            }

            for (var y = end + 1; y < end + 1 + length / 3; y++)
            {
                if (HasInk(luma, width, height, left + 1, right - 1, y, back))
                {
                    return null;
                }
            }

            return new Mark('=', left, top, right, end);
        }

        // A dash sits in the middle of the letters beside it, so they reach well below it. A `p` beside an underscore only a little.
        var limit = bottom + Math.Max(2, length * 35 / 100);
        var hasLetter = false;
        for (var x = left - length; x < right + length; x++)
        {
            if (x >= left && x < right)
            {
                continue;
            }

            if (IsInk(luma, width, height, x, limit, back) || IsInk(luma, width, height, x, limit + 1, back))
            {
                return null;
            }

            for (var y = top - Math.Max(3, length / 2); !hasLetter && y < top - 1; y++)
            {
                hasLetter = IsInk(luma, width, height, x, y, back);
            }
        }

        return hasLetter ? new Mark('_', left, top, right, bottom) : null;
    }

    // The row below a flat bar that is free at both ends (the arm of an E hangs on its stem), or null.
    private static int? Bar(Span<byte> luma, int width, int height, int left, int right, int top, int back)
    {
        var middle = left + (right - left) / 2;
        var bottom = top + 1;
        while (bottom < height - 1 && Math.Abs(luma[bottom * width + middle] - back) >= Edge)
        {
            if ((++bottom - top) * 3 > right - left)
            {
                return null;
            }
        }

        for (var y = top; y < bottom; y++)
        {
            if (IsInk(luma, width, height, left - 2, y, back) || IsInk(luma, width, height, right + 1, y, back))
            {
                return null;
            }
        }

        return HasInk(luma, width, height, left, right, bottom, back) ? null : bottom;
    }

    private static bool HasInk(Span<byte> luma, int width, int height, int left, int right, int y, int back)
    {
        for (var x = left; x < right; x++)
        {
            if (IsInk(luma, width, height, x, y, back))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInk(Span<byte> luma, int width, int height, int x, int y, int back) =>
        x >= 0 && x < width && y >= 0 && y < height && Math.Abs(luma[y * width + x] - back) >= Edge * 2;
}
