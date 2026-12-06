using System.Runtime.InteropServices;
using NativeScreen.Core;

namespace NativeScreen.Media.Tests;

/// <summary>
/// The cursors a browser draws for CSS kinds Windows does not have are recorded as those kinds (spec/06 ADR-118). Reads them
/// from the browsers installed on this machine; with none installed there is nothing to check.
/// </summary>
public sealed class BundledCursorShapesTests
{
    private const int RtGroupCursor = 12;
    private const uint ImageCursor = 2;
    private const uint LoadAsDataFile = 0x2;
    private const uint LoadAsImageResource = 0x20;

    private static readonly string[] Expected =
        ["link", "copy", "openHand", "closedHand", "zoomIn", "zoomOut", "resizeLeftRight", "resizeUpDown", "crosshair", "iBeam"];

    private static IEnumerable<string> BrowserLibraries()
    {
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            foreach (var (folder, file) in new[] { (@"Google\Chrome\Application", "chrome.dll"), (@"Microsoft\Edge\Application", "msedge.dll") })
            {
                var application = Path.Combine(Environment.GetFolderPath(root), folder);
                if (Directory.Exists(application))
                {
                    foreach (var path in Directory.EnumerateFiles(application, file, SearchOption.AllDirectories))
                    {
                        yield return path;
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(32, true)]
    [InlineData(40, true)]
    [InlineData(40, false)]
    [InlineData(48, true)]
    [InlineData(48, false)]
    [InlineData(56, true)]
    [InlineData(56, false)]
    [InlineData(64, true)]
    public void EachBundledCursorIsKnownOnce(int size, bool fromPixelCenters)
    {
        var dump = Environment.GetEnvironmentVariable("NS_DUMP_CURSOR_SHAPES");
        foreach (var library in BrowserLibraries())
        {
            var module = LoadLibraryExW(library, 0, LoadAsDataFile | LoadAsImageResource);
            Assert.NotEqual(0, module);
            try
            {
                var found = new List<string>();
                var lines = new List<string>();
                foreach (var id in ResourceIds(module))
                {
                    var cursor = LoadImageW(module, id, ImageCursor, 32, 32, 0);
                    if (cursor == 0 || CursorPictures.Picture(cursor) is not { } drawn)
                    {
                        continue;
                    }

                    // Windows draws the 32 px cursor larger at higher display scales, by repeating pixels.
                    var picture = (Pixels: Scaled(drawn.Pixels, drawn.Width, size, fromPixelCenters), Width: size, Height: size);
                    var kind = BundledCursorShapes.KindOf(picture.Pixels, picture.Width, picture.Height);
                    if (kind is not null)
                    {
                        found.Add(kind);
                    }

                    if (dump is { Length: > 0 })
                    {
                        Directory.CreateDirectory(dump);
                        var name = $"{Path.GetFileNameWithoutExtension(library)}-{size}{(fromPixelCenters ? "" : "c")}-{id}";
                        File.WriteAllBytes(Path.Combine(dump, name + ".png"), PngFile.Encode(picture.Pixels, picture.Width, picture.Height));
                        var mask = BundledCursorShapes.DarkMask(picture.Pixels, picture.Width, picture.Height);
                        var (nearest, best, second) = BundledCursorShapes.Nearest(mask);
                        lines.Add($"{name} {kind ?? "-"} nearest {nearest} {best:F2}/{second:F2} cells {(nearest is null ? 1 : BundledCursorShapes.Differing(mask, nearest)):F2} {Convert.ToBase64String(mask)}");
                    }
                }

                if (dump is { Length: > 0 })
                {
                    File.AppendAllLines(Path.Combine(dump, "masks.txt"), lines);
                }

                foreach (var kind in Expected)
                {
                    Assert.True(found.Count(item => item == kind) == 1, $"{library} at {size} px ({(fromPixelCenters ? "centers" : "corners")}): {kind} found {found.Count(item => item == kind)} times");
                }
            }
            finally
            {
                FreeLibrary(module);
            }
        }
    }

    /// <summary>
    /// <c>NS_TEST_CURSOR_PICTURES=&lt;telemetry folder&gt;</c> prints what each picture a recording kept would be recorded as
    /// now, to check a recording made before ADR-118 or at a display scale the test does not draw.
    /// </summary>
    [Fact]
    public async Task KeptPicturesOfARecording()
    {
        if (Environment.GetEnvironmentVariable("NS_TEST_CURSOR_PICTURES") is not { Length: > 0 } telemetry)
        {
            return;
        }

        var index = RecordedCursorImageIndex.Load(telemetry);
        Assert.NotNull(index);
        var lines = new List<string>();
        foreach (var image in index.Images)
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(Path.Combine(telemetry, image.File)));
            using var stream = await file.OpenReadAsync();
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
            var data = await decoder.GetPixelDataAsync(
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Straight,
                new Windows.Graphics.Imaging.BitmapTransform(),
                Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation,
                Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
            var pixels = data.DetachPixelData();
            var (width, height) = ((int)decoder.PixelWidth, (int)decoder.PixelHeight);
            var (nearest, best, second) = BundledCursorShapes.Nearest(BundledCursorShapes.DarkMask(pixels, width, height));
            lines.Add($"{image.Id} {width}x{height}: {BundledCursorShapes.KindOf(pixels, width, height) ?? "picture"} (nearest {nearest} {best:F2}, next {second:F2})");
        }

        File.WriteAllLines(Path.Combine(Path.GetTempPath(), "ns-cursor-pictures.txt"), lines);
    }

    /// <summary>Repeats pixels, picking the source by the center or by the corner of each new pixel.</summary>
    private static byte[] Scaled(byte[] bgra, int from, int to, bool fromPixelCenters)
    {
        var scaled = new byte[to * to * 4];
        for (var y = 0; y < to; y++)
        {
            for (var x = 0; x < to; x++)
            {
                var (sx, sy) = fromPixelCenters ? ((2 * x + 1) * from / (2 * to), (2 * y + 1) * from / (2 * to)) : (x * from / to, y * from / to);
                Array.Copy(bgra, (sy * from + sx) * 4, scaled, (y * to + x) * 4, 4);
            }
        }

        return scaled;
    }

    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    public void SystemCursorsAreNotTakenForThem(int size)
    {
        // Arrow, I-beam, wait, cross, up arrow, the four resizes, move, no, hand, progress, help, pen.
        foreach (var id in new[] { 32512, 32513, 32514, 32515, 32516, 32642, 32643, 32644, 32645, 32646, 32648, 32649, 32650, 32651, 32631 })
        {
            var cursor = LoadImageW(0, id, ImageCursor, size, size, LoadShared);
            if (cursor != 0 && CursorPictures.Picture(cursor) is { } picture)
            {
                var kind = BundledCursorShapes.KindOf(picture.Pixels, picture.Width, picture.Height);
                // The cross is a cross either way.
                Assert.True(kind is null || (id == 32515 && kind == "crosshair"), $"cursor {id} at {size} px taken for {kind}");
            }
        }
    }

    private const uint LoadShared = 0x8000;

    private static List<nint> ResourceIds(nint module)
    {
        var ids = new List<nint>();
        EnumResourceNamesW(module, RtGroupCursor, (_, _, name, _) =>
        {
            ids.Add(name);
            return true;
        }, 0);
        return ids;
    }

    private delegate bool EnumNameProc(nint module, nint type, nint name, nint parameter);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryExW(string file, nint reserved, uint flags);

    [DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(nint module);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumResourceNamesW(nint module, nint type, EnumNameProc callback, nint parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint LoadImageW(nint instance, nint name, uint type, int width, int height, uint flags);
}
