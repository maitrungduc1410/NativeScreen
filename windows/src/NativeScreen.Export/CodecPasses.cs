using NativeScreen.Core;
using NativeScreen.Media;

namespace NativeScreen.Export;

/// <summary>The one or two encodes of an export: `Both` writes &lt;name&gt;.mp4, then &lt;name&gt;-hevc.mp4 next to it.</summary>
public static class CodecPasses
{
    public delegate Task Encode(string path, ExportSettings settings, int pass);

    public static bool UsesHevc(ExportSettings settings) => settings.Format == ExportFormat.Mp4 && settings.Mp4Codec != Mp4CodecOption.H264;

    public static bool IsBoth(ExportSettings settings) => settings.Format == ExportFormat.Mp4 && settings.Mp4Codec == Mp4CodecOption.Both;

    /// <summary>
    /// False when the settings ask for HEVC and this PC cannot encode it at the export's size. <paramref name="size"/> is asked
    /// again after a no: Original gets smaller then (spec/06 ADR-134).
    /// </summary>
    public static async Task<bool> CanEncodeAsync(ExportSettings settings, Func<(int Width, int Height)> size)
    {
        if (!UsesHevc(settings))
        {
            return true;
        }

        var tried = size();
        while (!await HevcEncoder.IsAvailableAsync(tried.Width, tried.Height, settings.Fps))
        {
            var next = size();
            if (next == tried)
            {
                return false;
            }

            tried = next;
        }

        return true;
    }

    /// <summary>
    /// Runs them in order. The H.264 file of `Both` is complete before HEVC starts, so a failing HEVC encode keeps it:
    /// then the partial HEVC file is deleted and the failure returned. A full disk is thrown, since the caller can export
    /// to another drive (spec/06 ADR-129).
    /// </summary>
    public static async Task<Exception?> RunAsync(string path, ExportSettings settings, Encode encode, CancellationToken cancel)
    {
        if (!IsBoth(settings))
        {
            await encode(path, settings, 0);
            return null;
        }

        await encode(path, With(settings, Mp4CodecOption.H264), 0);
        var companion = ExportArtifacts.CompanionPath(path);
        try
        {
            await encode(companion, With(settings, Mp4CodecOption.H265), 1);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !cancel.IsCancellationRequested && !ExportArtifacts.IsDiskFull(exception))
        {
            await Task.Run(() => ExportArtifacts.DeletePartial(companion, withCompanion: false));
            return exception;
        }
    }

    private static ExportSettings With(ExportSettings settings, Mp4CodecOption codec)
    {
        var copy = ProjectJson.Clone(settings);
        copy.Mp4Codec = codec;
        return copy;
    }
}
