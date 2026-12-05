using System.Runtime.CompilerServices;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace NativeScreen.Rendering;

/// <summary>
/// The pixel format of the compositor's layers on a device (spec/06 ADR-113). Layers are written by compute shaders, which needs
/// typed UAV stores. Every feature level 11 GPU has them for RGBA, but for BGRA they are optional: an Intel HD Graphics 5500
/// refused every layer with E_INVALIDARG, so the preview stopped and exports failed while recording still worked. BGRA is
/// kept where the GPU allows it (it is what the swap chain and the readers expect); otherwise layers are RGBA. Shaders read
/// and write float4 either way, Direct2D draws into both, and the swap chain and the readback follow the layers' format.
/// </summary>
public static class LayerFormat
{
    private static readonly ConditionalWeakTable<ID3D11Device, Box> Formats = [];

    /// <summary>NS_LAYER_FORMAT=rgba picks RGBA on any GPU, to test the fallback.</summary>
    private static readonly bool ForceRgba = string.Equals(Environment.GetEnvironmentVariable("NS_LAYER_FORMAT"), "rgba", StringComparison.OrdinalIgnoreCase);

    public static Format Of(ID3D11Device device) => Formats.GetValue(device, Choose).Value;

    /// <summary>Whether this format stores red first, so BGRA bytes for a file need their red and blue swapped.</summary>
    public static bool IsRgba(Format format) => format == Format.R8G8B8A8_UNorm;

    private static Box Choose(ID3D11Device device)
    {
        if (ForceRgba)
        {
            return new Box(Format.R8G8B8A8_UNorm);
        }

        const FormatSupport needed = FormatSupport.TypedUnorderedAccessView | FormatSupport.RenderTarget | FormatSupport.ShaderSample;
        var support = device.CheckFormatSupport(Format.B8G8R8A8_UNorm);
        return new Box((support & needed) == needed ? Format.B8G8R8A8_UNorm : Format.R8G8B8A8_UNorm);
    }

    private sealed class Box(Format value)
    {
        public Format Value { get; } = value;
    }
}
