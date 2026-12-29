using System.Runtime.InteropServices.WindowsRuntime;
using NativeScreen.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace NativeScreen.Intelligence;

/// <summary>
/// Finds private text and faces in every part of a recording, on device (spec/06 ADR-127). `PrivateTextScanner` and
/// `FaceCovers` decide which frames are read and what follows from it; this gives them the frames and reads them.
/// </summary>
public static class PrivateScanner
{
    /// <summary>The share done and what was found up to there.</summary>
    public delegate void Progress(double fraction, List<PrivateRegion> found);

    /// <summary>Null when Windows has no text recognition language. Throws when cancelled or when the video cannot be read.</summary>
    public static async Task<List<PrivateRegion>?> TextAsync(string videoPath, IReadOnlyList<string> phrases, Progress? progress, CancellationToken cancel)
    {
        // One for each of the two reads that run at the same time.
        var (engine, second) = (OcrEngine.TryCreateFromUserProfileLanguages(), OcrEngine.TryCreateFromUserProfileLanguages());
        if (engine is null || second is null)
        {
            return null;
        }

        return await InBackground(() =>
        {
            using var video = new VideoPass(videoPath, cancel);
            var regions = PrivateTextScanner.Scan(
                video.Read(_ => true),
                video.DurationMs,
                (frame, known) => FindText(engine, second, frame, [.. phrases, .. known]),
                frame => video.Pool.Return(frame.Nv12),
                Reporter(progress, cancel),
                cancel);
            video.ThrowIfFailed();
            return regions;
        });
    }

    /// <summary>Throws when cancelled or when the video cannot be read.</summary>
    public static async Task<List<PrivateRegion>> FacesAsync(string videoPath, Progress? progress, CancellationToken cancel) =>
        await InBackground(() =>
        {
            using var video = new VideoPass(videoPath, cancel);
            using var finder = new FaceFinder(video.DurationMs);
            var regions = FaceCovers.Scan(video.Read(_ => true), video.DurationMs, finder.Find, finder.IsDue, frame => video.Pool.Return(frame.Nv12), Reporter(progress, cancel), cancel);
            video.ThrowIfFailed();
            return regions;
        }) ?? [];

    private static Func<double, List<PrivateRegion>, bool> Reporter(Progress? progress, CancellationToken cancel) => (fraction, found) =>
    {
        progress?.Invoke(fraction, found);
        return !cancel.IsCancellationRequested;
    };

