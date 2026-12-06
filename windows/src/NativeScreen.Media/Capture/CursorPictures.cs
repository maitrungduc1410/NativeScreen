using System.Runtime.InteropServices;
using NativeScreen.Core;

namespace NativeScreen.Media;

/// <summary>
/// Keeps a cursor that is no known system cursor as a picture (spec/02 §3.1, spec/06 ADR-116): drawn once per handle, saved
/// once per picture as `cursors/&lt;id&gt;.png` and listed in `cursor-images.json`. Runs on the telemetry writer thread.
/// </summary>
internal sealed class CursorPictures(string telemetryDirectory)
{
    private const int DiNormal = 3;
    private readonly Dictionary<nint, string> kindsByHandle = [];
    private readonly Dictionary<string, string> kindsBySignature = [];
    private readonly RecordedCursorImageIndex index = new();
    private string? hiddenKind;

    /// <summary>The `image:&lt;id&gt;` kind for this cursor, or `arrow` when it cannot be drawn or the recording has too many.</summary>
    public string KindFor(nint cursor)
    {
        // Windows hands out a new handle per CreateCursor call in some apps; the signature still finds the same picture.
        if (kindsByHandle.TryGetValue(cursor, out var known))
        {
            return known;
        }

        var kind = Picture(cursor) is { } picture
            ? BundledCursorShapes.KindOf(picture.Pixels, picture.Width, picture.Height) ?? Record(picture)
            : "arrow";
        kindsByHandle[cursor] = kind;
        return kind;
    }

    /// <summary>
    /// The kind for no cursor on screen (CSS `cursor: none`, a game, typing with the pointer hidden): a clear 1 × 1 picture, so
    /// both platforms draw nothing there without a new kind (spec/06 ADR-118). Falls back to `arrow` like any picture.
    /// </summary>
    public string HiddenKind() => hiddenKind ??= Record((new byte[4], 1, 1, 0, 0));

    private string Record((byte[] Pixels, int Width, int Height, int HotspotX, int HotspotY) picture)
    {
        var id = RecordedCursorImageIndex.Signature(picture.Pixels, picture.Width);
        if (kindsBySignature.TryGetValue(id, out var kind))
        {
            return kind;
        }

        if (index.Images.Count >= RecordedCursorImageIndex.MaxImages)
        {
            return "arrow";
        }

        try
        {
            var file = $"{RecordedCursorImageIndex.FolderName}/{id}.png";
            Directory.CreateDirectory(Path.Combine(telemetryDirectory, RecordedCursorImageIndex.FolderName));
            File.WriteAllBytes(Path.Combine(telemetryDirectory, file), PngFile.Encode(picture.Pixels, picture.Width, picture.Height));
            // Sizes on screen in DIPs, the counterpart of macOS points.
            var scale = Math.Max(1, GetDpiForSystem()) / 96.0;
            index.Images.Add(new RecordedCursorImage
            {
                Id = id,
                File = file,
                Hotspot01 = new Point01(picture.HotspotX / (double)picture.Width, picture.HotspotY / (double)picture.Height),
                PointWidth = picture.Width / scale,
                PointHeight = picture.Height / scale
            });
            var path = Path.Combine(telemetryDirectory, RecordedCursorImageIndex.FileName);
            File.WriteAllText(path + ".tmp", ProjectJson.Serialize(index));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            index.Images.RemoveAll(image => image.Id == id);
            return "arrow";
        }

        kind = RecordedCursorImageIndex.KindPrefix + id;
        kindsBySignature[id] = kind;
        return kind;
    }

