using Vortice.WIC;

namespace NativeScreen.Media.Tests;

public sealed class GifFileWriterTests
{
    private const int Width = 160;
    private const int Height = 90;

    [Theory]
    [InlineData(30, 30, 100)]
    [InlineData(15, 32, 213)]
    [InlineData(24, 50, 208)]
    public void DelaysAddUpToTheRealLength(int fps, int frames, int centiseconds)
    {
        var total = 0;
        for (var index = 0; index < frames; index++)
        {
            var delay = GifFileWriter.DelayCentiseconds(index, fps);
            Assert.InRange(delay, (int)Math.Floor(100.0 / fps), (int)Math.Ceiling(100.0 / fps));
            total += delay;
        }

        Assert.Equal(centiseconds, total);
    }

    [Fact]
    public void EveryFrameHasItsDelayAndOnlyTheChangeIsStored()
    {
        var path = Path.Combine(Path.GetTempPath(), "ns-gif-" + Guid.NewGuid().ToString("N") + ".gif");
        try
        {
            using (var writer = new GifFileWriter(path, Width, Height))
            {
                var pixels = Frame(square: 0);
                writer.WriteFrame(pixels, 7);
                // The same buffer, changed in place: the writer must have kept its own copy.
                Fill(pixels, Frame(square: 1));
                writer.WriteFrame(pixels, 7);
                // Identical: only the delay of the frame before grows.
                writer.WriteFrame(pixels, 6);
                Fill(pixels, Frame(square: 2));
                writer.WriteFrame(pixels, 7);
                writer.Finish();
            }

            var frames = Read(File.ReadAllBytes(path));
            Assert.Equal([7, 13, 7], frames.Select(frame => frame.Delay));
            Assert.All(frames, frame => Assert.Equal(1, frame.Disposal));
            Assert.Equal((0, 0, Width, Height), frames[0].Rect);
            // The square moves 20 px right: the patch covers the old and the new place only.
            Assert.Equal((10, 30, 40, 20), frames[1].Rect);
            Assert.Equal((30, 30, 40, 20), frames[2].Rect);

            using var factory = new IWICImagingFactory();
            using var decoder = factory.CreateDecoderFromFileName(path);
            Assert.Equal(3u, decoder.FrameCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ChangedRectIsNullForIdenticalFrames()
    {
        var frame = Frame(square: 0);
        Assert.Null(GifFileWriter.ChangedRect(frame, (byte[])frame.Clone(), Width, Height));
    }

    private static byte[] Frame(int square)
    {
        var pixels = new byte[Width * Height * 4];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var index = (y * Width + x) * 4;
                var inSquare = x >= 10 + square * 20 && x < 30 + square * 20 && y >= 30 && y < 50;
                pixels[index] = inSquare ? (byte)240 : (byte)(x * 255 / Width);
                pixels[index + 1] = inSquare ? (byte)40 : (byte)(y * 255 / Height);
                pixels[index + 2] = inSquare ? (byte)40 : (byte)90;
                pixels[index + 3] = 255;
            }
        }

        return pixels;
    }

    private static void Fill(byte[] target, byte[] source) => Buffer.BlockCopy(source, 0, target, 0, source.Length);

    private static List<(int Delay, int Disposal, (int, int, int, int) Rect)> Read(byte[] bytes)
    {
        Assert.Equal("GIF89a"u8.ToArray(), bytes[..6]);
        var cursor = 13 + ((bytes[10] & 0x80) != 0 ? 3 << ((bytes[10] & 7) + 1) : 0);
        var frames = new List<(int, int, (int, int, int, int))>();
        (int Delay, int Disposal)? control = null;
        int Skip(int index)
        {
            while (bytes[index] != 0)
            {
                index += bytes[index] + 1;
            }

            return index + 1;
        }

        int UInt16(int index) => bytes[index] | (bytes[index + 1] << 8);
        while (bytes[cursor] != 0x3B)
        {
            if (bytes[cursor] == 0x21)
            {
                if (bytes[cursor + 1] == 0xF9)
                {
                    control = (UInt16(cursor + 4), (bytes[cursor + 3] >> 2) & 7);
                }

                cursor = Skip(cursor + 2);
            }
            else
            {
                Assert.Equal(0x2C, bytes[cursor]);
                Assert.NotNull(control);
                frames.Add((control.Value.Delay, control.Value.Disposal, (UInt16(cursor + 1), UInt16(cursor + 3), UInt16(cursor + 5), UInt16(cursor + 7))));
                control = null;
                var flags = bytes[cursor + 9];
                cursor += 10 + ((flags & 0x80) != 0 ? 3 << ((flags & 7) + 1) : 0);
                cursor = Skip(cursor + 1);
            }
        }

        return frames;
    }
}