    // On a thread of its own below normal priority: a scan takes a while and must not slow down the editor.
    private static Task<T> InBackground<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (OperationCanceledException exception)
            {
                done.SetCanceled(exception.CancellationToken);
            }
            catch (Exception exception)
            {
                done.SetException(exception);
            }
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Private scan" }.Start();
        return done.Task;
    }

    // MARK: Text

    /// <summary>
    /// Reads the frame twice, at its own size and at another one. Recognition misses a few lines at any size, but rarely the
    /// same ones at both.
    /// </summary>
    private static List<PrivateTextScanner.Hit> FindText(OcrEngine engine, OcrEngine second, VideoFrame frame, IReadOnlyCollection<string> phrases)
    {
        var (width, height) = (frame.Width, frame.Height);
        var luma = frame.Nv12.AsSpan(0, width * height).ToArray();
        var signs = ReadingAids.TakeOut(luma, width, height).ConvertAll(mark => new PrivateText.Word(
            mark.Sign.ToString(),
            PrivateBox.Between((double)mark.Left / width, (double)mark.Top / height, (double)mark.Right / width, (double)mark.Bottom / height)));
        var limit = (double)OcrEngine.MaxImageDimension / Math.Max(width, height);
        // Letters are small in a small picture, and enlarging a large one costs too much.
        var other = Math.Min(limit, height > 1600 ? 0.75 : 1.5);
        var first = limit < 1 ? null : Read(engine, luma, width, height);
        var again = Read(second, Scaled(luma, width, height, other, out var otherWidth, out var otherHeight), otherWidth, otherHeight);
        var aspect = (double)width / height;
        var otherLines = again.GetAwaiter().GetResult();
        var hits = PrivateText.Hits(otherLines, signs, aspect, phrases);
        if (first is not null)
        {
            var lines = first.GetAwaiter().GetResult();
            ReadAgain(engine, luma, width, height, lines, otherLines);
            hits.AddRange(PrivateText.Hits(lines, signs, aspect, phrases));
        }

        return PrivateTextScanner.Merged(hits);
    }

    private static async Task<List<List<PrivateText.Word>>> Read(OcrEngine engine, byte[] luma, int width, int height)
    {
        // Recognition skips a line that touches the edge, so there is a margin above and below.
        var margin = Math.Clamp(((int)OcrEngine.MaxImageDimension - height) / 2, 0, 48);
        var padded = new byte[width * (height + margin * 2)];
        padded.AsSpan(0, width * margin).Fill(MostCommon(luma.AsSpan(0, width)));
        luma.AsSpan(0, width * height).CopyTo(padded.AsSpan(width * margin));
        padded.AsSpan(width * (margin + height)).Fill(MostCommon(luma.AsSpan(width * (height - 1), width)));
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(padded.AsBuffer(), BitmapPixelFormat.Gray8, width, height + margin * 2);
        var result = await engine.RecognizeAsync(bitmap);
        return result.Lines.Select(line => line.Words.Select(word =>
        {
            // The box ends at the baseline, and is only as high as a dot for a dot.
            var box = word.BoundingRect;
            var room = box.Height * 0.15;
            return new PrivateText.Word(word.Text, new PrivateBox(box.X / width, (box.Y - margin - room) / height, box.Width / width, (box.Height + room * 2) / height));
        }).ToList()).ToList();
    }

    private static byte MostCommon(ReadOnlySpan<byte> values)
    {
        Span<int> counts = stackalloc int[256];
        var best = 0;
        foreach (var value in values)
        {
            if (++counts[value] > counts[best])
            {
                best = value;
            }
        }

        return (byte)best;
    }

    /// <summary>Reads what both reads left out, each piece on a line of its own, and adds it to its line.</summary>
    private static void ReadAgain(OcrEngine engine, byte[] luma, int width, int height, List<List<PrivateText.Word>> lines, List<List<PrivateText.Word>> other)
    {
        var runs = UnreadInk.Find(luma, width, height, lines, other);
        if (runs.Count == 0)
        {
            return;
        }

        var pieces = new List<(UnreadInk.Run Run, int X, int Y, int Width, int Height, int At)>();
        var (sheetWidth, sheetHeight) = (0, 0);
        foreach (var run in runs)
        {
            var size = (int)(run.Box.Height * height);
            var x = Math.Max(0, (int)(run.Box.X * width) - size / 6);
            var y = (int)(run.Box.Y * height);
            var pieceWidth = Math.Min(width - x, (int)(run.Box.Width * width) + size / 3);
            var pieceHeight = Math.Min(height - y, size);
            if (sheetHeight + size * 2 > OcrEngine.MaxImageDimension)
            {
                break;
            }

            pieces.Add((run, x, y, pieceWidth, pieceHeight, sheetHeight + size / 2));
            sheetWidth = Math.Max(sheetWidth, pieceWidth + size * 2);
            sheetHeight += size * 2;
        }

        sheetWidth = Math.Max(sheetWidth, 64);
        sheetHeight = Math.Max(sheetHeight, 64);
        var sheet = new byte[sheetWidth * sheetHeight];
        Array.Fill(sheet, luma[pieces[0].Y * width + pieces[0].X]);
        foreach (var (_, x, y, pieceWidth, pieceHeight, at) in pieces)
        {
            // Its own background around it.
            var rows = Math.Min(sheetHeight - at + pieceHeight / 2, pieceHeight * 2);
            for (var row = 0; row < rows; row++)
            {
                sheet.AsSpan((at - pieceHeight / 2 + row) * sheetWidth, sheetWidth).Fill(luma[y * width + x]);
            }

            for (var row = 0; row < pieceHeight; row++)
            {
                luma.AsSpan((y + row) * width + x, pieceWidth).CopyTo(sheet.AsSpan((at + row) * sheetWidth + pieceHeight));
            }
        }

        foreach (var word in Read(engine, sheet, sheetWidth, sheetHeight).GetAwaiter().GetResult().SelectMany(line => line))
        {
            var middle = word.Box.MidY * sheetHeight;
            var piece = pieces.Find(piece => middle >= piece.At - piece.Height * 0.5 && middle < piece.At + piece.Height * 1.5);
            if (piece.Height > 0)
            {
                var left = word.Box.X * sheetWidth - piece.Height + piece.X;
                var top = word.Box.Y * sheetHeight - piece.At + piece.Y;
                lines[piece.Run.Line].Add(word with { Box = new PrivateBox(left / width, top / height, word.Box.Width * sheetWidth / width, word.Box.Height * sheetHeight / height) });
            }
        }

        foreach (var run in UnreadInk.Find(luma, width, height, lines, other))
        {
            lines[run.Line].Add(UnreadInk.Placeholder(run.Box, (double)width / height));
        }

        foreach (var line in lines)
        {
            line.Sort((a, b) => a.Box.X.CompareTo(b.Box.X));
        }
    }

    private static byte[] Scaled(byte[] luma, int width, int height, double scale, out int scaledWidth, out int scaledHeight)
    {
        var (toWidth, toHeight) = (Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)));
        (scaledWidth, scaledHeight) = (toWidth, toHeight);
        var scaled = new byte[toWidth * toHeight];
        var columns = new (int At, int Part)[toWidth];
        for (var x = 0; x < toWidth; x++)
        {
            var at = Math.Clamp((x + 0.5) / scale - 0.5, 0, width - 1.001);
            columns[x] = ((int)at, (int)((at - (int)at) * 256));
        }

        for (var y = 0; y < toHeight; y++)
        {
            var at = Math.Clamp((y + 0.5) / scale - 0.5, 0, Math.Max(0, height - 1.001));
            var row = (int)at;
            var part = (int)((at - row) * 256);
            var above = luma.AsSpan(row * width, width);
            var below = luma.AsSpan(Math.Min(height - 1, row + 1) * width, width);
            var target = scaled.AsSpan(y * toWidth, toWidth);
            for (var x = 0; x < target.Length; x++)
            {
                var (column, share) = columns[x];
                var next = Math.Min(width - 1, column + 1);
                var top = above[column] * (256 - share) + above[next] * share;
                var bottom = below[column] * (256 - share) + below[next] * share;
                target[x] = (byte)((top * (256 - part) + bottom * part + 32768) >> 16);
            }
        }

        return scaled;
    }

    // MARK: Faces

    /// <summary>
    /// The whole frame finds large faces, six overlapping parts the small ones: in a 4K recording down to about 28 pixels. A
    /// part that looks the same as when it was last read is not read again. A part that changes but has shown no face of its own,
    /// such as each of the six when a camera fills the picture, is read less often.
    /// </summary>
    private sealed class FaceFinder(double durationMs) : IDisposable
    {
        private const int Columns = 3;
        private const int Rows = 2;

        // How much wider than its share of the frame a part is.
        private const double Overlap = 1.18;

        // The parts are read side by side with one thread each. One detector with as many threads takes three times the work: they
        // mostly wait for each other on a model this small.
        private readonly FaceLandmarkDetector[] detectors = Enumerable.Range(0, Math.Clamp(Environment.ProcessorCount / 4, 1, 4)).Select(_ => new FaceLandmarkDetector(threads: 1)).ToArray();
        // A new small face is covered this far back from where it is first seen, so finding it later than that would show it.
        private const double PartGapMs = FaceCovers.MarginMs - 10;

        private readonly double[] readAt = Enumerable.Repeat(double.NegativeInfinity, Columns * Rows + 1).ToArray();
        private readonly bool[] hasOwn = new bool[Columns * Rows + 1];
        private double dueMs = double.PositiveInfinity;
        private FrameTrace? lastTrace;

        private readonly (FrameTrace? Trace, List<(PrivateBox Box, float Score)> Faces)[] parts = new (FrameTrace?, List<(PrivateBox, float)>)[Columns * Rows + 1];

        public void Dispose() => Array.ForEach(detectors, detector => detector.Dispose());

        public bool IsDue(double ms) => ms >= dueMs;

        public List<PrivateBox> Find(VideoFrame frame)
        {
            var ms = frame.PresentationMs;
            var trace = new FrameTrace();
            trace.ReadGrid(frame);
            var changed = Enumerable.Range(0, parts.Length).Where(index => parts[index].Trace is not { } last || trace.IsChangedFrom(last, Area(index))).ToList();
            // After a cut everything is new, and nothing can be put off past the end.
            var readsAll = lastTrace is null || FrameTrace.IsLargeCut(trace.CutsFrom(lastTrace)) || ms > durationMs - PartGapMs;
            lastTrace = trace;
            dueMs = double.PositiveInfinity;
            if (!readsAll)
            {
                foreach (var index in changed.Where(index => index < Columns * Rows && !hasOwn[index] && ms - readAt[index] < PartGapMs).ToList())
                {
                    changed.Remove(index);
                    dueMs = Math.Min(dueMs, readAt[index] + PartGapMs);
                }
            }

            foreach (var index in changed)
            {
                readAt[index] = ms;
            }

            var next = -1;
            Parallel.For(0, Math.Min(detectors.Length, changed.Count), worker =>
            {
                for (var at = Interlocked.Increment(ref next); at < changed.Count; at = Interlocked.Increment(ref next))
                {
                    var index = changed[at];
                    var area = Area(index);
                    var (left, top) = ((int)(area.X * frame.Width), (int)(area.Y * frame.Height));
                    parts[index] = (trace, detectors[worker].DetectAll(
                        frame, left, top, Math.Min(frame.Width - left, (int)(area.Width * frame.Width)), Math.Min(frame.Height - top, (int)(area.Height * frame.Height))).ToList());
                }
            });
            var found = parts.SelectMany((part, index) => part.Faces.Select(face => (face.Box, Part: index))).ToList();
            Array.Clear(hasOwn);

            // A face cut off at the edge of a part is seen whole by another part.
            var faces = new List<PrivateBox>();
            // Large ones first, and the whole frame before its parts.
            foreach (var (box, part) in found.OrderByDescending(face => face.Part == Columns * Rows).ThenByDescending(face => face.Box.Width * face.Box.Height))
            {
                if (!faces.Exists(other => Shared(other, box) > Math.Min(box.Width * box.Height, other.Width * other.Height) * 0.5))
                {
                    faces.Add(box);
                    hasOwn[part] = true;
                }
            }

            return faces.ConvertAll(box => FromBrowsToChin(box, (double)frame.Width / frame.Height));
        }

        private static PrivateBox Area(int index)
        {
            if (index == Columns * Rows)
            {
                return new PrivateBox(0, 0, 1, 1);
            }

            const double width = Overlap / Columns, height = Overlap / Rows;
            return new PrivateBox((1 - width) * (index % Columns) / (Columns - 1), (1 - height) * (index / Columns) / (Rows - 1), width, height);
        }

        // The detector's box reaches from the hairline to the chin. `FaceCovers` expects a square from the brows down.
        private static PrivateBox FromBrowsToChin(PrivateBox box, double aspect)
        {
            var size = Math.Max(box.Width * aspect, box.Height * 0.75);
            return new PrivateBox(box.MidX - size / aspect / 2, box.MaxY - size, size / aspect, size);
        }

        private static double Shared(PrivateBox a, PrivateBox b) =>
            Math.Max(0, Math.Min(a.MaxX, b.MaxX) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.MaxY, b.MaxY) - Math.Max(a.Y, b.Y));
    }
}
