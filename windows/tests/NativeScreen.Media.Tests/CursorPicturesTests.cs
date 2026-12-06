using System.Runtime.InteropServices;
using NativeScreen.Core;

namespace NativeScreen.Media.Tests;

/// <summary>A cursor the recorder does not know is kept once as a picture (spec/06 ADR-116).</summary>
public sealed class CursorPicturesTests
{
    private const int IdcArrow = 32512;
    private const int IdcIBeam = 32513;

    [Fact]
    public void EachCursorIsSavedOnceWithItsTip()
    {
        var folder = Directory.CreateTempSubdirectory("ns-cursor-pictures-");
        try
        {
            var pictures = new CursorPictures(folder.FullName);
            var arrow = LoadCursorW(0, IdcArrow);
            var kind = pictures.KindFor(arrow);
            Assert.StartsWith(RecordedCursorImageIndex.KindPrefix, kind, StringComparison.Ordinal);
            Assert.Equal(kind, pictures.KindFor(arrow));
            var beam = pictures.KindFor(LoadCursorW(0, IdcIBeam));
            Assert.NotEqual(kind, beam);

            var index = RecordedCursorImageIndex.Load(folder.FullName);
            Assert.NotNull(index);
            Assert.Equal(2, index.Images.Count);
            var image = index.Images.Find(item => kind.EndsWith(item.Id, StringComparison.Ordinal))!;
            Assert.True(File.Exists(Path.Combine(folder.FullName, image.File)));
            // The arrow's tip is its top left corner, and it is about 32 DIPs.
            Assert.InRange(image.Hotspot01.X, 0, 0.1);
            Assert.InRange(image.Hotspot01.Y, 0, 0.1);
            Assert.InRange(image.PointHeight, 16, 64);

            if (Environment.GetEnvironmentVariable("NS_DUMP_FRAMES") is { Length: > 0 } dump)
            {
                Directory.CreateDirectory(dump);
                foreach (var saved in index.Images)
                {
                    File.Copy(Path.Combine(folder.FullName, saved.File), Path.Combine(dump, "cursor-picture-" + saved.Id + ".png"), overwrite: true);
                }
            }

            // A second recording of the same cursor names the same picture.
            var again = new CursorPictures(Path.Combine(folder.FullName, "again"));
            Assert.Equal(kind, again.KindFor(arrow));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void NoCursorIsAClearPicture()
    {
        var folder = Directory.CreateTempSubdirectory("ns-cursor-hidden-");
        try
        {
            var pictures = new CursorPictures(folder.FullName);
            var kind = pictures.HiddenKind();
            Assert.StartsWith(RecordedCursorImageIndex.KindPrefix, kind, StringComparison.Ordinal);
            Assert.Equal(kind, pictures.HiddenKind());
            var index = RecordedCursorImageIndex.Load(folder.FullName);
            Assert.NotNull(index);
            var image = Assert.Single(index.Images);
            // One clear pixel.
            Assert.Equal(PngFile.Encode(new byte[4], 1, 1), File.ReadAllBytes(Path.Combine(folder.FullName, image.File)));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [DllImport("user32.dll")]
    private static extern nint LoadCursorW(nint instance, nint name);
}
