using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using NativeScreen.Core;
using NativeScreen.Export;
using NativeScreen.Media;

namespace NativeScreen.App;

/// <summary>The size of the export in the export settings, and the popover that explains it (spec/06 ADR-134).</summary>
public sealed partial class EditorWindow
{
    private Flyout? sizeFlyout;
    private Button? sizeInfoButton;

    /// <summary>The defaults, with the resolution of the last export from the panel.</summary>
    private static ExportSettings InitialExportSettings()
    {
        var settings = new ExportSettings();
        if (AppSettings.Shared.LastExportResolution is { } height && settings.IsResolutionEnabled(height))
        {
            settings.ResolutionHeight = height;
        }

        return settings;
    }

    /// <summary>A GIF has its own, smaller choices, which must not become the default of the videos.</summary>
    private void RememberExportResolution()
    {
        if (exportSettings.Format != ExportFormat.Gif && AppSettings.Shared.LastExportResolution != exportSettings.ResolutionHeight)
        {
            AppSettings.Shared.LastExportResolution = exportSettings.ResolutionHeight;
            AppSettings.Shared.Save();
        }
    }

    private ExportSizeDetails SizeDetails(ExportSettings settings) =>
        settings.SizeDetails(session.Document, source.SourceWidth, source.SourceHeight, source.HasCamera, session.IsCameraOnly, ExportSource.HevcProbe(settings));

    private (int Width, int Height) ExportSize() => SizeDetails(exportSettings).Output;

    private StackPanel ExportSizeLine(int width, int height)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        line.Children.Add(Ui.Text($"{width}px × {height}px", 12.5, "Ink45"));
        sizeInfoButton = Ui.IconButton(Ui.Icon("\uE946", 13, Ui.Pal("Ink60")), "How this size is calculated", ShowSizePopover, 22);
        sizeInfoButton.CornerRadius = new CornerRadius(6);
        line.Children.Add(sizeInfoButton);
        return line;
    }

    private void ShowSizePopover()
    {
        if (sizeInfoButton is not { XamlRoot: not null } anchor || ExportOverlay.Visibility != Visibility.Visible)
        {
            return;
        }

        var style = new Style(typeof(FlyoutPresenter));
        // Solid: the acrylic takes the dimmed editor behind it and turns gray in the light appearance.
        style.Setters.Add(new Setter(Control.BackgroundProperty, Ui.Pal("SurfaceModal")));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(16)));
        style.Setters.Add(new Setter(Control.CornerRadiusProperty, new CornerRadius(10)));
        style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 420.0));
        style.Setters.Add(new Setter(FrameworkElement.MaxHeightProperty, 900.0));
        var flyout = new Flyout { Content = SizePopover(), Placement = FlyoutPlacementMode.Bottom, ShouldConstrainToRootBounds = false, FlyoutPresenterStyle = style };
        flyout.Closed += (_, _) =>
        {
            if (sizeFlyout == flyout)
            {
                sizeFlyout = null;
            }
        };
        sizeFlyout = flyout;
        flyout.ShowAt(anchor);
    }

    /// <summary>The settings were built again, so the popover's button is a new one: it opens there with the new numbers.</summary>
    private void ReopenSizePopover()
    {
        if (sizeFlyout is not { } open)
        {
            return;
        }

        open.AreOpenCloseAnimationsEnabled = false;
        open.Hide();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!closed)
            {
                ShowSizePopover();
            }
        });
    }

    private ExportSizePopover SizePopover()
    {
        var canvas = session.Document.Canvas;
        var ratio = canvas.AspectRatioMode switch
        {
            AspectRatioMode.Auto => Loc.T("Auto"),
            AspectRatioMode.Preset => Array.Find(AspectPresets, item => item.Preset == canvas.AspectRatioPreset).Ratio,
            _ => string.Create(CultureInfo.CurrentCulture, $"{canvas.CustomAspectRatio.Width:0.##}:{canvas.CustomAspectRatio.Height:0.##}")
        };
        return new ExportSizePopover(session.Document, exportSettings, SizeDetails(exportSettings), ratio, source.HasCamera, session.IsCameraOnly, CanUseHevcForSize() ? UseHevc : null);

        void UseHevc()
        {
            exportSettings.Mp4Codec = Mp4CodecOption.H265;
            // Shows where the codec changed.
            exportAdvancedOpen = true;
            ShowExportOverlay();
        }
    }

    /// <summary>
    /// Whether HEVC makes a larger video than H.264 at Original, on this PC. An encoder that was not tried at that size yet
    /// counts as no; the popover is built again with the answer.
    /// </summary>
    private bool CanUseHevcForSize()
    {
        var details = SizeDetails(exportSettings);
        if (details.Rule != ExportSizeRule.Limited || exportSettings.Format != ExportFormat.Mp4 || exportSettings.Mp4Codec == Mp4CodecOption.H265)
        {
            return false;
        }

        var hevc = CopySettings(Mp4CodecOption.H265);
        var (width, height) = SizeDetails(hevc).Output;
        if ((long)width * height <= (long)details.Output.Width * details.Output.Height)
        {
            return false;
        }

        if (HevcEncoder.Known(width, height, hevc.Fps) is { } known)
        {
            return known;
        }

        _ = Ask();
        return false;

        async Task Ask()
        {
            await HevcEncoder.IsAvailableAsync(width, height, hevc.Fps);
            if (!closed && sizeFlyout is { IsOpen: true } open)
            {
                open.Content = SizePopover();
            }
        }
    }
}
