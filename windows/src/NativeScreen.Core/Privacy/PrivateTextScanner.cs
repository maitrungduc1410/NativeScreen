namespace NativeScreen.Core;

/// <summary>
/// Finds private text for `PrivateRegions` (spec/06 ADR-127). The frames come once, in order. Text recognition is slow, so it
/// reads a frame only when the picture changed, and the frames between two reads are followed by how far the lines moved. Where
/// that fails, a frame in between is read too. Pure: the frames and the recognition come from the caller.
/// </summary>
public static class PrivateTextScanner
{
    /// <summary>How long something may go unread before its region ends.</summary>
    private const double MaxGapMs = 300;

    /// <summary>Changed frames closer together than this are followed, never read.</summary>
    private const double MinReadGapMs = 60;

    /// <summary>While the picture keeps changing, at least one frame is read this often.</summary>
    private const double MaxWindowMs = 500;

    /// <summary>
    /// A picture that stays is read a second time after this. Right after a change the video is still blurred by compression,
    /// and what the first read misses would stay uncovered for as long as the picture stands.
    /// </summary>
    private const double SecondLookMs = 400;

    /// <summary>One line found in one frame.</summary>
    public readonly record struct Hit(string Text, PrivateBox Box);

    /// <summary>What was found at one moment. Two samples in a row bound a stretch in which nothing else was seen.</summary>
    public sealed class Sample(double ms, List<Hit> hits)
    {
        public double Ms { get; } = ms;
        public List<Hit> Hits { get; set; } = hits;
    }

    // MARK: Regions from samples

    private sealed class Chain(string text, double ms, PrivateBox box)
    {
        public string Text { get; set; } = text;
        public List<(double Ms, PrivateBox Box)> Points { get; } = [(ms, box)];
        public double? EndMs { get; set; }
    }

    public static List<PrivateRegion> Regions(IReadOnlyList<Sample> samples, double durationMs)
    {
        var chains = new List<Chain>();
        var open = new List<Chain>();
        foreach (var sample in samples)
        {
            open.RemoveAll(chain => chain.EndMs is { } end && sample.Ms - end > MaxGapMs);
            var pairs = new List<(Chain Chain, int Hit, double Cost)>();
            for (var index = 0; index < sample.Hits.Count; index++)
            {
                var hit = sample.Hits[index];
                foreach (var chain in open)
                {
                    var last = chain.Points[^1].Box;
                    var sameText = IsSameText(chain.Text, hit.Text);
                    if (sameText || IsSameSpot(last, hit.Box))
                    {
                        // The same text wins over the same place: after a scroll by one line, each line sits where another was.
                        pairs.Add((chain, index, Distance(last, hit.Box) + (sameText ? 0 : 10)));
                    }
                }
            }

            var usedChains = new HashSet<Chain>();
            var usedHits = new HashSet<int>();
            foreach (var (chain, index, _) in pairs.OrderBy(pair => pair.Cost))
            {
                if (usedChains.Contains(chain) || !usedHits.Add(index))
                {
                    continue;
                }

                usedChains.Add(chain);
                chain.Points.Add((sample.Ms, sample.Hits[index].Box));
                chain.Text = sample.Hits[index].Text;
                chain.EndMs = null;
            }

            // Covered until the first sample without it.
            foreach (var chain in open.Where(chain => !usedChains.Contains(chain)))
            {
                chain.EndMs ??= sample.Ms;
            }

            for (var index = 0; index < sample.Hits.Count; index++)
            {
                if (!usedHits.Contains(index))
                {
                    var chain = new Chain(sample.Hits[index].Text, sample.Ms, sample.Hits[index].Box);
                    chains.Add(chain);
                    open.Add(chain);
                }
            }
        }

        var regions = new List<PrivateRegion>();
        foreach (var chain in chains)
        {
            var end = chain.EndMs ?? durationMs;
            if (end <= chain.Points[0].Ms)
            {
                continue;
            }

            var kept = new List<(double Ms, PrivateBox Box)>();
            foreach (var point in chain.Points)
            {
                // Two reads of a line that did not move differ by a pixel or two. One box over both keeps the cover still.
                if (kept.Count > 0 && kept[^1].Box is var last
                    && Math.Abs(last.MidY - point.Box.MidY) < 0.0025 && IsSameSpot(last, point.Box)
                    && Math.Abs(last.X - point.Box.X) < 0.01 && Math.Abs(last.MaxX - point.Box.MaxX) < 0.01
                    && last.Union(point.Box) is var joined && joined.Height <= point.Box.Height * 1.35)
                {
                    kept[^1] = (kept[^1].Ms, joined);
                    continue;
                }

                kept.Add(point);
            }

            regions.Add(new PrivateRegion
            {
                StartMs = chain.Points[0].Ms,
                EndMs = end,
                Points = kept.ConvertAll<double[]>(point => [Math.Round(point.Ms), Rounded(point.Box.X), Rounded(point.Box.Y), Rounded(point.Box.Width), Rounded(point.Box.Height)])
            });
        }

        return regions;
    }

