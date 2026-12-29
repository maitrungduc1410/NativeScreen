using Microsoft.Win32.SafeHandles;

namespace NativeScreen.Media;

/// <summary>
/// An MP3 as plain samples in a temporary file, decoded once from the start, as far as anyone has read. Media Foundation
/// leaves 12 ms holes in an MP3's time stamps and seeks by estimate (55 ms off in a variable bitrate file, seconds without
/// its header), so positions here are counted samples (spec/06 ADR-128). Preview and export share one copy.
/// </summary>
internal sealed class DecodedAudio
{
    // Unused copies kept, so that an edit, which opens the project's audio again, does not decode it again.
    private const int KeptUnused = 2;
    private static readonly List<DecodedAudio> Open = [];

    private readonly (string Path, long Length, DateTime Written) key;
    private readonly object decoding = new();
    private readonly SafeFileHandle file;
    private IMp3Blocks? source;
    private long decodedFrames;
    private int users;

    private DecodedAudio((string, long, DateTime) key, IMp3Blocks source)
    {
        this.key = key;
        this.source = source;
        SampleRate = source.SampleRate;
        Channels = source.Channels;
        var folder = Path.Combine(Path.GetTempPath(), "NativeScreen Scratch");
        Directory.CreateDirectory(folder);
        file = File.OpenHandle(Path.Combine(folder, $"audio-{Guid.NewGuid():N}.pcm"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
    }

    public int SampleRate { get; }

    public int Channels { get; }

    private int FrameBytes => Channels * 2;

    /// <summary>Pair with <see cref="Release"/>. <paramref name="open"/> runs only when no copy of this file exists.</summary>
    public static DecodedAudio Acquire(string path, Func<IMp3Blocks> open)
    {
        var info = new FileInfo(path);
        var key = (info.FullName, info.Length, info.LastWriteTimeUtc);
        lock (Open)
        {
            var found = Open.Find(item => item.key == key);
            if (found is null)
            {
                var source = open();
                try
                {
                    found = new DecodedAudio(key, source);
                }
                catch
                {
                    source.Dispose();
                    throw;
                }
            }
            else
            {
                Open.Remove(found);
            }

            // The most recently used last.
            Open.Add(found);
            found.users++;
            return found;
        }
    }

    public void Release()
    {
        lock (Open)
        {
            if (--users > 0)
            {
                return;
            }

            // Unfinished, it would keep the project's file open.
            if (source is not null)
            {
                Close();
                return;
            }

            var unused = Open.Where(item => item.users == 0).ToList();
            foreach (var old in unused.Take(unused.Count - KeptUnused))
            {
                old.Close();
            }
        }
    }

    /// <summary>Decodes the rest if needed.</summary>
    public long TotalFrames()
    {
        DecodeTo(long.MaxValue);
        return decodedFrames;
    }

    /// <summary>Interleaved samples from a frame on; fewer than asked, or none, at the end.</summary>
    public short[] Read(long frame, int frames)
    {
        DecodeTo(frame + frames);
        var count = (int)Math.Clamp(Volatile.Read(ref decodedFrames) - frame, 0, frames);
        var samples = new short[count * Channels];
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan());
        var offset = frame * FrameBytes;
        while (bytes.Length > 0)
        {
            var read = RandomAccess.Read(file, bytes, offset);
            if (read == 0)
            {
                throw new EndOfStreamException();
            }

            bytes = bytes[read..];
            offset += read;
        }

        return samples;
    }

    private void DecodeTo(long frame)
    {
        if (Volatile.Read(ref decodedFrames) >= frame)
        {
            return;
        }

        lock (decoding)
        {
            while (decodedFrames < frame && source is not null)
            {
                if (source.Next() is not { } block)
                {
                    source.Dispose();
                    source = null;
                    return;
                }

                RandomAccess.Write(file, System.Runtime.InteropServices.MemoryMarshal.AsBytes(block.AsSpan()), decodedFrames * FrameBytes);
                Volatile.Write(ref decodedFrames, decodedFrames + block.Length / Channels);
            }
        }
    }

    private void Close()
    {
        Open.Remove(this);
        source?.Dispose();
        source = null;
        file.Dispose();
    }
}

/// <summary>The decoder behind <see cref="DecodedAudio"/>: blocks of samples in order, then null.</summary>
internal interface IMp3Blocks : IDisposable
{
    int SampleRate { get; }

    int Channels { get; }

    short[]? Next();
}
