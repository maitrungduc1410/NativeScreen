using NativeScreen.Core;
using NativeScreen.Export;
using NativeScreen.Media;

namespace NativeScreen.Rendering.Tests;

/// <summary>
/// An MP3 plays like the WAV it was made from (spec/06 ADR-128): no silent gap, no repeated part, the same place after a
/// seek. The fixtures are a 12 s pitch glide with a syllable-like envelope, so a shift of a few ms is measurable.
/// </summary>
public sealed class Mp3PlaybackTests
{
    private const int Rate = 48000;

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static double Original(double seconds) =>
        (0.35 + 0.3 * Math.Sin(2 * Math.PI * 3.1 * seconds))
        * (0.5 * Math.Sin(2 * Math.PI * (140 * seconds + 9 * seconds * seconds)) + 0.25 * Math.Sin(2 * Math.PI * (420 * seconds + 17 * seconds * seconds)));

    private static float[] Play(AudioMixer.AudioCursor cursor, double fromMs, double lengthMs)
    {
        var played = new float[(int)(lengthMs / 1000 * Rate)];
        for (var index = 0; index < played.Length; index++)
        {
            cursor.Sample(fromMs + index * 1000.0 / Rate, out played[index], out _);
        }

        return played;
    }

    /// <summary>How alike the played part and the original are when it plays late by a lag (1 is identical).</summary>
    private static double Likeness(ReadOnlySpan<float> played, double fromMs, double lagMs, int step = 1)
    {
        double cross = 0, own = 0, other = 0;
        for (var index = 0; index < played.Length; index += step)
        {
            var expected = Original((fromMs - lagMs) / 1000 + (double)index / Rate);
            cross += expected * played[index];
            own += expected * expected;
            other += played[index] * played[index];
        }

        return cross / Math.Sqrt(Math.Max(1e-12, own * other));
    }

    [Theory]
    [InlineData("voice-cbr.mp3")]
    [InlineData("voice-vbr.mp3")]
    [InlineData("voice-vbr-no-header.mp3")]
    public void AnMp3PlaysLikeItsOriginal(string name)
    {
        using var cursor = AudioMixer.AudioCursor.Open(Fixture(name))!;
        var whole = Play(cursor, 0, 11_500);
        Assert.InRange(cursor.Seeks, 0, 1);

        // The encoder's fixed delay, from a long part: the glide never repeats there, so only one lag fits.
        var delay = Enumerable.Range(0, 400).Select(index => index * 0.125).MaxBy(lag => Likeness(whole.AsSpan(Rate, Rate * 4), 1000, lag, step: 7));
        Assert.InRange(delay, 0, 49);

        // A hole, a repeat or a shift would spoil one of the parts at that delay.
        for (var fromMs = 200; fromMs < 11_000; fromMs += 100)
        {
            var likeness = Likeness(whole.AsSpan(fromMs * Rate / 1000, Rate / 10), fromMs, delay);
            Assert.True(likeness > 0.98, $"{fromMs} ms: likeness {likeness:F3}, delay {delay} ms");
        }

        foreach (var fromMs in new[] { 7000.0, 2500.02, 10_000 })
        {
            var likeness = Likeness(Play(cursor, fromMs, 100), fromMs, delay);
            Assert.True(likeness > 0.98, $"after a seek to {fromMs} ms: likeness {likeness:F3}, delay {delay} ms");
        }

        Assert.InRange(cursor.Seeks, 3, 4);
    }

    [Theory]
    [InlineData("voice-cbr.mp3")]
    [InlineData("voice-vbr-no-header.mp3")]
    public void AnMp3sLengthIsMeasuredNotGuessed(string name)
    {
        using var reader = new AudioFileReader(Fixture(name));
        Assert.InRange(reader.DurationMs, 12_000, 12_090);
    }

    [Fact]
    public void AClosedMp3IsNotKeptOpen()
    {
        var copy = Path.Combine(Path.GetTempPath(), $"ns-mp3-{Guid.NewGuid():N}.mp3");
        File.Copy(Fixture("voice-cbr.mp3"), copy);
        using (var first = new AudioFileReader(copy))
        using (var second = new AudioFileReader(copy))
        {
            Assert.Equal(first.ReadBlock()!.Value.Samples, second.ReadBlock()!.Value.Samples);
        }

        File.Delete(copy);
    }

    [Fact]
    public void ALeadingHoleInAnAacFileIsSilentWithoutSeekingAgain()
    {
        var file = Path.Combine(Path.GetTempPath(), $"ns-aac-{Guid.NewGuid():N}.mp4");
        try
        {
            using (var writer = new VideoFileWriter(file, 64, 64, 30, 200_000, hevc: false, fragmented: false, AudioMixer.OutputFormat))
            {
                var frame = new byte[64 * 64 * 3 / 2];
                for (var index = 0; index < 30; index++)
                {
                    writer.WriteFrame(frame, index * 1000.0 / 30, 1000.0 / 30);
                }

                writer.WriteAudio(new byte[Rate * 4], 0, 1000);
            }

            using var cursor = AudioMixer.AudioCursor.Open(file)!;
            Play(cursor, 0, 900);
            Assert.InRange(cursor.Seeks, 0, 1);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
