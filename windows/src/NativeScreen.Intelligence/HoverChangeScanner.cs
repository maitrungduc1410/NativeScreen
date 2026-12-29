using NativeScreen.Core;

namespace NativeScreen.Intelligence;

/// <summary>
/// Reads the screen video once for hover highlights (spec/06 ADR-108): one Media Foundation pass as NV12, frames handed to
/// <see cref="HoverChangeDetector"/>. Frame times are counted from the first frame, like the telemetry. Decoding runs on its
/// own thread a few frames ahead of the resampling and comparing, so the two overlap.
/// </summary>
public static class HoverChangeScanner
{
    /// <summary>Throws when cancelled or when the video cannot be read.</summary>
    public static HoverChangeDetector.Stored Scan(
        string videoPath,
        IReadOnlyList<CursorSampleEvent> cursor,
        IReadOnlyList<ClickEvent> clicks,
        MotionPointSize pointSize,
        IProgress<double>? progress,
        CancellationToken cancel)
    {
        using var video = new VideoPass(videoPath, cancel);
        var stored = HoverChangeDetector.Scan(
            wanted => video.Read(wanted).Select(frame => new HoverChangeDetector.Nv12Frame(frame.Nv12, frame.Width, frame.Height, frame.PresentationMs)),
            buffer =>
            {
                if (buffer.Length > 0)
                {
                    video.Pool.Return(buffer);
                }
            },
            video.DurationMs,
            cursor,
            clicks,
            pointSize,
            fraction =>
            {
                progress?.Report(fraction);
                return !cancel.IsCancellationRequested;
            });
        video.ThrowIfFailed();
        return stored ?? throw new OperationCanceledException(cancel);
    }
}
