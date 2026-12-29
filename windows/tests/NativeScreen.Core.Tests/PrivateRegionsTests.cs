using NativeScreen.Core;
using Hit = NativeScreen.Core.PrivateTextScanner.Hit;
using Sample = NativeScreen.Core.PrivateTextScanner.Sample;

namespace NativeScreen.Core.Tests;

/// <summary>Hide sensitive data and Hide faces (spec/06 ADR-127). The first half is the same as MotionRegressionChecks on macOS.</summary>
public class PrivateRegionsTests
{
    private static Hit Line(string text, double y) => new(text, new PrivateBox(0.18, y, 0.1, 0.025));

    private static readonly List<Hit> Rows = [Line("+1 415-555-0132", 0.118), Line("+1 212-555-0187", 0.142), Line("sk-test-2345-6789", 0.166)];

    private static List<PrivateBox> Boxes(IReadOnlyList<PrivateRegion> regions, double ms) => new PrivateCover(regions, null).TextAt(ms);

    [Fact]
    public void LinesOfACodeEditorGetARegionEach()
    {
        var still = PrivateTextScanner.Regions(Enumerable.Range(0, 9).Select(index => new Sample(index * 1000, [.. Rows])).ToList(), 8000);
        Assert.Equal(3, still.Count);
        Assert.All(still, region =>
        {
            Assert.Equal((0, 8000), (region.StartMs, region.EndMs));
            Assert.True(Assert.Single(region.Points)[4] < 0.03);
        });
    }

    [Fact]
    public void ALineSkippedOnceStaysCovered()
    {
        var skipped = PrivateTextScanner.Regions(new[] { 0.0, 200, 400, 1000 }.Select(ms => new Sample(ms, ms == 200 ? [Rows[0]] : [.. Rows])).ToList(), 1000);
        Assert.Equal(3, skipped.Count);
        Assert.All(skipped, region => Assert.Equal((0, 1000), (region.StartMs, region.EndMs)));
    }

    /// <summary>A scroll by exactly one line puts every line where another one was.</summary>
    [Fact]
    public void ARegionFollowsItsLine()
    {
        var below = Rows.ConvertAll(row => Line(row.Text, row.Box.Y + 0.024));
        var scrolled = PrivateTextScanner.Regions([new Sample(0, [.. Rows]), new Sample(1000, [.. Rows]), new Sample(1017, [.. below]), new Sample(3000, [.. below])], 3000);
        Assert.Equal(3, scrolled.Count);
        Assert.All(scrolled, region =>
        {
            Assert.Equal(2, region.Points.Count);
            Assert.Equal(1017, region.Points[1][0]);
            Assert.Equal(0.024, region.Points[1][2] - region.Points[0][2], 5);
        });
        Assert.All(Boxes(scrolled, 500), box => Assert.True(box.Height < 0.03));
        Assert.Contains(Boxes([scrolled[0]], 1010), box => box.Y < 0.12 && box.MaxY > 0.16);
        Assert.All(Boxes([scrolled[0]], 2000), box => Assert.True(box.Y > 0.14));
    }

    [Fact]
    public void RegionsEndWhenTheTextIsGone()
    {
        var gone = PrivateTextScanner.Regions([new Sample(0, [.. Rows]), new Sample(1000, [.. Rows]), new Sample(1016, []), new Sample(4000, [])], 4000);
        Assert.Equal(3, gone.Count);
        Assert.All(gone, region => Assert.Equal(1016, region.EndMs));
        Assert.Empty(Boxes(gone, 1050));
    }

    // MARK: Faces

    private static PrivateBox Face(double x, double y, double size = 0.1) => new(x - size / 3.2, y - size / 2, size / 1.6, size);

    private static double Shake(int index) => new[] { 0.003, -0.002, 0.001, -0.003, 0.002 }[index % 5];

    private static List<PrivateRegion> Faces(int last, Func<int, PrivateBox?> face, double durationMs, params FaceCovers.Cut[] cuts) =>
        FaceCovers.Regions(Enumerable.Range(0, last + 1).Select(index => new FaceCovers.Sample(index * 80, face(index) is { } box ? [box] : [])).ToList(), cuts, 1.6, durationMs);

