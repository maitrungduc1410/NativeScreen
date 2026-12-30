using System.Globalization;

namespace NativeScreen.Core;

public sealed class ExportSettings
{
    public ExportFormat Format { get; set; } = ExportFormat.Mp4;
    public int Fps { get; set; } = 60;
    /// <summary><see cref="ResolutionHeight"/> of the Original choice: the recording keeps its own pixels (spec/06 ADR-134).</summary>
    public const int OriginalSize = 0;

    /// <summary>The height of the video, or <see cref="OriginalSize"/>.</summary>
    public int ResolutionHeight { get; set; } = 2160;
    public ExportCompression Compression { get; set; } = ExportCompression.Studio;
    public Mp4CodecOption Mp4Codec { get; set; } = Mp4CodecOption.H264;
    public ProResProfileOption ProResProfile { get; set; } = ProResProfileOption.Hq422;
    public bool GifHighQuality { get; set; }
    public bool GifDisableLoop { get; set; }

    public void Normalize()
    {
        var allowed = AllowedFps(Format);
        if (!allowed.Contains(Fps))
        {
            Fps = allowed.FirstOrDefault(fps => fps <= Fps);
            if (Fps == 0)
            {
                Fps = allowed.Count == 0 ? 30 : allowed[0];
            }
        }

        var enabled = EnabledHeights();
        if (!IsResolutionEnabled(ResolutionHeight))
        {
            var lower = enabled.OrderByDescending(height => height).FirstOrDefault(height => height <= ResolutionHeight);
            ResolutionHeight = lower != 0 ? lower : enabled.Count == 0 ? 1080 : enabled[0];
        }
    }

    public (int Width, int Height) OutputSize(double aspect)
    {
        var safe = Math.Max(0.2, aspect);
        var height = Math.Max(2, ResolutionHeight & ~1);
        var width = Math.Max(2, (int)Math.Round(height * safe, MidpointRounding.AwayFromZero) & ~1);
        return (width, height);
    }

