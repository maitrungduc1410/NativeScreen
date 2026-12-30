namespace NativeScreen.Core;

public enum ExportSizeRule
{
    /// <summary>The chosen height, or the full Original size.</summary>
    Chosen,

    /// <summary>A crop close to the chosen height that is not enlarged (spec/06 ADR-132). <see cref="ExportSizeDetails.InsteadOf"/> is the chosen size.</summary>
    KeptOwnSize,

    /// <summary>Original, reduced to what the format allows. <see cref="ExportSizeDetails.InsteadOf"/> is the full size.</summary>
    Limited
}

/// <summary>
/// How the size of an export comes about, for the export itself and for its explanation in the panel (spec/06 ADR-134).
/// Picture is what the crop leaves of the recording. FullSize is the video in which that picture keeps its own pixels.
/// ScreenRect is where it sits in the output, outside of zooms.
/// </summary>
public sealed record ExportSizeDetails(
    (int Width, int Height) Recording,
    (int Width, int Height) Picture,
    (int Width, int Height) FullSize,
    (int Width, int Height) Output,
    PixelRect ScreenRect,
    ExportSizeRule Rule,
    (int Width, int Height) InsteadOf)
{
    /// <summary>Video pixels per recorded pixel.</summary>

    public double Scale => ScreenRect.Width / Math.Max(1, Picture.Width);


    public bool KeepsPixels => Math.Abs(ScreenRect.Width - Picture.Width) < 0.5;
}

/// <summary>
/// Whether this PC can encode HEVC at a size and frame rate: null when it was not tried yet. Core has no encoder, so
/// NativeScreen.Export passes it in.
/// </summary>
public delegate bool? HevcSizeProbe(int width, int height, int fps);