    /// <summary>A measured face shakes by a few pixels, its cover must not.</summary>
    [Fact]
    public void ACoverGlidesAndDoesNotLagBehind()
    {
        var walk = Assert.Single(Faces(50, index => Face(0.2 + index * 0.008 + Shake(index), 0.4, 0.1 + Shake(index + 2)), 4000));
        Assert.Equal((0, 4000), (walk.StartMs, walk.EndMs));
        double? before = null;
        for (var ms = 200.0; ms <= 3800; ms += 1000.0 / 60)
        {
            var x = walk.CircleAt(ms)!.Value.MidX;
            Assert.InRange(x, 0.2 + ms / 80 * 0.008 - 0.0025, 0.2 + ms / 80 * 0.008 + 0.0025);
            if (before is { } last)
            {
                Assert.InRange(x - last - 0.008 / 80 * 1000 / 60, -0.0007, 0.0007);
            }

            before = x;
        }

        var circle = walk.CircleAt(2000)!.Value;
        Assert.Equal(circle.Height, circle.Width * 1.6, 4);
        Assert.True(circle.Height > 0.14);
    }

    [Fact]
    public void APhotoGetsAStillCover()
    {
        var photo = Assert.Single(Faces(20, index => Face(0.5 + Shake(index) / 3, 0.5), 5000));
        Assert.Single(photo.Points);
        Assert.Equal(5000, photo.EndMs);
    }

    /// <summary>The film cuts at 850 ms: another face, near the first one.</summary>
    [Fact]
    public void ACutEndsACover()
    {
        var everywhere = Enumerable.Repeat(true, FrameTrace.CutColumns * FrameTrace.CutRows).ToArray();
        var film = Faces(20, index => index <= 10 ? Face(0.4, 0.4) : Face(0.44, 0.42), 1600, new FaceCovers.Cut(850, everywhere));
        Assert.Equal(2, film.Count);
        Assert.Equal((850, 850), (film[0].EndMs, film[1].StartMs));
        Assert.Equal(0.4, film[0].CircleAt(840)!.Value.MidX, 0.001);
        Assert.Equal(0.44, film[1].CircleAt(860)!.Value.MidX, 0.001);
    }

    /// <summary>
    /// A small camera picture dragged over the screen replaces its parts in every frame, and only every third is read. There is no
    /// moment without a cover between the reads.
    /// </summary>
    [Fact]
    public void SmallCutsBetweenTheReadsLeaveNoGap()
    {
        var some = new bool[FrameTrace.CutColumns * FrameTrace.CutRows];
        for (var row = 4; row < 9; row++)
        {
            Array.Fill(some, true, row * FrameTrace.CutColumns + 3, 6);
        }

        Assert.False(FrameTrace.IsLargeCut(some));
        Assert.True(FrameTrace.IsLargeCut(Enumerable.Repeat(true, some.Length).ToArray()));
        Assert.False(FrameTrace.IsLargeCut(null));
        var cuts = Enumerable.Range(1, 38).Select(index => new FaceCovers.Cut(index * 27, some)).ToArray();
        var regions = Faces(12, index => index is >= 1 and <= 11 ? Face(0.35 + index * 0.005, 0.5) : null, 960, cuts);
        var cover = new PrivateCover(null, regions);
        for (var ms = 80; ms <= 880; ms += 10)
        {
            Assert.NotEmpty(cover.FacesAt(ms));
        }
    }

    [Fact]
    public void AFaceThatTurnsAwayStaysCoveredAndABlinkIsNot()
    {
        var away = Assert.Single(Faces(20, index => index is >= 6 and <= 12 ? null : Face(0.4, 0.4), 1600));
        Assert.Equal((0, 1600), (away.StartMs, away.EndMs));
        Assert.Empty(Faces(20, index => index == 5 ? Face(0.4, 0.4) : null, 1600));
    }

    // MARK: What is private

