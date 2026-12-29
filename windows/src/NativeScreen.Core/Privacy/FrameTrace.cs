using System.Numerics;

namespace NativeScreen.Core;

/// <summary>
/// A small stand-in for a frame that is cheap to keep for every frame (`Trace` on macOS, spec/06 ADR-127): for each pixel row, how
/// much the brightness changes along it in `Bands` parts of its width. A line of text has the same numbers wherever it is
/// scrolled to, also when it is selected.
/// </summary>
public sealed class FrameTrace
{
    public const int Bands = 48;
    public const int CutColumns = 16;
    public const int CutRows = 12;
    private const int SamplesPerBand = 9;
    private const int Columns = Bands * SamplesPerBand;
    private const int GridStep = 8;

    // Video luma runs from 16 to 235; the limits below are for 0 to 255.
    private const float FullRange = 255f / 219;

    // 14 of 255.
    private const int ChangeLimit = 12;

    // `Bands` columns of `Rows` numbers each.
    private float[] detail = [];
    // Brightness at every eighth row.
    private byte[] grid = [];

    /// <summary>0 for a picture too small to compare.</summary>
    public int Rows { get; private set; }

    /// <summary>The brightness grid, enough for `IsChangedFrom` and `CutsFrom`. The rest comes with `ReadDetail`.</summary>
    public void ReadGrid(VideoFrame frame)
    {
        var stride = frame.Width / Columns;
        Rows = stride > 0 ? frame.Height : 0;
        if (Rows == 0)
        {
            grid = [];
            return;
        }

        var size = (Rows + GridStep - 1) / GridStep * Columns;
        if (grid.Length != size)
        {
            grid = new byte[size];
        }

        for (int row = 0, at = 0; row < Rows; row += GridStep)
        {
            var pixels = frame.Nv12.AsSpan(row * frame.Width, frame.Width);
            for (var column = 0; column < Columns; column++)
            {
                grid[at++] = pixels[column * stride];
            }
        }
    }

    public void ReadDetail(VideoFrame frame)
    {
        if (Rows == 0)
        {
            return;
        }

        if (detail.Length != Rows * Bands)
        {
            detail = new float[Rows * Bands];
        }

        var stride = frame.Width / Columns;
        for (var row = 0; row < Rows; row++)
        {
            var pixels = frame.Nv12.AsSpan(row * frame.Width, frame.Width);
            int last = pixels[0];
            for (var band = 0; band < Bands; band++)
            {
                var sum = 0;
                for (var sample = band * SamplesPerBand + 1; sample <= (band + 1) * SamplesPerBand && sample < Columns; sample++)
                {
                    int next = pixels[sample * stride];
                    sum += Math.Abs(next - last);
                    last = next;
                }

                detail[band * Rows + row] = sum * FullRange;
            }
        }
    }

    /// <summary>The share of points whose brightness changed. 1 for another size.</summary>
    public double ChangeFrom(FrameTrace old) => Rows > 0 && old.grid.Length == grid.Length ? (double)ChangedPoints(old) / grid.Length : 1;

    public bool IsChangedFrom(FrameTrace old) => Rows == 0 || old.grid.Length != grid.Length || ChangedPoints(old) >= 3;

    /// <summary>The same for a part of the frame.</summary>
    public bool IsChangedFrom(FrameTrace old, PrivateBox area)
    {
        if (Rows == 0 || old.grid.Length != grid.Length)
        {
            return true;
        }

        var gridRows = grid.Length / Columns;
        var (left, right) = ((int)Math.Clamp(area.X * Columns, 0, Columns), (int)Math.Clamp(Math.Ceiling(area.MaxX * Columns), 0, Columns));
        var (top, bottom) = ((int)Math.Clamp(area.Y * gridRows, 0, gridRows), (int)Math.Clamp(Math.Ceiling(area.MaxY * gridRows), 0, gridRows));
        var changed = 0;
        for (var row = top; row < bottom; row++)
        {
            for (var index = row * Columns + left; index < row * Columns + right; index++)
            {
                changed += Math.Abs(grid[index] - old.grid[index]) > ChangeLimit ? 1 : 0;
            }
        }

        return changed >= 3;
    }

    private int ChangedPoints(FrameTrace old)
    {
        var changed = 0;
        for (var index = 0; index < grid.Length; index++)
        {
            changed += Math.Abs(grid[index] - old.grid[index]) > ChangeLimit ? 1 : 0;
        }

        return changed;
    }

    /// <summary>
    /// Where the picture was replaced rather than moved: a cut in a film, or another page. One flag for each of `CutColumns` x
    /// `CutRows` parts of the frame. Null when nowhere.
    /// </summary>
    public bool[]? CutsFrom(FrameTrace old)
    {
        var flags = new bool[CutColumns * CutRows];
        if (Rows == 0 || old.grid.Length != grid.Length)
        {
            Array.Fill(flags, true);
            return flags;
        }

        var gridRows = grid.Length / Columns;
        const int width = Columns / CutColumns;
        Span<long> sums = stackalloc long[flags.Length];
        Span<long> counts = stackalloc long[flags.Length];
        for (var row = 0; row < gridRows; row++)
        {
            for (var column = 0; column < CutColumns; column++)
            {
                var part = row * CutRows / gridRows * CutColumns + column;
                var start = row * Columns + column * width;
                for (var index = start; index < start + width; index++)
                {
                    sums[part] += Math.Abs(grid[index] - old.grid[index]);
                }

                counts[part] += width;
            }
        }

        var any = false;
        for (var part = 0; part < flags.Length; part++)
        {
            flags[part] = sums[part] * FullRange > 16 * Math.Max(1, counts[part]);
            any |= flags[part];
        }

        return any ? flags : null;
    }

    /// <summary>
    /// Whether so much was replaced that the next look cannot wait. A person who moves in front of a camera flags a few parts in
    /// nearly every frame, and reading all of those takes longer than the recording.
    /// </summary>
    public static bool IsLargeCut(bool[]? parts) => parts is not null && parts.Count(part => part) * 4 >= parts.Length;

    /// <summary>How different the rows from `top` to `bottom` of `old` are from the rows `shift` further down here, 0 (same) to 1.</summary>
    public float DifferenceFrom(FrameTrace old, int top, int bottom, int firstBand, int lastBand, int shift)
    {
        var count = bottom - top;
        if (count <= 0 || top < 0 || bottom > old.Rows || top + shift < 0 || bottom + shift > Rows)
        {
            return 1;
        }

        var (changed, total) = (0f, 0f);
        for (var band = firstBand; band <= lastBand; band++)
        {
            var a = old.detail.AsSpan(band * old.Rows + top, count);
            var b = detail.AsSpan(band * Rows + top + shift, count);
            var index = 0;
            if (Vector.IsHardwareAccelerated && count >= Vector<float>.Count)
            {
                var (difference, sum) = (Vector<float>.Zero, Vector<float>.Zero);
                for (; index <= count - Vector<float>.Count; index += Vector<float>.Count)
                {
                    var (x, y) = (new Vector<float>(a[index..]), new Vector<float>(b[index..]));
                    difference += Vector.Abs(x - y);
                    sum += x + y;
                }

                changed += Vector.Sum(difference);
                total += Vector.Sum(sum);
            }

            for (; index < count; index++)
            {
                changed += Math.Abs(a[index] - b[index]);
                total += a[index] + b[index];
            }
        }

        // Next to nothing there: a blank line says nothing about where it went.
        return total > (float)count * (lastBand - firstBand + 1) * 2 ? changed / total : 1;
    }
}