    /// <summary>
    /// The cursor drawn over black and over white, which gives straight colors and alpha for every kind of cursor: with an
    /// alpha channel, color plus mask, or monochrome. Pixels that invert the screen become black.
    /// </summary>
    internal static (byte[] Pixels, int Width, int Height, int HotspotX, int HotspotY)? Picture(nint cursor)
    {
        if (!GetIconInfo(cursor, out var info))
        {
            return null;
        }

        try
        {
            var measured = info.Color != 0 ? info.Color : info.Mask;
            if (measured == 0 || GetObjectW(measured, Marshal.SizeOf<BitmapHeader>(), out var bitmap) == 0)
            {
                return null;
            }

            // A monochrome cursor's mask holds the AND and XOR halves one above the other.
            var width = bitmap.Width;
            var height = info.Color != 0 ? bitmap.Height : bitmap.Height / 2;
            if (width <= 0 || height <= 0 || width > 256 || height > 256)
            {
                return null;
            }

            var overBlack = Draw(cursor, width, height, 0x00);
            var overWhite = Draw(cursor, width, height, 0xFF);
            if (overBlack is null || overWhite is null)
            {
                return null;
            }

            var pixels = new byte[width * height * 4];
            var inverting = new bool[width * height];
            for (var i = 0; i < width * height; i++)
            {
                var o = i * 4;
                var spread = 0;
                for (var c = 0; c < 3; c++)
                {
                    spread = Math.Max(spread, overWhite[o + c] - overBlack[o + c]);
                }

                var inverts = overBlack[o] + overBlack[o + 1] + overBlack[o + 2] > overWhite[o] + overWhite[o + 1] + overWhite[o + 2] + 24;
                inverting[i] = inverts;
                var alpha = inverts ? 255 : 255 - Math.Clamp(spread, 0, 255);
                pixels[o + 3] = (byte)alpha;
                for (var c = 0; c < 3 && alpha > 0 && !inverts; c++)
                {
                    pixels[o + c] = (byte)Math.Clamp(overBlack[o + c] * 255 / alpha, 0, 255);
                }
            }

            // Inverting pixels show on any screen; drawn black they need a white edge to show on dark ones.
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var o = (y * width + x) * 4;
                    if (pixels[o + 3] == 0 && NextToInverting(inverting, width, height, x, y))
                    {
                        pixels[o] = pixels[o + 1] = pixels[o + 2] = pixels[o + 3] = 255;
                    }
                }
            }

            return (pixels, width, height, info.HotspotX, info.HotspotY);
        }
        finally
        {
            if (info.Mask != 0)
            {
                DeleteObject(info.Mask);
            }

            if (info.Color != 0)
            {
                DeleteObject(info.Color);
            }
        }
    }

    private static bool NextToInverting(bool[] inverting, int width, int height, int x, int y)
    {
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var (nx, ny) = (x + dx, y + dy);
                if (nx >= 0 && ny >= 0 && nx < width && ny < height && inverting[ny * width + nx])
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static byte[]? Draw(nint cursor, int width, int height, byte background)
    {
        var dc = CreateCompatibleDC(0);
        if (dc == 0)
        {
            return null;
        }

        var header = new BitmapInfoHeader
        {
            Size = Marshal.SizeOf<BitmapInfoHeader>(),
            Width = width,
            // Negative: rows from the top.
            Height = -height,
            Planes = 1,
            BitCount = 32
        };
        var section = CreateDIBSection(dc, ref header, 0, out var bits, 0, 0);
        try
        {
            if (section == 0 || bits == 0)
            {
                return null;
            }

            var old = SelectObject(dc, section);
            var pixels = new byte[width * height * 4];
            Array.Fill(pixels, background);
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            var drawn = DrawIconEx(dc, 0, 0, cursor, width, height, 0, 0, DiNormal);
            GdiFlush();
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            SelectObject(dc, old);
            return drawn ? pixels : null;
        }
        finally
        {
            if (section != 0)
            {
                DeleteObject(section);
            }

            DeleteDC(dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon;
        public int HotspotX;
        public int HotspotY;
        public nint Mask;
        public nint Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint icon, out IconInfo info);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int width, int height, int step, nint brush, int flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("gdi32.dll")]
    private static extern int GetObjectW(nint handle, int size, out BitmapHeader bitmap);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref BitmapInfoHeader header, uint usage, out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint handle);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();
}
