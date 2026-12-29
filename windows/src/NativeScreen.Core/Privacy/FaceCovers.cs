namespace NativeScreen.Core;

/// <summary>
/// Turns the faces found in a recording into circles that glide, for Hide faces (spec/06 ADR-127, `FaceMaskScanner` on macOS).
///
/// A face is measured several times a second, and each measure is off by a few pixels. Drawn as they are, the cover shakes and
/// jumps. So the whole path of a face is collected first, then smoothed looking both ahead and back, which does not lag behind
/// the face. A cut in a film ends every path at that frame, so nothing slides from one shot into the next.
/// </summary>
public static class FaceCovers
{
    /// <summary>How long a face may go unseen (turned away, behind a hand) and still be the same one.</summary>
    private const double MaxGapMs = 1000;

    /// <summary>How far back from the first and on from the last sight a face is covered when no cut is that close.</summary>
    public const double MarginMs = 250;

    /// <summary>A cut this close to the first or last sight is where the face came or went.</summary>
    private const double MaxCutMs = 700;

    /// <summary>A changing picture is read this often. In between, the path is smooth enough to go without.</summary>
    private const double ReadGapMs = 80;

    /// <summary>The faces of one frame.</summary>
    public sealed record Sample(double Ms, IReadOnlyList<PrivateBox> Faces);

    /// <summary>A moment at which parts of the picture were replaced (`FrameTrace.CutsFrom`).</summary>
    public sealed record Cut(double Ms, bool[] Parts)
    {
        public bool IsLarge { get; } = FrameTrace.IsLargeCut(Parts);

        /// <summary>Whether the picture around `box` was replaced.</summary>
        public bool Hits(PrivateBox box)
        {
            const int columns = FrameTrace.CutColumns, rows = FrameTrace.CutRows;
            var left = Math.Clamp((int)((box.X - box.Width * 0.25) * columns), 0, columns - 1);
            var right = Math.Clamp((int)((box.MaxX + box.Width * 0.25) * columns), left, columns - 1);
            var top = Math.Clamp((int)((box.Y - box.Height * 0.25) * rows), 0, rows - 1);
            var bottom = Math.Clamp((int)((box.MaxY + box.Height * 0.25) * rows), top, rows - 1);
            var changed = 0;
            for (var row = top; row <= bottom; row++)
            {
                for (var column = left; column <= right; column++)
                {
                    changed += Parts[row * columns + column] ? 1 : 0;
                }
            }

            return changed * 2 > (right - left + 1) * (bottom - top + 1);
        }
    }

    private sealed class Path(double ms, PrivateBox box)
    {
        public List<(double Ms, PrivateBox Box)> Points { get; } = [(ms, box)];

        /// <summary>Reads without it since it was last seen.</summary>
        public int Misses { get; set; }
        public bool IsOpen { get; set; } = true;
        public (double Ms, PrivateBox Box) Last => Points[^1];
    }

    /// <summary>`aspect` is width / height of the picture. Samples are in order. The last one holds until `durationMs`.</summary>
    public static List<PrivateRegion> Regions(IReadOnlyList<Sample> samples, IReadOnlyList<Cut> cuts, double aspect, double durationMs)
    {
        var paths = new List<Path>();
        var nextCut = 0;
        foreach (var sample in samples)
        {
            for (; nextCut < cuts.Count && cuts[nextCut].Ms <= sample.Ms; nextCut++)
            {
                foreach (var path in paths.Where(path => path.IsOpen && cuts[nextCut].Ms > path.Last.Ms && cuts[nextCut].Hits(path.Last.Box)))
                {
                    path.IsOpen = false;
                }
            }

            var pairs = new List<(Path Path, int Face, double Cost)>();
            foreach (var path in paths.Where(path => path.IsOpen))
            {
                var last = path.Last;
                if (sample.Ms - last.Ms > MaxGapMs)
                {
                    path.IsOpen = false;
                    continue;
                }

                for (var face = 0; face < sample.Faces.Count; face++)
                {
                    var box = sample.Faces[face];
                    var size = Math.Max(last.Box.Height, box.Height);
                    var distance = Math.Sqrt(Math.Pow((last.Box.MidX - box.MidX) * aspect, 2) + Math.Pow(last.Box.MidY - box.MidY, 2)) / size;
                    if (distance < 0.8 && Math.Min(last.Box.Height, box.Height) > size * 0.6)
                    {
                        pairs.Add((path, face, distance));
                    }
                }
            }

            var usedPaths = new HashSet<Path>();
            var usedFaces = new HashSet<int>();
            foreach (var (path, face, _) in pairs.OrderBy(pair => pair.Cost))
            {
                if (usedPaths.Contains(path) || !usedFaces.Add(face))
                {
                    continue;
                }

                usedPaths.Add(path);
                path.Points.Add((sample.Ms, sample.Faces[face]));
                path.Misses = 0;
            }

            foreach (var path in paths.Where(path => path.IsOpen && !usedPaths.Contains(path)))
            {
                // Seen once and not again in the same shot: a pattern that looked like a face.
                path.IsOpen = ++path.Misses < 3 || path.Points.Count > 1;
            }

            for (var face = 0; face < sample.Faces.Count; face++)
            {
                if (!usedFaces.Contains(face))
                {
                    paths.Add(new Path(sample.Ms, sample.Faces[face]));
                }
            }
        }

        var lastMs = samples.Count > 0 ? samples[^1].Ms : 0;
        var regions = new List<PrivateRegion>();
        foreach (var path in paths.Where(path => path.Points.Count > 1 || path.Misses < 3))
        {
            var (first, last) = (path.Points[0], path.Last);
            var before = CameAt(cuts, first.Ms, first.Box);
            var after = WentAt(cuts, last.Ms, samples.FirstOrDefault(sample => sample.Ms > last.Ms)?.Ms ?? last.Ms, last.Box) ?? durationMs;
            var start = first.Ms - before <= MaxCutMs ? before : first.Ms - MarginMs;
            var end = last.Ms >= lastMs || after - last.Ms <= MaxCutMs ? after : last.Ms + MarginMs;
            regions.Add(new PrivateRegion { StartMs = Math.Round(start), EndMs = Math.Round(end), Points = Circles(path.Points, aspect) });
        }

        return regions;
    }

