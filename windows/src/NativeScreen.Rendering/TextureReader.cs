using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace NativeScreen.Rendering;

/// <summary>
/// Reads frames of one size back to the CPU as BGRA, with one staging texture and one buffer for the whole run. Reading
/// every frame of an export into a new array put 3.7 MB (720p) to 8.3 MB (1080p) on the large object heap per frame.
/// </summary>
public sealed class TextureReader(ID3D11Device device, int width, int height) : IDisposable
{
    private ID3D11Texture2D? staging;
    private Format stagingFormat;

    /// <summary>The last frame read. The next <see cref="Read"/> overwrites it.</summary>
    public byte[] Pixels { get; } = new byte[width * height * 4];

    public byte[] Read(ID3D11DeviceContext context, ID3D11Texture2D source)
    {
        var format = source.Description.Format;
        if (staging is null || stagingFormat != format)
        {
            staging?.Dispose();
            staging = Create(device, format, width, height);
            stagingFormat = format;
        }

        Copy(context, source, staging, Pixels, width, height, LayerFormat.IsRgba(format));
        return Pixels;
    }

    public void Dispose()
    {
        staging?.Dispose();
        staging = null;
    }

    internal static ID3D11Texture2D Create(ID3D11Device device, Format format, int width, int height) =>
        device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = format,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            CPUAccessFlags = CpuAccessFlags.Read
        });

    internal static void Copy(ID3D11DeviceContext context, ID3D11Texture2D source, ID3D11Texture2D staging, byte[] pixels, int width, int height, bool rgba)
    {
        context.CopyResource(staging, source);
        var mapped = context.Map(staging, 0, MapMode.Read);
        try
        {
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(mapped.DataPointer + (nint)(y * mapped.RowPitch), pixels, y * width * 4, width * 4);
            }
        }
        finally
        {
            context.Unmap(staging, 0);
        }

        if (rgba)
        {
            for (var index = 0; index < pixels.Length; index += 4)
            {
                (pixels[index], pixels[index + 2]) = (pixels[index + 2], pixels[index]);
            }
        }
    }
}