    [Theory]
    [InlineData("DB_PASSWORD=rootpass", "rootpass")]
    [InlineData("CLIENT SECRET=someotherthing", "someotherthing")]
    [InlineData("SUPERUSER_PASS-9540H0XmogEf", "9540H0XmogEf")]
    [InlineData("\"apiKey\": \"a1b2c3d4\",", "a1b2c3d4")]
    [InlineData("password: hunter22", "hunter22")]
    [InlineData("Authorization: Bearer abcdef123456.xyz", "abcdef123456.xyz")]
    [InlineData("postgres://admin:s3cret@localhost/app", "s3cret")]
    [InlineData("sk_live_abcdefgh12345678", "sk_live_abcdefgh12345678")]
    [InlineData("TEST_CARD= 4242 •4242 •4242 4242", "4242 •4242 •4242 4242")]
    [InlineData("SALES_PHONE=+1 •212-555-0187", "+1 •212-555-0187")]
    [InlineData("SALES_PHONE=+1 212-555-e187", "+1 212-555-e187")]
    [InlineData("mail john.doe@example.com now", "john.doe@example.com")]
    [InlineData("mail annaøe@example.com now", "annaøe@example.com")]
    [InlineData("SUPPORT_\uFFFD\uFFFD\uFFFD\uFFFD\uFFFD", "\uFFFD\uFFFD\uFFFD\uFFFD\uFFFD")]
    [InlineData("EMAIL=anna\uFFFD\uFFFD\uFFFD\uFFFD", "anna\uFFFD\uFFFD\uFFFD\uFFFD")]
    [InlineData("File \uFFFD\uFFFD\uFFFD\uFFFD", null)]
    [InlineData("STRIPE SECRET=sk live -abcdefgh12345678", "sk live -abcdefgh12345678")]
    [InlineData("TOKEN-=ghp abcdefgh12345678", "ghp abcdefgh12345678")]
    [InlineData("STRIPE SECRET=xxx live -ixTFTSS # test", "xxx live -ixTFTSS")]
    [InlineData("password=abc then more", "abc")]
    [InlineData("REDIS_PASSWORD=null", null)]
    [InlineData("REDIS_PASSWORD=nu11", null)]
    [InlineData("YOUTUBE_API_KEY=", null)]
    [InlineData("TOKEN_REFRESH_INTERVAL=60000", null)]
    [InlineData("max_tokens=4096", null)]
    [InlineData("let token = readToken()", null)]
    [InlineData("secret: process.env.SECRET", null)]
    [InlineData("password: string", null)]
    [InlineData("compass: north-east", null)]
    [InlineData("if token == expected", null)]
    [InlineData("PORT=8088", null)]
    public void PrivatePartsOfALine(string line, string? expected) =>
        Assert.Equal(expected is null ? [] : [expected], PrivateText.Ranges(line, []).Select(range => line[range.Start..range.End]));

    [Fact]
    public void CustomPhrasesIgnoreCaseAndAccents()
    {
        const string line = "Gửi cho JOSÉ Pérez";
        var range = Assert.Single(PrivateText.Ranges(line, ["josé perez"]));
        Assert.Equal("JOSÉ Pérez", line[range.Start..range.End]);
    }

    // MARK: From words to boxes

    private static PrivateText.Word Word(string text, double left, double right) => new(text, PrivateBox.Between(left, 0.2, right, 0.22));

    [Fact]
    public void WordsAreJoinedTheWayTheyAreSpaced()
    {
        // An address split at its dots, and an underscore that was taken out of the picture.
        var mail = PrivateText.Hits([[Word("john", 0.1, 0.14), Word(".doe@example.com", 0.143, 0.3), Word("today", 0.32, 0.37)]], [], 1.6, []);
        Assert.Equal("john.doe@example.com", Assert.Single(mail).Text);
        Assert.InRange(mail[0].Box.MaxX, 0.299, 0.301);

        PrivateText.Word[] stripe = [Word("STRIPE", 0.1, 0.16), Word("SECRET=sk", 0.17, 0.26), Word("live", 0.27, 0.31), Word("abcdefgh12345678", 0.32, 0.48)];
        PrivateText.Word Bar(double x) => new("_", new PrivateBox(x, 0.219, 0.008, 0.002));
        var key = Assert.Single(PrivateText.Hits([stripe], [Bar(0.161), Bar(0.261), Bar(0.311)], 1.6, []));
        Assert.Equal("sk_live_abcdefgh12345678", key.Text);
        Assert.InRange(key.Box.X, 0.2, 0.245);
        Assert.Equal(0.48, key.Box.MaxX, 3);

        // An equals sign between two words, and one in the middle of what was read as one word.
        PrivateText.Word Equal(double x) => new("=", new PrivateBox(x, 0.207, 0.008, 0.006));
        Assert.Equal("anna@example.com", Assert.Single(PrivateText.Hits([[Word("EMAIL", 0.1, 0.15), Word("anna@example.com", 0.16, 0.32)]], [Equal(0.151)], 1.6, [])).Text);
        var pass = Assert.Single(PrivateText.Hits([[Word("PASSrootpass", 0.1, 0.23)]], [Equal(0.141)], 1.6, []));
        Assert.Equal("rootpass", pass.Text);
        Assert.InRange(pass.Box.X, 0.14, 0.15);
    }