    /// <summary>
    /// The size of this project's export, exactly as it is written to the file, and how it comes about. A camera-only
    /// picture never gets a device frame (spec/06 ADR-77).
    /// </summary>
    public ExportSizeDetails SizeDetails(ProjectDocument document, double sourceWidth, double sourceHeight, bool hasCamera = false, bool cameraOnly = false, HevcSizeProbe? hevc = null)
    {
        static int Whole(double value) => Math.Max(2, (int)Math.Round(value, MidpointRounding.AwayFromZero));
        static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2, MidpointRounding.AwayFromZero) * 2);
        var canvas = document.Canvas;
        var picture = (Width: Whole(sourceWidth * canvas.CropRect01.Width), Height: Whole(sourceHeight * canvas.CropRect01.Height));
        var aspect = canvas.EffectiveAspectRatio(sourceWidth, sourceHeight);
        PixelRect Screen(double width, double height) => StageLayoutEngine.BaseScreenRect(document, width, height, picture.Width, picture.Height, hasCamera, cameraOnly);

        // The layout scales with the canvas, so one measurement in a large one gives the size at which the picture is 1:1.
        const double reference = 4320;
        var safe = Math.Max(0.2, aspect);
        var share = picture.Width / Math.Max(1, Screen(reference * safe, reference).Width);
        var full = (Width: Even(reference * safe * share), Height: Even(reference * share));

        var output = full;
        var insteadOf = full;
        var rule = ExportSizeRule.Chosen;
        if (IsOriginalSize())
        {
            foreach (var (longestSide, pixels, blocks) in OriginalSizeLimits())
            {
                var scale = Math.Min(1, Math.Min(longestSide / (double)Math.Max(full.Width, full.Height), Math.Sqrt(pixels / ((double)full.Width * full.Height))));
                output = Reduced(full, scale);
                while (Blocks(output) > blocks)
                {
                    // One pair of pixels less on the longer side, the other one follows.
                    scale = (Math.Max(output.Width, output.Height) - 2 + 0.01) / Math.Max(full.Width, full.Height);
                    output = Reduced(full, scale);
                }

                rule = scale < 1 ? ExportSizeRule.Limited : ExportSizeRule.Chosen;
                if (hevc?.Invoke(output.Width, output.Height, Fps) != false)
                {
                    break;
                }
            }
        }
        else
        {
            output = OutputSize(aspect);
            // A crop or a window slightly smaller than the chosen resolution keeps its own pixels: 1920x1040 at 1080p would be
            // enlarged by 4 %, which blurs all text (spec/06 ADR-132).
            if (canvas.AspectRatioMode == AspectRatioMode.Auto && canvas.PaddingRatio < 0.0005 && (!document.FrameStyle.DeviceMockup.Enabled || cameraOnly)
                && picture.Width % 2 == 0 && picture.Height % 2 == 0 && picture.Height < output.Height && picture.Height >= output.Height * 0.9)
            {
                insteadOf = output;
                output = picture;
                rule = ExportSizeRule.KeptOwnSize;
            }
        }

        return new ExportSizeDetails((Whole(sourceWidth), Whole(sourceHeight)), picture, full, output, Screen(output.Width, output.Height), rule, insteadOf);
    }

    // Rounded down, so it stays under the limit.
    private static (int Width, int Height) Reduced((int Width, int Height) size, double scale) =>
        scale < 1 ? (Math.Max(2, (int)(size.Width * scale) & ~1), Math.Max(2, (int)(size.Height * scale) & ~1)) : size;

    private static int Blocks((int Width, int Height) size) => (size.Width + 15) / 16 * ((size.Height + 15) / 16);

    /// <summary>
    /// The largest video Original makes. H.264 stops at the picture size of level 5.2 (4096x2304), which counts started
    /// blocks of 16x16: 3754x2512 has fewer pixels but more blocks, and an AMD encoder hangs on it. Many players refuse a
    /// larger file too. A GIF stays at the size of its largest choice. HEVC encoders differ, and many stop at 4096 a side: the
    /// next limit counts when this PC says no to the size of the one before.
    /// </summary>
    private (int LongestSide, long Pixels, int Blocks)[] OriginalSizeLimits() => Format switch
    {
        ExportFormat.Gif => [(1920, 1920 * 1080, int.MaxValue)],
        ExportFormat.Mp4 when Mp4Codec != Mp4CodecOption.H265 => [(8192, 4096 * 2304, 4096 * 2304 / 256)],
        ExportFormat.Mp4 => [(8192, 8192 * 4320, int.MaxValue), (4096, 4096 * 4096, int.MaxValue), (4096, 4096 * 2304, int.MaxValue)],
        _ => [(8192, 8192 * 4320, int.MaxValue)]
    };

    // A method, not a property: settings are written to JSON, where only the height belongs.
    public bool IsOriginalSize() => ResolutionHeight == OriginalSize;

    /// <summary>The choices of the export panel.</summary>
    public List<int> ResolutionChoices() => [.. Heights(Format), OriginalSize];

    public bool IsResolutionEnabled(int height) => height == OriginalSize || EnabledHeights().Contains(height);

    /// <summary>"4K", "1080p", or the catalog key "Original".</summary>
    public static string ResolutionLabel(int height) => height switch
    {
        OriginalSize => "Original",
        2160 => "4K",
        _ => $"{height}p"
    };

    /// <summary>For the logs, in English.</summary>
    public string ResolutionLogLabel() => IsOriginalSize() ? "original size" : $"{ResolutionHeight}p";

    public List<int> EnabledHeights()
    {
        var all = Heights(Format);
        if (Format == ExportFormat.Mp4 && (Compression == ExportCompression.Web || Compression == ExportCompression.WebLow))
        {
            return all.Where(height => height <= 1080).ToList();
        }

        return all;
    }

    public static List<int> AllowedFps(ExportFormat format) => format == ExportFormat.Gif
        ? [50, 30, 25, 20, 15, 10]
        : [60, 50, 30, 25, 24, 20, 10];

    public static List<int> Heights(ExportFormat format) => format == ExportFormat.Gif
        ? [480, 720, 1080]
        : [720, 1080, 2160];
}

public sealed class ExportEstimate
{
    public string Format { get; init; } = "";
    public int Fps { get; init; }
    public int Height { get; init; }
    public string Compression { get; init; } = "";
    public string Codec { get; init; } = "";
    public string Size { get; init; } = "";
    public string Duration { get; init; } = "";
    public int VideoBitrate { get; init; }
}

public static class ExportEstimator
{
    public static int TargetMp4Bitrate(ExportCompression compression, Mp4CodecOption codec, int width, int height, int fps)
    {
        const double refPixels = 1920.0 * 1080.0;
        var bpp = compression switch
        {
            ExportCompression.SocialMedia => 0.0221,
            ExportCompression.Web => 0.0110,
            ExportCompression.WebLow => 0.0038,
            _ => 0.0816
        };
        var pixelScale = Math.Pow(Math.Max(1, (double)width * height) / refPixels, 0.78);
        var fpsScale = Math.Pow(Math.Max(1, fps) / 60.0, 0.57);
        var codecFactor = codec == Mp4CodecOption.H265 ? 0.72 : 1.0;
        return Math.Max(600_000, (int)Math.Round(bpp * refPixels * 60.0 * pixelScale * fpsScale * codecFactor, MidpointRounding.AwayFromZero));
    }

