using System.Runtime.InteropServices;
using Vortice.WIC;

namespace NativeScreen.Media;

/// <summary>
/// Animated GIF written frame by frame, as the macOS exporter does (spec/06 ADR-68, ADR-120). WIC only reduces the colors
/// and compresses each picture; this class writes the file itself, so every frame carries its delay and only the part
/// that changed is stored. A frame identical to the last one just extends its delay.
/// </summary>
public sealed class GifFileWriter : IDisposable
{
    private readonly IWICImagingFactory factory = new();
    private readonly FileStream file;
    private readonly string path;
    private readonly int width;
    private readonly int height;
    private readonly byte[] previous;
    private readonly MemoryStream encoded = new();
    private readonly MemoryStream pending = new();
    private bool hasPrevious;
    private bool hasPending;
    private byte? pendingTransparentIndex;
    private int pendingDelay;
    private bool closed;
    private bool disposed;

    public GifFileWriter(string path, int width, int height, bool loop = true)
    {
        this.path = path;
        this.width = width;
        this.height = height;
        previous = new byte[width * height * 4];
        file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        Span<byte> header = stackalloc byte[13];
        "GIF89a"u8.CopyTo(header);
        WriteUInt16(header[6..], width);
        WriteUInt16(header[8..], height);
        // No global color table: every frame carries its own palette.
        header[10] = 0x70;
        file.Write(header);
        if (loop)
        {
            file.Write([0x21, 0xFF, 0x0B]);
            file.Write("NETSCAPE2.0"u8);
            // 0 = forever.
            file.Write([0x03, 0x01, 0x00, 0x00, 0x00]);
        }
    }

    /// <summary>
    /// The delay of frame <paramref name="index"/> in whole centiseconds. Rounding the running total, not each frame,
    /// keeps the GIF at its real length: 30 fps alternates 3 and 4, 15 fps alternates 7, 7, 6.
    /// </summary>
    public static int DelayCentiseconds(int index, int fps)
    {
        static int Centiseconds(int frames, int fps) => (int)Math.Round(frames * 100.0 / fps, MidpointRounding.AwayFromZero);
        return Centiseconds(index + 1, fps) - Centiseconds(index, fps);
    }

    /// <summary>Top-down BGRA of the full size. The pixels are copied, so the caller may reuse the buffer.</summary>
    public void WriteFrame(byte[] bgra, int delayCentiseconds)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        var region = (X: 0, Y: 0, Width: width, Height: height);
        if (hasPrevious)
        {
            if (ChangedRect(previous, bgra, width, height) is { } changed)
            {
                region = changed;
            }
            else if (pendingDelay + delayCentiseconds <= ushort.MaxValue)
            {
                pendingDelay += delayCentiseconds;
                return;
            }
            else
            {
                region = (0, 0, 1, 1);
            }
        }

        EncodePatch(bgra, region);
        var bytes = encoded.GetBuffer().AsSpan(0, (int)encoded.Length);
        var parsed = Parse(bytes) ?? throw new InvalidOperationException("Cannot encode GIF frame.");
        WritePendingFrame();