    internal static double Rounded(double value) => Math.Round(value * 100_000) / 100_000;

    private static double Distance(PrivateBox a, PrivateBox b) => Math.Sqrt(Math.Pow(a.MidX - b.MidX, 2) + Math.Pow(a.MidY - b.MidY, 2));

    /// <summary>
    /// On the same line, give or take what recognition shifts a box by. Lines of a code editor are about 0.024 of the frame
    /// apart, so "near" has to be measured in box heights, not in shares of the frame.
    /// </summary>
    public static bool IsSameSpot(PrivateBox a, PrivateBox b)
    {
        var overlap = Math.Min(a.MaxX, b.MaxX) - Math.Max(a.X, b.X);
        return Math.Abs(a.MidY - b.MidY) <= Math.Min(a.Height, b.Height) * 0.3 && overlap >= Math.Min(a.Width, b.Width) * 0.6;
    }

    /// <summary>The same text with a few characters read differently.</summary>
    public static bool IsSameText(string a, string b)
    {
        static char[] Letters(string text) => text.ToLowerInvariant().Where(char.IsLetterOrDigit).Take(80).ToArray();
        var (x, y) = (Letters(a), Letters(b));
        if (x.AsSpan().SequenceEqual(y))
        {
            return true;
        }

        var longest = Math.Max(x.Length, y.Length);
        if (longest == 0 || Math.Min(x.Length, y.Length) * 4 < longest * 3)
        {
            return false;
        }

        var row = Enumerable.Range(0, y.Length + 1).ToArray();
        for (var i = 0; i < x.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i + 1;
            for (var j = 0; j < y.Length; j++)
            {
                var above = row[j + 1];
                row[j + 1] = Math.Min(Math.Min(above, row[j]) + 1, diagonal + (x[i] == y[j] ? 0 : 1));
                diagonal = above;
            }
        }

        return row[^1] * 5 <= longest;
    }

    /// <summary>
    /// The hits of several reads of one frame as one list, with a little room around each and the same height for lines of about
    /// the same size.
    /// </summary>
    public static List<Hit> Merged(IEnumerable<Hit> found)
    {
        var hits = new List<Hit>();
        foreach (var hit in found)
        {
            // Room beside the letters. Above and below there is none to spare: the next line starts there.
            if (hit.Box.Grown(0.003, 0.001) is not { } box)
            {
                continue;
            }

            var twin = hits.FindIndex(other => IsSameSpot(other.Box, box));
            if (twin >= 0)
            {
                hits[twin] = new Hit(hit.Text.Length > hits[twin].Text.Length ? hit.Text : hits[twin].Text, hits[twin].Box.Union(box));
            }
            else
            {
                hits.Add(hit with { Box = box });
            }
        }

        // A word's box is as tall as its letters: without a letter that reaches down it is lower.
        if (hits.Count > 0)
        {
            var usual = hits.Select(hit => hit.Box.Height).Order().ElementAt(hits.Count / 2);
            for (var index = 0; index < hits.Count; index++)
            {
                var height = hits[index].Box.Height;
                if (height < usual && height > usual * 0.6 && hits[index].Box.Grown(0, (usual - height) / 2) is { } grown)
                {
                    hits[index] = hits[index] with { Box = grown };
                }
            }
        }

        return hits;
    }