    public static string SizeString(ExportSettings config, double aspect, double durationMs, bool hasAudio = false, (int Width, int Height)? pixels = null)
    {
        var (width, height) = pixels ?? config.OutputSize(aspect);
        var seconds = Math.Max(0.5, durationMs / 1000.0);
        if (config.Format == ExportFormat.Mp4)
        {
            var bitrate = TargetMp4Bitrate(config.Compression, config.Mp4Codec == Mp4CodecOption.Both ? Mp4CodecOption.H264 : config.Mp4Codec, width, height, config.Fps);
            var bytes = ((bitrate + (hasAudio ? 165_000.0 : 0)) / 8.0) * seconds;
            return FormatRange(bytes * 0.65, bytes * 1.50);
        }

        if (config.Format == ExportFormat.ProRes)
        {
            var reference = config.ProResProfile switch
            {
                ProResProfileOption.Lt422 => 102_000_000.0,
                ProResProfileOption.Standard422 => 147_000_000.0,
                ProResProfileOption.P4444 => 330_000_000.0,
                _ => 220_000_000.0
            };
            var bps = reference * ((double)width * height / (1920.0 * 1080.0)) * (config.Fps / 30.0);
            var bytes = ((bps + (hasAudio ? 48_000.0 * 24 * 2 : 0)) / 8.0) * seconds;
            return FormatRange(bytes * 0.80, bytes * 1.10);
        }

        var quality = config.GifHighQuality ? 1.8 : 1.0;
        var perFrame = 75_000.0 * Math.Pow((double)width * height / (1920.0 * 1080.0), 0.80) * quality;
        var typical = perFrame * seconds * config.Fps;
        return FormatRange(typical * 0.35, typical * 1.60);
    }

    /// <summary>The estimate in English ("19 seconds", "1 hour 5 minutes"), as the conformance fixtures have it.</summary>
    public static string DurationString(ExportSettings config, double aspect, double durationMs) =>
        DescribeDuration(DurationSeconds(config, aspect, durationMs), (key, count) => key.Replace("%@", count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));

    /// <summary>
    /// Seconds as text, one unit key at a time: `1 second` / `%@ seconds`, `1 minute` / `%@ minutes`, `1 hour` / `%@ hours`,
    /// joined with a space ("1 hour 5 minutes"). The UI passes a translating <paramref name="unit"/>; the keys are shared
    /// with macOS (spec/06 ADR-44).
    /// </summary>
    public static string DescribeDuration(int seconds, Func<string, int, string> unit)
    {
        string Unit(int count, string one, string many) => unit(count == 1 ? one : many, count);
        if (seconds < 60)
        {
            return Unit(seconds, "1 second", "%@ seconds");
        }

        var minutes = (int)Math.Round(seconds / 60.0, MidpointRounding.AwayFromZero);
        if (minutes < 60)
        {
            return Unit(minutes, "1 minute", "%@ minutes");
        }

        var hours = Unit(minutes / 60, "1 hour", "%@ hours");
        return minutes % 60 > 0 ? hours + " " + Unit(minutes % 60, "1 minute", "%@ minutes") : hours;
    }

    public static int DurationSeconds(ExportSettings config, double aspect, double durationMs, (int Width, int Height)? pixels = null)
    {
        var (width, height) = pixels ?? config.OutputSize(aspect);
        var seconds = Math.Max(0.5, durationMs / 1000.0);
        var frames = seconds * config.Fps;
        var ratio = Math.Clamp((double)width * height / (3840.0 * 2160.0), 0, 1);
        var encoding = 60.0 - 28.5 * ratio;
        var estimate = Math.Max(1, (int)Math.Round(frames / encoding, MidpointRounding.AwayFromZero));
        if (config.Format == ExportFormat.Gif)
        {
            estimate = Math.Max(1, (int)Math.Round(estimate * 1.2, MidpointRounding.AwayFromZero));
        }

        return estimate;
    }

