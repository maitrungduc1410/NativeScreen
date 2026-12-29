using System.Collections.Concurrent;
using NativeScreen.Core;
using NativeScreen.Media;

namespace NativeScreen.Intelligence;

/// <summary>
/// Every frame of a video once, in order, for a scan. Decoding runs on its own thread a few frames ahead of the work on the
/// frames, so the two overlap. Frame times are counted from the first frame, like the telemetry.
/// </summary>
internal sealed class VideoPass : IDisposable
{
    /// <summary>Decoded frames waiting to be used: a 4K frame is 12 MB, so only a few.</summary>
    private const int QueuedFrames = 4;

    private readonly StagedVideoReader? staged;
    private readonly VideoFileReader? plain;
    private readonly CancellationToken cancel;
    private readonly CancellationTokenSource stop;
    private readonly BlockingCollection<VideoFrame> queue = new(QueuedFrames);
    private Task? producer;

    public VideoPass(string videoPath, CancellationToken cancel)
    {
        this.cancel = cancel;
        staged = StagedVideoReader.TryOpen(videoPath);
        plain = staged is null ? new VideoFileReader(videoPath) : null;
        stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
    }

    public double DurationMs => staged?.DurationMs ?? plain!.DurationMs;

    /// <summary>Where the buffers of used frames go back to.</summary>
    public VideoFramePool Pool { get; } = new();

    /// <summary>Call once. Frames `wanted` says no to are decoded but not copied, and come without pixels.</summary>
    public IEnumerable<VideoFrame> Read(Func<double, bool> wanted)
    {
        producer = Task.Run(() => Produce(staged is not null ? staged.Read(Pool, wanted) : ReadPlain(wanted)));
        return queue.GetConsumingEnumerable(cancel);
    }

    /// <summary>Call after the last frame. The frames also end when the video cannot be read any further, and that is no complete scan.</summary>
    public void ThrowIfFailed()
    {
        if (queue.IsAddingCompleted)
        {
            producer?.GetAwaiter().GetResult();
        }
    }

    public void Dispose()
    {
        // The user of the frames may stop early. The decoding thread stops with it, before the readers are disposed.
        stop.Cancel();
        try
        {
            producer?.Wait();
        }
        catch (AggregateException)
        {
            // Reported by ThrowIfFailed.
        }

        staged?.Dispose();
        plain?.Dispose();
        queue.Dispose();
        stop.Dispose();
    }

    // Stopping early is normal, so it is a flag checked here, not an exception thrown out of the task: a debugger stops on that
    // as if the app had crashed.
    private void Produce(IEnumerable<VideoFrame> frames)
    {
        try
        {
            foreach (var frame in frames)
            {
                while (!queue.TryAdd(frame, 50))
                {
                    if (stop.IsCancellationRequested)
                    {
                        return;
                    }
                }

                if (stop.IsCancellationRequested)
                {
                    return;
                }
            }
        }
        finally
        {
            queue.CompleteAdding();
        }
    }

    private IEnumerable<VideoFrame> ReadPlain(Func<double, bool> wanted)
    {
        while (plain!.ReadNext(Pool, wanted) is { } frame)
        {
            yield return frame;
        }
    }
}