    [Fact]
    public void ALineReadInTwoPiecesIsReadAsOne()
    {
        var hit = Assert.Single(PrivateText.Hits([[Word("DB_PASSWORD=", 0.1, 0.2)], [Word("rootpass", 0.205, 0.27)]], [], 1.6, []));
        Assert.Equal("rootpass", hit.Text);
        Assert.InRange(hit.Box.X, 0.2, 0.21);
    }

    // MARK: Scanning

    private const int Width = 864;
    private const int Height = 540;
    private const int RowHeight = 12;

    /// <summary>A page of lines, each with its own strokes, scrolled down by `offset` pixels.</summary>
    private static VideoFrame Page(double ms, int page, int offset)
    {
        var luma = new byte[Width * Height * 3 / 2];
        Array.Fill(luma, (byte)40, 0, Width * Height);
        for (var y = 0; y < Height; y++)
        {
            var line = (y + offset) / 24;
            var inside = (y + offset) % 24;
            if (inside >= RowHeight)
            {
                continue;
            }

            var random = new Random(page * 1000 + line);
            // Words of strokes, with gaps between them.
            for (var x = 60; x < 540; x += 14)
            {
                for (var end = x + random.Next(18, 110); x < end; x += random.Next(5, 9))
                {
                    var (top, bottom) = (random.Next(6), random.Next(7, RowHeight + 1));
                    if (inside >= top && inside < bottom)
                    {
                        luma.AsSpan(y * Width + x, 3).Fill(200);
                    }
                }
            }
        }

        return new VideoFrame(luma, Width, Height, ms);
    }

    // Lines 5, 17 and 41 are secret on page 1, line 9 on page 2.
    private static List<Hit> Secrets(int page, int offset) =>
        (page == 1 ? new[] { 5, 17, 41 } : [9])
            .Where(line => line * 24 - offset > -RowHeight / 2 && line * 24 - offset + RowHeight <= Height)
            .Select(line => new Hit($"secret{page}line{line}", PrivateBox.Between(60.0 / Width, (double)Math.Max(0, line * 24 - offset) / Height, 240.0 / Width, (double)(line * 24 - offset + RowHeight) / Height)))
            .ToList();

    /// <summary>Still, a slow scroll, still, a fast scroll, then another page. No frame may show an uncovered secret.</summary>
    [Fact]
    public void AScanCoversEverySecretInEveryFrame()
    {
        var plan = new List<(double Ms, int Page, int Offset)>();
        var offset = 0;
        for (var index = 0; index < 360; index++)
        {
            offset += index switch { >= 60 and < 160 => 2, >= 200 and < 215 => 37, _ => 0 };
            plan.Add((index * 1000.0 / 60, index < 300 ? 1 : 2, index < 300 ? offset : 0));
        }

        var frames = plan.ToDictionary(item => item.Ms);
        var reads = 0;
        var released = 0;
        var held = 0;
        var most = 0;
        IEnumerable<VideoFrame> Decode()
        {
            foreach (var (ms, page, at) in plan)
            {
                most = Math.Max(most, ++held);
                yield return Page(ms, page, at);
            }
        }

        var regions = PrivateTextScanner.Scan(
            Decode(),
            6000,
            (frame, _) =>
            {
                reads++;
                return Secrets(frames[frame.PresentationMs].Page, frames[frame.PresentationMs].Offset);
            },
            _ =>
            {
                released++;
                held--;
            },
            (_, _) => true,
            CancellationToken.None);

        Assert.NotNull(regions);
        foreach (var (ms, page, at) in plan)
        {
            var boxes = Boxes(regions, ms);
            foreach (var secret in Secrets(page, at))
            {
                Assert.True(boxes.Any(box => box.Y <= secret.Box.Y + 0.002 && box.MaxY >= secret.Box.MaxY - 0.002 && box.X <= secret.Box.X + 0.001 && box.MaxX >= secret.Box.MaxX - 0.001),
                    $"{secret.Text} at {ms:0} ms, offset {at}: {secret.Box}, covered {string.Join(" ", boxes)}");
            }
        }

        Assert.DoesNotContain(Boxes(regions, 5900), box => box.Y > 0.5);
        Assert.Equal(plan.Count, released);
        Assert.InRange(reads, 4, 40);
        Assert.InRange(most, 1, 20);
    }