    // A picture that moves replaces the parts around it in frame after frame, and only some of those are read. The face may have
    // come with any of the small cuts since it could have been seen, so with the earliest. A large cut is always read at once.
    private static double CameAt(IReadOnlyList<Cut> cuts, double ms, PrivateBox box)
    {
        var came = 0.0;
        for (var index = cuts.Count - 1; index >= 0; index--)
        {
            var cut = cuts[index];
            if (cut.Ms > ms || !cut.Hits(box))
            {
                continue;
            }

            if (came > 0 && cut.Ms < ms - MarginMs)
            {
                break;
            }

            came = cut.Ms;
            if (cut.IsLarge || cut.Ms < ms - MarginMs)
            {
                break;
            }
        }

        return came;
    }

    // The same for where it went: with the last small cut before the next look, or else with the first cut after that.
    private static double? WentAt(IReadOnlyList<Cut> cuts, double ms, double nextMs, PrivateBox box)
    {
        double? went = null;
        foreach (var cut in cuts)
        {
            if (cut.Ms <= ms || !cut.Hits(box))
            {
                continue;
            }

            if (went is not null && cut.Ms > nextMs)
            {
                break;
            }

            went = cut.Ms;
            if (cut.IsLarge || cut.Ms > nextMs)
            {
                break;
            }
        }

        return went;
    }

    /// <summary>The circles over a face, as few as describe the smoothed path.</summary>
    private static List<double[]> Circles(List<(double Ms, PrivateBox Box)> path, double aspect)
    {
        double[] Circle(double ms, double x, double y, double height) => [Math.Round(ms), x - height / aspect / 2, y - height / 2, height / aspect, height];
        double[] Stored(double[] point) => Array.ConvertAll(point, PrivateTextScanner.Rounded);

        // Around the head, not only from the brows to the chin. A little higher than the middle for the same reason.
        var faces = path.ConvertAll(point =>
        {
            var size = Math.Max(point.Box.Width * aspect, point.Box.Height);
            return (point.Ms, X: point.Box.MidX, Y: point.Box.MidY - size * 0.05, Size: size * 1.6);
        });
        var xs = faces.Select(face => face.X).Order().ToList();
        var ys = faces.Select(face => face.Y).Order().ToList();
        var sizes = faces.Select(face => face.Size).Order().ToList();
        var usual = sizes[sizes.Count / 2];
        // An avatar or a photo does not move. Only the measures do.
        if ((xs[^1] - xs[0]) * aspect < usual * 0.06 && ys[^1] - ys[0] < usual * 0.06 && sizes[^1] < usual * 1.15)
        {
            return [Stored(Circle(faces[0].Ms, xs[xs.Count / 2], ys[ys.Count / 2], usual * 1.03))];
        }

        // Every 1/30 s: the position from about the nearest 0.3 s, the size from about 1.5 s, since a cover that grows and shrinks
        // is more noticeable than one that is a bit too large. Weights fade out on both sides alike.
        var (start, end) = (faces[0].Ms, faces[^1].Ms);
        var points = new List<double[]>();
        var from = 0;
        for (var step = 0; step <= Math.Max(1, (int)Math.Ceiling((end - start) / 33.3)); step++)
        {
            var ms = Math.Min(end, start + step * 33.3);
            while (from < faces.Count - 1 && faces[from].Ms < ms - 1500)
            {
                from++;
            }

            // A straight line through the neighbors instead of their average: at either end of the path all neighbors are on one
            // side, and an average would stay behind there.
            double x = 0, y = 0, size = 0, near = 0, wide = 0, slopeX = 0, slopeY = 0, offset = 0, spread = 0;
            for (var index = from; index < faces.Count && faces[index].Ms - ms <= 1500; index++)
            {
                var face = faces[index];
                var away = face.Ms - ms;
                var weight = Math.Exp(-away * away / (2 * 130 * 130)) + 1e-9;
                near += weight;
                offset += weight * away;
                spread += weight * away * away;
                x += weight * face.X;
                y += weight * face.Y;
                slopeX += weight * away * face.X;
                slopeY += weight * away * face.Y;
                var slow = Math.Exp(-away * away / (2 * 500 * 500));
                wide += slow;
                size += slow * face.Size;
            }

            var determinant = near * spread - offset * offset;
            (x, y) = determinant > near * near * 100
                ? ((spread * x - offset * slopeX) / determinant, (spread * y - offset * slopeY) / determinant)
                : (x / near, y / near);
            points.Add(Circle(ms, x, y, wide > 0 ? size / wide : usual));
        }

        return Thinned(points).ConvertAll(Stored);
    }