        pending.SetLength(0);
        Span<byte> descriptor = stackalloc byte[10];
        descriptor[0] = 0x2C;
        WriteUInt16(descriptor[1..], region.X);
        WriteUInt16(descriptor[3..], region.Y);
        WriteUInt16(descriptor[5..], region.Width);
        WriteUInt16(descriptor[7..], region.Height);
        descriptor[9] = (byte)(0x80 | parsed.TableSizeBits);
        pending.Write(descriptor);
        pending.Write(bytes[parsed.Table]);
        pending.Write(bytes[parsed.ImageData]);
        hasPending = true;
        pendingTransparentIndex = parsed.TransparentIndex;
        pendingDelay = delayCentiseconds;
        Buffer.BlockCopy(bgra, 0, previous, 0, previous.Length);
        hasPrevious = true;
    }

    public void Finish()
    {
        if (!closed)
        {
            WritePendingFrame();
            file.WriteByte(0x3B);
            file.Flush();
            closed = true;
            Dispose();
        }
    }

    public void Cancel()
    {
        closed = true;
        Dispose();
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            closed = true;
            file.Dispose();
            encoded.Dispose();
            pending.Dispose();
            factory.Dispose();
        }
    }

    private void WritePendingFrame()
    {
        if (!hasPending)
        {
            return;
        }

        // Disposal 1 keeps the previous frame, so a patch only has to hold what changed.
        Span<byte> control = [0x21, 0xF9, 0x04, (byte)(0x04 | (pendingTransparentIndex is null ? 0 : 1)), 0, 0, pendingTransparentIndex ?? 0, 0];
        WriteUInt16(control[4..], pendingDelay);
        file.Write(control);
        file.Write(pending.GetBuffer().AsSpan(0, (int)pending.Length));
        hasPending = false;
    }

    private unsafe void EncodePatch(byte[] bgra, (int X, int Y, int Width, int Height) region)
    {
        encoded.SetLength(0);
        var stride = width * 4;
        var offset = region.Y * stride + region.X * 4;
        var length = stride * (region.Height - 1) + region.Width * 4;
        fixed (byte* pixels = bgra)
        {
            using var source = factory.CreateBitmapFromMemory((uint)region.Width, (uint)region.Height, PixelFormat.Format32bppBGRA, (uint)stride, (uint)length, pixels + offset);
            using var palette = factory.CreatePalette();
            palette.InitializeFromBitmap(source, 256, false);
            using var converter = factory.CreateFormatConverter();
            converter.Initialize(source, PixelFormat.Format8bppIndexed, BitmapDitherType.ErrorDiffusion, palette, 0.5, BitmapPaletteType.Custom);
            using var encoder = factory.CreateEncoder(ContainerFormat.Gif, encoded);
            using var frame = encoder.CreateNewFrame(out var options);
            using (options)
            {
                frame.Initialize(options!);
                frame.SetSize((uint)region.Width, (uint)region.Height);
                frame.SetPalette(palette);
                frame.WriteSource(converter);
                frame.Commit();
            }

            encoder.Commit();
        }
    }

    /// <summary>The smallest rectangle holding every pixel that differs, or null when the two frames are identical.</summary>
    internal static (int X, int Y, int Width, int Height)? ChangedRect(ReadOnlySpan<byte> old, ReadOnlySpan<byte> current, int width, int height)
    {
        var row = width * 4;
        var top = 0;
        while (top < height && old.Slice(top * row, row).SequenceEqual(current.Slice(top * row, row)))
        {
            top++;
        }

        if (top == height)
        {
            return null;
        }

        var bottom = height - 1;
        while (bottom > top && old.Slice(bottom * row, row).SequenceEqual(current.Slice(bottom * row, row)))
        {
            bottom--;
        }

        var left = width;
        var right = -1;
        for (var y = top; y <= bottom; y++)
        {
            var a = MemoryMarshal.Cast<byte, uint>(old.Slice(y * row, row));
            var b = MemoryMarshal.Cast<byte, uint>(current.Slice(y * row, row));
            var first = a.CommonPrefixLength(b);
            if (first == width)
            {
                continue;
            }

            left = Math.Min(left, first);
            var x = width - 1;
            while (x > right && a[x] == b[x])
            {
                x--;
            }

            right = Math.Max(right, x);
        }

        return (left, top, right - left + 1, bottom - top + 1);
    }

    private readonly record struct ParsedFrame(Range Table, int TableSizeBits, byte? TransparentIndex, Range ImageData);

    /// <summary>The palette and pixel data of a GIF holding one picture, or null if it is not laid out as GIF requires.</summary>
    private static ParsedFrame? Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length <= 13)
        {
            return null;
        }

        static int TableBytes(int sizeBits) => 3 << (sizeBits + 1);
        int? SkipSubBlocks(ReadOnlySpan<byte> data, int index)
        {
            while (index < data.Length)
            {
                var size = data[index];
                index += 1 + size;
                if (size == 0)
                {
                    return index;
                }
            }

            return null;
        }

        var cursor = 13;
        (Range Range, int SizeBits)? global = null;
        if ((bytes[10] & 0x80) != 0)
        {
            var sizeBits = bytes[10] & 0x07;
            global = (cursor..(cursor + TableBytes(sizeBits)), sizeBits);
            cursor += TableBytes(sizeBits);
        }

        byte? transparent = null;
        while (cursor < bytes.Length)
        {
            switch (bytes[cursor])
            {
                case 0x21:
                    if (cursor + 2 >= bytes.Length)
                    {
                        return null;
                    }

                    if (bytes[cursor + 1] == 0xF9 && cursor + 6 < bytes.Length && (bytes[cursor + 3] & 0x01) != 0)
                    {
                        transparent = bytes[cursor + 6];
                    }

                    if (SkipSubBlocks(bytes, cursor + 2) is not { } next)
                    {
                        return null;
                    }

                    cursor = next;
                    break;
                case 0x2C:
                    if (cursor + 10 >= bytes.Length)
                    {
                        return null;
                    }

                    var flags = bytes[cursor + 9];
                    cursor += 10;
                    var table = global;
                    if ((flags & 0x80) != 0)
                    {
                        var sizeBits = flags & 0x07;
                        table = (cursor..(cursor + TableBytes(sizeBits)), sizeBits);
                        cursor += TableBytes(sizeBits);
                    }

                    if (table is not { } found || found.Range.End.Value > bytes.Length || cursor >= bytes.Length || SkipSubBlocks(bytes, cursor + 1) is not { } end)
                    {
                        return null;
                    }

                    return new ParsedFrame(found.Range, found.SizeBits, transparent, cursor..end);
                default:
                    return null;
            }
        }

        return null;
    }

    private static void WriteUInt16(Span<byte> target, int value)
    {
        target[0] = (byte)(value & 0xFF);
        target[1] = (byte)((value >> 8) & 0xFF);
    }
}