    // MARK: Following lines between two reads

    /// <summary>Follows one box from a read frame through the frames after (or before) it.</summary>
    private sealed class Follower
    {
        /// <summary>Same line, allowing for the blur of a fraction of a pixel in a smooth scroll.</summary>
        private const float Same = 0.22f;

        /// <summary>So close that no other place can be meant.</summary>
        private const float Certain = 0.1f;

        private readonly Hit hit;
        private readonly FrameTrace origin;
        private readonly int top;
        private readonly int bottom;
        private readonly int above;
        private readonly int below;
        private readonly int firstBand;
        private readonly int lastBand;
        private int lastSeenShift;

        private Follower(Hit hit, FrameTrace origin, int top, int bottom)
        {
            this.hit = hit;
            this.origin = origin;
            this.top = top;
            this.bottom = bottom;
            var reach = (bottom - top) * 3;
            above = Math.Max(0, top - reach);
            below = Math.Min(origin.Rows, bottom + reach);
            // The start of the line helps to tell neighbors apart.
            firstBand = Math.Clamp((int)((hit.Box.X - 0.04) * FrameTrace.Bands), 0, FrameTrace.Bands - 1);
            lastBand = Math.Clamp((int)(hit.Box.MaxX * FrameTrace.Bands), firstBand, FrameTrace.Bands - 1);
        }

        public int Shift { get; private set; }

        public static Follower? Create(Hit hit, FrameTrace trace)
        {
            var top = Math.Max(0, (int)(hit.Box.Y * trace.Rows));
            var bottom = Math.Min(trace.Rows, (int)(hit.Box.MaxY * trace.Rows));
            return bottom - top >= 4 ? new Follower(hit, trace, top, bottom) : null;
        }

        /// <summary>The box in `trace`, the next frame. Null when the line is not there. `guess` is how far another line moved.</summary>
        public PrivateBox? Move(FrameTrace trace, int? guess)
        {
            if ((guess is { } other ? Best(trace, other, 3) : null) is { } same && (!same.SawLine || same.Score < Certain))
            {
                return Settle(same);
            }

            // Up to a third of the picture in one frame: a fast wheel or a trackpad flick.
            var near = Best(trace, Shift, 3) ?? Best(trace, 0, 3);
            if (near is { SawLine: false } or { Score: < Certain })
            {
                return Settle(near.Value);
            }

            var far = Best(trace, Shift, trace.Rows / 3);
            var place = near is { } a && !(far?.Score < a.Score) ? near : far;
            return place is { } found ? Settle(found) : null;
        }

        /// <summary>The line itself is there, not only its neighbors.</summary>
        public bool IsVisible(FrameTrace trace) => trace.DifferenceFrom(origin, top, bottom, firstBand, lastBand, Shift) < Same * 1.5f;

        private PrivateBox? Settle((float Score, int Shift, bool SawLine) found)
        {
            Shift = found.Shift;
            if (found.SawLine)
            {
                lastSeenShift = Shift;
            }
            else if (Math.Abs(Shift - lastSeenShift) > bottom - top)
            {
                // Only the lines next to it have been seen for more than its own height: it is behind an edge by now.
                return null;
            }

            return (hit.Box with { Y = hit.Box.Y + (double)Shift / origin.Rows }).Grown(0, 0);
        }

