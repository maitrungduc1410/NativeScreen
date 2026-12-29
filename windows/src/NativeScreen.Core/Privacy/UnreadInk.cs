namespace NativeScreen.Core;

/// <summary>
/// Finds letters that text recognition passed over (spec/06 ADR-127): `postgres` and `5432/app` came back for a whole address, and
/// the password between them did not. Those pieces are read again on their own, and what still cannot be read counts as private
/// where a value belongs. Pure.
/// </summary>
public static class UnreadInk
{
    /// <summary>Stands for a letter that could not be read.</summary>
    public const char Letter = '\uFFFD';

    private const int Contrast = 40;

    /// <summary>A piece of `lines[Line]`, as shares of the frame.</summary>
    public readonly record struct Run(int Line, PrivateBox Box);

    /// <summary>`other` is another read of the same picture: what it read is not missing.</summary>
    public static List<Run> Find(ReadOnlySpan<byte> luma, int width, int height, IReadOnlyList<List<PrivateText.Word>> lines, IReadOnlyList<List<PrivateText.Word>> other)
    {
        var runs = new List<Run>();
        var words = other.SelectMany(line => line).ToList();
        var counts = new int[64];
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var top = Math.Clamp((int)(line.Min(word => word.Box.Y) * height), 0, height - 1);
            var bottom = Math.Clamp((int)Math.Ceiling(line.Max(word => word.Box.MaxY) * height), top + 1, height);
            var size = bottom - top;
            var start = Math.Clamp((int)(line.Min(word => word.Box.X) * width), 0, width - 1);
            if (size < 6)
            {
                continue;
            }

            // The most common brightness is the background.
            Array.Clear(counts);
            var last = Math.Min(width, (int)(line.Max(word => word.Box.MaxX) * width) + size * 4);
            for (var y = top; y < bottom; y++)
            {
                foreach (var value in luma.Slice(y * width + start, last - start))
                {
                    counts[value >> 2]++;
                }
            }

            var background = Array.IndexOf(counts, counts.Max()) * 4 + 2;
            var room = size * 0.2 / width;
            var (from, to, blank) = (-1, -1, 0);
            void Close()
            {
                // Letters have gaps between them, a line or a box has none.
                if (from >= 0 && to - from >= size * 1.2 && blank * 25 >= to - from)
                {
                    runs.Add(new Run(index, PrivateBox.Between((double)from / width, (double)top / height, (double)to / width, (double)bottom / height)));
                }

                from = -1;
            }

            var reached = start;
            for (var x = start; x < width && x - reached <= size * 2.5; x++)
            {
                var at = (x + 0.5) / width;
                if (line.Exists(word => at >= word.Box.X - room && at <= word.Box.MaxX + room))
                {
                    Close();
                    reached = x;
                    continue;
                }

                var isInk = false;
                for (var y = top; y < bottom && !isInk; y++)
                {
                    isInk = Math.Abs(luma[y * width + x] - background) >= Contrast;
                }

                if (!isInk)
                {
                    continue;
                }

                if (from >= 0 && x - to > size * 0.7)
                {
                    Close();
                }

                if (from < 0)
                {
                    (from, blank) = (x, 0);
                }
                else
                {
                    blank += x - to;
                }

                to = x + 1;
                reached = x;
            }

            Close();
        }

        runs.RemoveAll(run => words.Where(word => Math.Abs(word.Box.MidY - run.Box.MidY) < run.Box.Height * 0.5)
            .Sum(word => Math.Max(0, Math.Min(word.Box.MaxX, run.Box.MaxX) - Math.Max(word.Box.X, run.Box.X))) > run.Box.Width * 0.7);
        return runs;
    }

    /// <summary>A word in place of letters that stay unread, about as long as they are.</summary>
    public static PrivateText.Word Placeholder(PrivateBox box, double aspect) =>
        new(new string(Letter, Math.Max(1, (int)Math.Round(box.Width * aspect / (box.Height * 0.6)))), box);
}
