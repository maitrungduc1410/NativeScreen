using System.Collections.Concurrent;

namespace NativeScreen.Media;

/// <summary>
/// Whether this PC can make an HEVC file of a size. A listed encoder is no proof and the largest size differs, so a few
/// frames are encoded once per size and run of the app (spec/06 ADR-129).
/// </summary>
public static class HevcEncoder
{
    private const int TestFrames = 3;
    private static readonly ConcurrentDictionary<(int Width, int Height, int Fps), Lazy<Task<bool>>> Answers = [];

    public static Task<bool> IsAvailableAsync(int width, int height, int fps) =>
        Answers.GetOrAdd((width, height, fps), size => new Lazy<Task<bool>>(() => Task.Run(() => Encode(size.Width, size.Height, size.Fps)))).Value;

    /// <summary>The answer if it is known already, for a view that is being built.</summary>
    public static bool? Known(int width, int height, int fps) =>
        Answers.TryGetValue((width, height, fps), out var answer) && answer.Value is { IsCompletedSuccessfully: true, Result: var available } ? available : null;

    private static bool Encode(int width, int height, int fps)
    {
        var file = Path.Combine(Path.GetTempPath(), $"ns-hevc-{Guid.NewGuid():N}.mp4");
        try
        {
            using (var writer = new VideoFileWriter(file, width, height, fps, 4_000_000, hevc: true, fragmented: false, null, new VideoEncoderTuning()))
            {
                var frame = new byte[width * height * 3 / 2];
                for (var index = 0; index < TestFrames; index++)
                {
                    writer.WriteFrame(frame, index * 1000.0 / fps, 1000.0 / fps);
                }

                writer.Finish();
            }

            return new FileInfo(file).Length > 0;
        }
        catch (Exception exception) when (exception is SharpGen.Runtime.SharpGenException or IOException or UnauthorizedAccessException)
        {
            // A full disk is not an answer about the encoder: the export itself reports that.
            return exception is not SharpGen.Runtime.SharpGenException;
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