        private (float Score, int Shift, bool SawLine)? Best(FrameTrace trace, int start, int reach)
        {
            (float Score, int Shift, bool SawLine)? best = null;
            void Try(int shift)
            {
                // On its way out of the picture, what is left of the line.
                var (first, last) = reach > 3 ? (top, bottom) : (Math.Max(top, -shift), Math.Min(bottom, trace.Rows - shift));
                var own = (last - first) * 3 >= bottom - top ? trace.DifferenceFrom(origin, first, last, firstBand, lastBand, shift) : 1;
                var sawLine = own < Same;
                // Half of a line can already be behind an edge, so then a side has to match closely.
                if (!sawLine && reach > 3)
                {
                    return;
                }

                var side = Math.Min(
                    trace.DifferenceFrom(origin, above, top, firstBand, lastBand, shift),
                    trace.DifferenceFrom(origin, bottom, below, firstBand, lastBand, shift));
                if (sawLine ? side >= 0.45f && own >= Same * 0.4f : side >= Same * 0.7f)
                {
                    return;
                }

                var score = sawLine ? own : 1 + side;
                if (best is null || score < best.Value.Score)
                {
                    best = (score, shift, sawLine);
                }
            }

            for (var offset = 0; offset <= reach && !(best?.Score < 0.02f); offset++)
            {
                Try(start + offset);
                if (offset > 0)
                {
                    Try(start - offset);
                }
            }

            return best;
        }
    }

    // MARK: Reading the video

    private sealed class Seen(double ms, FrameTrace trace, VideoFrame? frame)
    {
        public double Ms { get; } = ms;
        public FrameTrace Trace { get; } = trace;

        /// <summary>Kept for the frames that may be read.</summary>
        public VideoFrame? Frame { get; set; } = frame;

        /// <summary>The last moment the picture still looked like this frame.</summary>
        public double UntilMs { get; set; } = ms;
        public bool IsReadTwice { get; set; }
        public List<Hit> Hits { get; set; } = [];
    }

    private sealed class FollowedPath(Hit hit)
    {
        public Hit Hit { get; } = hit;
        public Dictionary<int, PrivateBox> Boxes { get; } = [];

        /// <summary>How far it went, in shares of the height.</summary>
        public double Shift { get; set; }
        public bool IsVisibleAtEnd { get; set; }
    }

    /// <summary>
    /// `find` reads one frame. It is also given the distinctive texts found so far, to recognize them where the text around them
    /// was misread. `release` gets every frame that is not needed any more. `progress` gets the share done and what was found up
    /// to there, every second or two, and returns whether to go on. Null when stopped.
    /// </summary>
    public static List<PrivateRegion>? Scan(
        IEnumerable<VideoFrame> frames,
        double durationMs,
        Func<VideoFrame, IReadOnlyCollection<string>, List<Hit>> find,
        Action<VideoFrame> release,
        Func<double, List<PrivateRegion>, bool> progress,
        CancellationToken cancel)
    {
        var scan = new Run(find, release, cancel);
        var reported = Environment.TickCount64;
        foreach (var frame in frames)
        {
            cancel.ThrowIfCancellationRequested();
            if (scan.Add(frame) && Environment.TickCount64 - reported > 1500)
            {
                reported = Environment.TickCount64;
                if (!progress(Math.Min(1, frame.PresentationMs / Math.Max(1, durationMs)), Regions(scan.Samples, frame.PresentationMs)))
                {
                    return null;
                }
            }
        }

        cancel.ThrowIfCancellationRequested();
        scan.Finish();
        return Regions(scan.Samples, Math.Max(durationMs, scan.Samples.Count > 0 ? scan.Samples[^1].Ms : 0));
    }

    private sealed class Run(Func<VideoFrame, IReadOnlyCollection<string>, List<Hit>> find, Action<VideoFrame> release, CancellationToken cancel)
    {
        // `window[0]` is the last frame of the window before, already read.
        private readonly List<Seen> window = [];
        private readonly HashSet<string> known = [];
        private readonly Stack<FrameTrace> spareTraces = [];

        public List<Sample> Samples { get; } = [];