    public static List<ExportEstimate> Rows(ProjectDocument document, int sourceWidth, int sourceHeight, double durationMs)
    {
        var aspect = document.Canvas.EffectiveAspectRatio(sourceWidth, sourceHeight);
        var rows = new List<ExportEstimate>();
        foreach (var format in new[] { ExportFormat.Mp4, ExportFormat.ProRes, ExportFormat.Gif })
        {
            foreach (var fps in ExportSettings.AllowedFps(format))
            {
                foreach (var height in ExportSettings.Heights(format))
                {
                    var config = new ExportSettings { Format = format, Fps = fps, ResolutionHeight = height };
                    config.Normalize();
                    if (format == ExportFormat.Mp4)
                    {
                        foreach (var compression in new[] { ExportCompression.Studio, ExportCompression.SocialMedia, ExportCompression.Web, ExportCompression.WebLow })
                        {
                            var row = new ExportSettings
                            {
                                Format = format,
                                Fps = config.Fps,
                                ResolutionHeight = config.ResolutionHeight,
                                Compression = compression,
                                Mp4Codec = Mp4CodecOption.H264
                            };
                            row.Normalize();
                            if (row.ResolutionHeight != height || row.Fps != fps)
                            {
                                continue;
                            }

                            var size = row.OutputSize(aspect);
                            rows.Add(new ExportEstimate
                            {
                                Format = "mp4",
                                Fps = fps,
                                Height = height,
                                Compression = Name(compression),
                                Codec = "h264",
                                Size = SizeString(row, aspect, durationMs),
                                Duration = DurationString(row, aspect, durationMs),
                                VideoBitrate = TargetMp4Bitrate(compression, Mp4CodecOption.H264, size.Width, size.Height, fps)
                            });
                        }
                    }
                    else
                    {
                        if (config.ResolutionHeight != height || config.Fps != fps)
                        {
                            continue;
                        }

                        rows.Add(new ExportEstimate
                        {
                            Format = format == ExportFormat.Gif ? "gif" : "prores",
                            Fps = fps,
                            Height = height,
                            Compression = format == ExportFormat.Gif ? "standard" : "422-hq",
                            Codec = format == ExportFormat.Gif ? "gif" : "prores",
                            Size = SizeString(config, aspect, durationMs),
                            Duration = DurationString(config, aspect, durationMs),
                            VideoBitrate = 0
                        });
                    }
                }
            }
        }

        return rows;
    }

    public static string FormatRange(double lowBytes, double highBytes)
    {
        var low = Unit(lowBytes);
        var high = Unit(highBytes);
        if (low.Unit == high.Unit)
        {
            return low.Amount == high.Amount ? $"{high.Amount}{high.Unit}" : $"{low.Amount}\u2013{high.Amount}{high.Unit}";
        }

        return $"{low.Amount}{low.Unit}\u2013{high.Amount}{high.Unit}";
    }

    private static (string Amount, string Unit) Unit(double bytes)
    {
        var kb = bytes / 1000.0;
        if (kb < 100)
        {
            return ($"{Math.Max(1, (int)Math.Round(kb, MidpointRounding.AwayFromZero))}", "KB");
        }

        if (kb < 995)
        {
            return ($"{(int)Math.Round(kb / 10.0, MidpointRounding.AwayFromZero) * 10}", "KB");
        }

        var mb = bytes / 1_000_000.0;
        if (mb < 25)
        {
            return (OneDecimal(mb), "MB");
        }

        var step = mb < 100 ? 5.0 : 10.0;
        var stepped = (int)Math.Round(mb / step, MidpointRounding.AwayFromZero) * step;
        if (stepped < 1000)
        {
            return ($"{stepped}", "MB");
        }

        return (OneDecimal(mb / 1000.0), "GB");
    }

    /// <summary>
    /// Matches Darwin <c>printf("%.1f")</c>. Multiplying by ten first turns values such as
    /// 3.1499999999999999 into an exact midpoint, which then prints 3.2 instead of 3.1.
    /// </summary>
    private static string OneDecimal(double value)
    {
        var negative = value < 0;
        var text = Math.Abs(value).ToString("G17", CultureInfo.InvariantCulture);
        var dot = text.IndexOf('.');
        var whole = dot < 0 ? text : text[..dot];
        var frac = dot < 0 ? "" : text[(dot + 1)..];
        if (frac.Length == 0)
        {
            return (negative ? "-" : "") + whole + ".0";
        }

        var digit = frac[0] - '0';
        var roundUp = frac.Length > 1 && frac[1] >= '5';
        if (roundUp)
        {
            digit++;
        }

        if (digit == 10)
        {
            whole = (long.Parse(whole, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
            digit = 0;
        }

        return $"{(negative ? "-" : "")}{whole}.{digit}";
    }

    private static string Name(ExportCompression compression) => compression switch
    {
        ExportCompression.SocialMedia => "social-media",
        ExportCompression.Web => "web-high",
        ExportCompression.WebLow => "web-low",
        _ => "studio"
    };
}