    [Fact]
    public void ACutIsSeenOnlyWhereThePictureWasReplaced()
    {
        static FrameTrace Trace(byte left, byte right)
        {
            var luma = new byte[Width * Height * 3 / 2];
            for (var y = 0; y < Height; y++)
            {
                luma.AsSpan(y * Width, Width / 2).Fill(left);
                luma.AsSpan(y * Width + Width / 2, Width / 2).Fill(right);
            }

            var trace = new FrameTrace();
            trace.ReadGrid(new VideoFrame(luma, Width, Height, 0));
            return trace;
        }

        Assert.False(Trace(60, 60).IsChangedFrom(Trace(60, 60)));
        Assert.Null(Trace(60, 60).CutsFrom(Trace(60, 66)));
        var cut = new FaceCovers.Cut(0, Trace(60, 160).CutsFrom(Trace(60, 60))!);
        Assert.True(cut.Hits(new PrivateBox(0.7, 0.4, 0.1, 0.2)));
        Assert.False(cut.Hits(new PrivateBox(0.2, 0.4, 0.1, 0.2)));
    }

    // MARK: The file

    [Fact]
    public void RegionsAreKeptForTheirVideoOnly()
    {
        var folder = Directory.CreateTempSubdirectory("ns-private-").FullName;
        try
        {
            var file = Path.Combine(folder, "assets", "private-regions.json");
            Assert.Null(PrivateRegions.Load(file, 10));
            new PrivateRegions { VideoBytes = 10, Phrases = ["falcon"], Text = [new PrivateRegion { StartMs = 0, EndMs = 100, Points = [[0, 0.1, 0.2, 0.3, 0.04]] }] }.Save(file);
            var json = File.ReadAllText(file);
            Assert.Contains("\"videoBytes\":10", json);
            Assert.Contains("\"points\":[[0,0.1,0.2,0.3,0.04]]", json);
            Assert.DoesNotContain("faces", json);

            var loaded = PrivateRegions.Load(file, 10)!;
            Assert.Equal(["falcon"], loaded.Phrases);
            Assert.Null(loaded.Faces);
            Assert.Equal(0.04, Assert.Single(loaded.Text!).Points[0][4]);
            Assert.Null(PrivateRegions.Load(file, 11));
            File.WriteAllText(file, json.Replace("\"version\":2", "\"version\":1"));
            Assert.Null(PrivateRegions.Load(file, 10));
            File.WriteAllText(file, json.Replace("[0,0.1,", "[0,"));
            Assert.Null(PrivateRegions.Load(file, 10));
            File.WriteAllText(file, "not json");
            Assert.Null(PrivateRegions.Load(file, 10));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // MARK: Signs

    [Fact]
    public void UnderscoresAndEqualsSignsAreTakenOut()
    {
        const int width = 200, height = 60;
        var luma = new byte[width * height];
        Array.Fill(luma, (byte)40);
        void Fill(int x, int y, int w, int h)
        {
            for (var row = y; row < y + h; row++)
            {
                luma.AsSpan(row * width + x, w).Fill(200);
            }
        }

        // Letters as stems on a baseline at 40, an underscore below it, a dash and an equals sign between others.
        foreach (var x in new[] { 10, 36, 62, 88 })
        {
            Fill(x, 26, 3, 14);
        }

        Fill(18, 41, 12, 2);
        Fill(43, 33, 12, 2);
        Fill(69, 30, 12, 2);
        Fill(69, 35, 12, 2);
        var before = (byte[])luma.Clone();
        Assert.Equal([new('=', 69, 30, 81, 37), new('_', 18, 41, 30, 43)], ReadingAids.TakeOut(luma, width, height));
        for (var y = 0; y < height; y++)
        {
            if (y is >= 30 and < 37)
            {
                before.AsSpan(y * width + 69, 12).Fill(40);
            }
            else if (y is 41 or 42)
            {
                before.AsSpan(y * width + 18, 12).Fill(40);
            }
        }

        Assert.Equal(before, luma);
    }
}