        /// <summary>True when a window was finished.</summary>
        public bool Add(VideoFrame frame)
        {
            var ms = frame.PresentationMs;
            var trace = spareTraces.TryPop(out var spare) ? spare : new FrameTrace();
            trace.ReadGrid(frame);
            if (window.Count > 0 && window[^1] is var last && !trace.IsChangedFrom(last.Trace))
            {
                spareTraces.Push(trace);
                last.UntilMs = ms;
                if (window.Count == 1 && !last.IsReadTwice && Samples.Count > 0 && ms - last.Ms >= SecondLookMs)
                {
                    last.IsReadTwice = true;
                    last.Frame = frame;
                    var first = last.Hits;
                    Look(0);
                    last.Frame = null;
                    release(frame);
                    var second = last.Hits;
                    last.Hits = first;
                    foreach (var hit in second)
                    {
                        AddHit(hit.Text, hit.Box, 0);
                    }

                    AddToHeldSamples();
                }
                else if (last.Frame is null && window.Count > 1)
                {
                    // It may have been too close to the one before to be kept, and is what the picture settled on.
                    last.Frame = frame;
                }
                else
                {
                    release(frame);
                }
            }
            else
            {
                trace.ReadDetail(frame);
                var keep = ms - (window.FindLast(seen => seen.Frame is not null)?.Ms ?? double.NegativeInfinity) >= MinReadGapMs;
                window.Add(new Seen(ms, trace, keep ? frame : null));
                if (!keep)
                {
                    release(frame);
                }
            }

            if (window.Count == 1 || ms - window[1].Ms >= MaxWindowMs && window[^1].Frame is not null)
            {
                FinishWindow();
                return true;
            }

            return false;
        }

        public void Finish()
        {
            if (window.Count > 1 && window[^1].Frame is null && window.FindLastIndex(seen => seen.Frame is not null) is > 0 and var index)
            {
                // The video ended on a frame that was not kept. The last kept one stands for it.
                (window[^1].Frame, window[index].Frame) = (window[index].Frame, null);
            }

            FinishWindow();
        }

        private void FinishWindow()
        {
            if (window.Count == 0)
            {
                return;
            }

            var last = window.Count - 1;
            if (Samples.Count == 0)
            {
                Look(0);
                Record(window[0]);
            }

            if (last > 0)
            {
                Look(last);
                Connect(0, last);
                AddToHeldSamples();
                foreach (var seen in window.Skip(1))
                {
                    Record(seen);
                }
            }
            else
            {
                Hold(window[0]);
            }

            foreach (var seen in window)
            {
                if (seen.Frame is { } frame)
                {
                    release(frame);
                    seen.Frame = null;
                }
            }

            foreach (var seen in window.Take(last))
            {
                spareTraces.Push(seen.Trace);
            }

            window.RemoveRange(0, last);
        }

        // What the first read of a line missed was there all the time the picture before stood still.
        private void AddToHeldSamples()
        {
            var held = Samples.FindLastIndex(sample => sample.Ms <= window[0].Ms);
            if (held >= 0 && window[0].Hits.Count > Samples[held].Hits.Count)
            {
                var before = Samples[held].Hits;
                for (var index = held; index < Samples.Count; index++)
                {
                    if (Samples[index].Hits.SequenceEqual(before))
                    {
                        Samples[index].Hits = [.. window[0].Hits];
                    }
                }
            }
        }

        private void Record(Seen seen)
        {
            Samples.Add(new Sample(seen.Ms, [.. seen.Hits]));
            Hold(seen);
        }

        private void Hold(Seen seen)
        {
            if (Samples.Count > 0 && seen.UntilMs > Samples[^1].Ms)
            {
                Samples.Add(new Sample(seen.UntilMs, [.. seen.Hits]));
            }
        }

        private void Look(int index)
        {
            if (window[index].Frame is not { } frame)
            {
                return;
            }

            cancel.ThrowIfCancellationRequested();
            window[index].Hits = find(frame, known);
            known.UnionWith(window[index].Hits.Select(hit => hit.Text).Where(PrivateText.IsDistinctive));
        }

