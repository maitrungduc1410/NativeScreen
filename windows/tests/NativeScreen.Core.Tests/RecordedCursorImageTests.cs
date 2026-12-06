using System.Buffers.Binary;
using System.IO.Compression;
using NativeScreen.Core;

namespace NativeScreen.Core.Tests;

/// <summary>Cursors kept as pictures (spec/02 §3.1, spec/06 ADR-116) and the theme names around them (ADR-114).</summary>
public sealed class RecordedCursorImageTests
{
    [Fact]
    public void ImageKindsCarryTheirId()
    {
        Assert.Equal("0123456789abcdef", RecordedCursorImageIndex.ImageId("image:0123456789abcdef"));
        Assert.Null(RecordedCursorImageIndex.ImageId("arrow"));
        Assert.Null(RecordedCursorImageIndex.ImageId("Image:x"));
    }

    [Fact]
    public void TheSignatureIsStableAndCountsTheWidth()
    {
        byte[] pixels = [1, 2, 3, 255, 4, 5, 6, 128];
        var id = RecordedCursorImageIndex.Signature(pixels, 2);
        Assert.Matches("^[0-9a-f]{16}$", id);
        Assert.Equal(id, RecordedCursorImageIndex.Signature(pixels.ToArray(), 2));
        // The same bytes as one column are another picture.
        Assert.NotEqual(id, RecordedCursorImageIndex.Signature(pixels, 1));
        pixels[7] = 127;
        Assert.NotEqual(id, RecordedCursorImageIndex.Signature(pixels, 2));
    }

    [Fact]
    public void TheIndexUsesTheSpecNames()
    {
        var index = new RecordedCursorImageIndex
        {
            Images = [new RecordedCursorImage { Id = "00000000000000aa", File = "cursors/00000000000000aa.png", Hotspot01 = new Point01(0.25, 0.5), PointWidth = 32, PointHeight = 24 }]
        };
        var json = ProjectJson.Serialize(index);
        foreach (var name in (string[])["\"version\"", "\"images\"", "\"id\"", "\"file\"", "\"hotspot01\"", "\"pointWidth\"", "\"pointHeight\""])
        {
            Assert.Contains(name, json, StringComparison.Ordinal);
        }

        var folder = Directory.CreateTempSubdirectory("ns-cursor-images-");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, RecordedCursorImageIndex.FileName), json);
            var read = RecordedCursorImageIndex.Load(folder.FullName);
            var image = Assert.Single(read!.Images);
            Assert.Equal(1, read.Version);
            Assert.Equal("cursors/00000000000000aa.png", image.File);
            Assert.Equal(0.25, image.Hotspot01.X);
            Assert.Equal(24, image.PointHeight);
            File.WriteAllText(Path.Combine(folder.FullName, RecordedCursorImageIndex.FileName), "{ not json");
            Assert.Null(RecordedCursorImageIndex.Load(folder.FullName));
            Assert.Null(RecordedCursorImageIndex.Load(Path.Combine(folder.FullName, "missing")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void ThePngHoldsTheStraightRgbaPixels()
    {
        // Two pixels, BGRA: opaque red, half transparent blue.
        byte[] bgra = [0, 0, 255, 255, 255, 0, 0, 128];
        var png = PngFile.Encode(bgra, 2, 1);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], png[..8]);
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(1, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        // The IEND chunk and its fixed CRC close the file.
        Assert.Equal([0, 0, 0, 0, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82], png[^12..]);

        var idatLength = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33));
        Assert.Equal("IDAT", System.Text.Encoding.ASCII.GetString(png, 37, 4));
        using var zlib = new ZLibStream(new MemoryStream(png, 41, idatLength), CompressionMode.Decompress);
        using var rows = new MemoryStream();
        zlib.CopyTo(rows);
        Assert.Equal([0, 255, 0, 0, 255, 0, 0, 255, 128], rows.ToArray());
    }

    [Fact]
    public void NewProjectsAndUnknownThemesGetTheirOwnTheme()
    {
        Assert.Equal("classic-light", CursorSpriteName.DefaultThemeId);
        Assert.Equal("classic-dark", CursorSpriteName.NormalizeThemeId(null));
        Assert.Equal("classic", CursorSpriteName.NormalizeThemeId("classic"));
        Assert.Equal("classic", CursorSpriteName.PreferredThemeOrder[0]);
        Assert.True(ProjectJson.Deserialize<CursorConfig>("{}")!.KeepRecordedCursors);
        Assert.False(ProjectJson.Deserialize<CursorConfig>("{\"keepRecordedCursors\":false}")!.KeepRecordedCursors);
    }

    [Theory]
    [InlineData("rounded", 3, "Purple")]
    [InlineData("ring", 4, "Green")]
    [InlineData("dart-color", 1, "Purple")]
    [InlineData("pixel", 2, "Light")]
    [InlineData("classic", 1, null)]
    public void VariantsAreNamedByColor(string themeId, int variant, string? name) =>
        Assert.Equal(name, CursorSpriteName.VariantName(themeId, variant));
}