    /// <summary>Leaves out the points that lie on the way between their neighbors anyway.</summary>
    private static List<double[]> Thinned(List<double[]> points)
    {
        if (points.Count <= 2)
        {
            return points;
        }

        var kept = new List<double[]> { points[0] };
        var anchor = 0;
        for (var index = 2; index < points.Count; index++)
        {
            var isStraight = index - anchor < 60;
            for (var middle = anchor + 1; isStraight && middle < index; middle++)
            {
                var part = (points[middle][0] - points[anchor][0]) / Math.Max(1, points[index][0] - points[anchor][0]);
                for (var value = 1; value <= 4; value++)
                {
                    isStraight &= Math.Abs(points[anchor][value] + (points[index][value] - points[anchor][value]) * part - points[middle][value]) < 0.00012;
                }
            }

            if (!isStraight)
            {
                kept.Add(points[index - 1]);
                anchor = index - 1;
            }
        }

        kept.Add(points[^1]);
        return kept;
    }

    // MARK: Reading the video

    /// <summary>
    /// `find` returns the faces of one frame, `isDue` whether it put something off that has to be read by now, also when the
    /// picture stopped changing. The rest is as in `PrivateTextScanner.Scan`.
    /// </summary>
    public static List<PrivateRegion>? Scan(
        IEnumerable<VideoFrame> frames,
        double durationMs,
        Func<VideoFrame, List<PrivateBox>> find,
        Func<double, bool> isDue,
        Action<VideoFrame> release,
        Func<double, List<PrivateRegion>, bool> progress,
        CancellationToken cancel)
    {
        var samples = new List<Sample>();
        var cuts = new List<Cut>();
        var (previous, trace, lastRead) = (new FrameTrace(), new FrameTrace(), new FrameTrace());
        double? lastReadMs = null;
        var hasPrevious = false;
        // The newest frame that was too soon to read. Read later if the picture stops there.
        VideoFrame? skipped = null;
        var aspect = 1.0;
        var reported = Environment.TickCount64;
        void Read(VideoFrame frame)
        {
            cancel.ThrowIfCancellationRequested();
            samples.Add(new Sample(frame.PresentationMs, find(frame)));
        }

        foreach (var frame in frames)
        {
            cancel.ThrowIfCancellationRequested();
            var ms = frame.PresentationMs;
            aspect = (double)frame.Width / Math.Max(1, frame.Height);
            trace.ReadGrid(frame);
            var isCut = !hasPrevious;
            if (hasPrevious && trace.CutsFrom(previous) is { } parts)
            {
                // A small one is only noted: what is found up to 700 ms after it is covered back to it.
                cuts.Add(new Cut(ms, parts));
                isCut = FrameTrace.IsLargeCut(parts);
            }

            hasPrevious = true;
            var isChanged = lastReadMs is null || trace.IsChangedFrom(lastRead);
            if (isCut || isChanged && !(ms - lastReadMs < ReadGapMs) || isDue(ms))
            {
                if (skipped is { } waiting)
                {
                    // The last picture before a cut, so a path reaches up to it.
                    if (isCut)
                    {
                        Read(waiting);
                    }

                    release(waiting);
                    skipped = null;
                }

                Read(frame);
                lastRead.ReadGrid(frame);
                release(frame);
                lastReadMs = ms;
            }
            else if (isChanged)
            {
                if (skipped is { } older)
                {
                    release(older);
                }

                skipped = frame;
            }
            else
            {
                release(frame);
            }

            (previous, trace) = (trace, previous);
            if (Environment.TickCount64 - reported > 1500)
            {
                reported = Environment.TickCount64;
                if (!progress(Math.Min(1, ms / Math.Max(1, durationMs)), Regions(samples, cuts, aspect, ms)))
                {
                    return null;
                }
            }
        }

        cancel.ThrowIfCancellationRequested();
        if (skipped is { } last)
        {
            Read(last);
            release(last);
        }

        return Regions(samples, cuts, aspect, Math.Max(durationMs, samples.Count > 0 ? samples[^1].Ms : 0));
    }
}