        /// <summary>Fills in the frames between two that were read.</summary>
        private void Connect(int low, int high)
        {
            var ahead = Follow(low, high);
            var back = Follow(high, low);

            // Frames about which neither end says anything, and that look like neither.
            bool IsKnown(int index) =>
                ahead.Exists(path => path.Boxes.ContainsKey(index)) || back.Exists(path => path.Boxes.ContainsKey(index))
                || window[index].Trace.ChangeFrom(window[low].Trace) < 0.01 || window[index].Trace.ChangeFrom(window[high].Trace) < 0.01;

            // Something can come in and leave again between the two when the page moved a long way.
            var moved = ahead.Concat(back).Select(path => Math.Abs(path.Shift)).DefaultIfEmpty(0).Max() > 0.3;
            var isBlind = ahead.Count == 0 && back.Count == 0;
            var unknown = Enumerable.Range(low + 1, Math.Max(0, high - low - 1)).Where(index => !IsKnown(index)).ToList();
            if ((moved || unknown.Count > 0) && (!isBlind || window[high].Ms - window[low].Ms > 250))
            {
                var target = moved || unknown.Count == 0 ? (low + high) / 2 : unknown[unknown.Count / 2];
                var middle = -1;
                for (var index = low + 1; index < high; index++)
                {
                    if (window[index].Frame is not null && (middle < 0 || Math.Abs(index - target) < Math.Abs(middle - target)))
                    {
                        middle = index;
                    }
                }

                if (middle >= 0)
                {
                    Look(middle);
                    Connect(low, middle);
                    Connect(middle, high);
                    return;
                }
            }

            // A line one of the two reads missed, though it can be seen there.
            foreach (var path in ahead.Where(path => path.IsVisibleAtEnd))
            {
                AddHit(path.Hit.Text, path.Boxes[high], high);
            }

            foreach (var path in back.Where(path => path.IsVisibleAtEnd))
            {
                AddHit(path.Hit.Text, path.Boxes[low], low);
            }

            for (var index = low + 1; index < high; index++)
            {
                foreach (var path in ahead.Concat(back))
                {
                    if (path.Boxes.TryGetValue(index, out var box))
                    {
                        AddHit(path.Hit.Text, box, index);
                    }
                }

                // Lost on the way but there at both ends (moved sideways, say): somewhere between the two places.
                foreach (var path in ahead.Where(path => !path.Boxes.ContainsKey(high) && !path.Boxes.ContainsKey(index)))
                {
                    var twin = back.Find(other => !other.Boxes.ContainsKey(low) && IsSameText(other.Hit.Text, path.Hit.Text));
                    if (twin is not null && !twin.Boxes.ContainsKey(index))
                    {
                        AddHit(path.Hit.Text, path.Hit.Box.Union(twin.Hit.Box), index);
                    }
                }
            }
        }

        private void AddHit(string text, PrivateBox box, int index)
        {
            var hits = window[index].Hits;
            var twin = hits.FindIndex(hit => IsSameSpot(hit.Box, box));
            if (twin < 0)
            {
                hits.Add(new Hit(text, box));
            }
            else if (window[index].Frame is null)
            {
                hits[twin] = hits[twin] with { Box = hits[twin].Box.Union(box) };
            }
        }

        private List<FollowedPath> Follow(int start, int end)
        {
            var paths = window[start].Hits.ConvertAll(hit => new FollowedPath(hit));
            var followers = window[start].Hits.ConvertAll(hit => Follower.Create(hit, window[start].Trace));
            var step = Math.Sign(end - start);
            for (var at = start + step; at != end + step; at += step)
            {
                cancel.ThrowIfCancellationRequested();
                int? guess = null;
                for (var index = 0; index < paths.Count; index++)
                {
                    if (followers[index] is not { } follower)
                    {
                        continue;
                    }

                    if (follower.Move(window[at].Trace, guess) is { } box)
                    {
                        paths[index].Boxes[at] = box;
                        paths[index].Shift = (double)follower.Shift / Math.Max(1, window[at].Trace.Rows);
                        paths[index].IsVisibleAtEnd = at == end && follower.IsVisible(window[at].Trace);
                        guess = follower.Shift;
                    }
                    else
                    {
                        followers[index] = null;
                    }
                }
            }

            return paths;
        }
    }
}
