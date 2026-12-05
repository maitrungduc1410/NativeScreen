using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using NativeScreen.Core;
using Windows.ApplicationModel.DataTransfer;

namespace NativeScreen.App;

/// <summary>
/// The header's AI Agents pill and its flyout: every agent the app knows, as wrapping chips; picking one shows the change to
/// its config file and adds the server in one click (spec/06 ADR-112, AIAgentsPopover.swift). File work runs off the UI thread.
/// </summary>
public sealed partial class EditorWindow
{
    private const double AgentsWidth = 480;

    /// <summary>Two four-point stars, the macOS "sparkles" symbol of the AI Agents tab; drawn so Windows 10 shows it too.</summary>
    private const string SparklesPath =
        "M7,0 C7.5,3.6 9.4,5.5 13,6 C9.4,6.5 7.5,8.4 7,12 C6.5,8.4 4.6,6.5 1,6 C4.6,5.5 6.5,3.6 7,0 Z "
        + "M13,9 C13.25,10.6 14.4,11.75 16,12 C14.4,12.25 13.25,13.4 13,15 C12.75,13.4 11.6,12.25 10,12 C11.6,11.75 12.75,10.6 13,9 Z";

    private static readonly Brush AgentGreen = Ui.Rgb(0.2, 0.78, 0.35);
    private static readonly Brush AgentRed = Ui.Rgb(1, 0.35, 0.35);
    private static readonly Brush AgentOrange = Ui.Rgb(1, 0.62, 0.04);
    private static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas");

    private static readonly Windows.UI.Color[] MonogramColors =
    [
        Ui.Hex("#5856D6"), Ui.Hex("#30B0C7"), Ui.Hex("#FF9500"), Ui.Hex("#FF2D55"),
        Ui.Hex("#007AFF"), Ui.Hex("#AF52DE"), Ui.Hex("#34C759"), Ui.Hex("#A2845E")
    ];

    private sealed record AgentRow(McpAgent Agent, bool IsPresent, object? IconSource, bool IsAdded);

    private readonly Border agentsBody = new() { Width = AgentsWidth, Padding = new Thickness(16) };
    private readonly Dictionary<string, ImageSource> agentIconCache = [];
    private Flyout? agentsFlyout;
    private Ellipse? agentsDot;
    private TextBlock? agentsStatus;
    private List<AgentRow> agentRows = [];

    /// <summary>Bumped on every open and page change, so a slow file read cannot draw over a newer page.</summary>
    private int agentsPage;

    private void SetUpAgentsButton()
    {
        var icon = new Grid { Width = 16, Height = 16 };
        icon.Children.Add(Ui.Shape(SparklesPath, 15, Ui.Pal("Ink88")));
        // An agent is connected right now.
        agentsDot = new Ellipse
        {
            Width = 6, Height = 6, Fill = AgentGreen, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -2, -3, 0), Visibility = Visibility.Collapsed
        };
        icon.Children.Add(agentsDot);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(icon);
        content.Children.Add(Ui.Text("AI Agents", 13, "Ink88"));
        AgentsButton.Content = content;
        Ui.Tip(AgentsButton, "Connect an AI agent");
        A11y.Name(AgentsButton, "AI Agents");

        var style = new Style(typeof(FlyoutPresenter));
        style.Setters.Add(new Setter(FlyoutPresenter.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(FlyoutPresenter.CornerRadiusProperty, new CornerRadius(10)));
        style.Setters.Add(new Setter(FlyoutPresenter.MaxWidthProperty, AgentsWidth + 40));
        agentsFlyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft, FlyoutPresenterStyle = style, Content = agentsBody };
        agentsFlyout.Opening += AgentsFlyoutOpening;
        AgentsButton.Flyout = agentsFlyout;
        McpServer.Shared.Changed += AgentsServerChanged;
        RefreshAgentsServer();
    }

    private void TearDownAgentsButton()
    {
        McpServer.Shared.Changed -= AgentsServerChanged;
        if (agentsFlyout is not null)
        {
            agentsFlyout.Opening -= AgentsFlyoutOpening;
        }
    }

    /// <summary>
    /// The flyout's keys go to the flyout: the editor's preview key handler runs first and would take Ctrl+C / Ctrl+A from a
    /// selection in the diff, and Space or Enter from a focused button.
    /// </summary>
    private bool AgentsFlyoutHasFocus(object? source)
    {
        if (agentsFlyout is not { IsOpen: true })
        {
            return false;
        }

        for (var element = source as DependencyObject; element is not null; element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
        {
            if (ReferenceEquals(element, agentsBody))
            {
                return true;
            }
        }

        return false;
    }

    private void AgentsServerChanged() => DispatcherQueue.TryEnqueue(RefreshAgentsServer);

    private void RefreshAgentsServer()
    {
        if (closed || agentsDot is null)
        {
            return;
        }

        agentsDot.Visibility = AppSettings.Shared.AiAgentsEnabled && McpServer.Shared.ConnectedClients.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (agentsStatus is not null)
        {
            agentsStatus.Text = AgentsStatusText();
        }
    }

    private static string AgentsStatusText()
    {
        var server = McpServer.Shared;
        return !AppSettings.Shared.AiAgentsEnabled ? Loc.T("Adding an agent also turns on AI agent access.") ?? ""
            : server.LastError is { } error ? error
            : server.ConnectedClients.Count == 0 ? Loc.T("Waiting for an agent to connect") ?? ""
            : Loc.F("Connected: %@", string.Join(", ", server.ConnectedClients));
    }

    private void AgentsFlyoutOpening(object? sender, object e) => _ = ShowAgentList();

    // MARK: List

    private async Task ShowAgentList()
    {
        var page = ++agentsPage;
        var rows = await Task.Run(() =>
        {
            var apps = McpAgent.InstalledApps.Read();
            var built = McpAgent.All.Select(agent =>
            {
                bool added;
                try
                {
                    added = McpAgentInstaller.Plan(agent).State == McpConfigState.AlreadyAdded;
                }
                catch (McpAgentInstallException)
                {
                    added = false;
                }

                return new AgentRow(agent, agent.IsPresent(apps), apps.Find(agent), added);
            }).ToList();
            // Agents found on this PC first, keeping the catalog order within each group.
            return built.Where(row => row.IsPresent).Concat(built.Where(row => !row.IsPresent)).ToList();
        });
        if (page != agentsPage || closed)
        {
            return;
        }

        agentRows = rows;
        var panel = new StackPanel { Spacing = 12 };
        var header = new StackPanel { Spacing = 4 };
        header.Children.Add(AgentsTitle(Loc.T("Connect an AI agent") ?? ""));
        header.Children.Add(Ui.Text("Let an agent on this PC record, edit and export your projects.", 12, "Ink60"));
        panel.Children.Add(header);

        var chips = new WordWrapPanel { Gap = 8 };
        foreach (var row in rows)
        {
            chips.Children.Add(AgentChip(row));
        }

        panel.Children.Add(chips);
        panel.Children.Add(new Border { Height = 1, Background = Ui.Pal("Ink10") });

        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        agentsStatus = new TextBlock
        {
            Text = AgentsStatusText(), FontSize = 11.5, Foreground = Ui.Pal("Ink60"), TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            VerticalAlignment = VerticalAlignment.Center
        };
        footer.Children.Add(agentsStatus);
        var settings = new HyperlinkButton { Content = Loc.T("Open Settings"), FontSize = 11.5, Padding = new Thickness(4, 2, 4, 2), VerticalAlignment = VerticalAlignment.Center };
        settings.Click += (_, _) =>
        {
            agentsFlyout?.Hide();
            new SettingsWindow("AI Agents").Activate();
        };
        Grid.SetColumn(settings, 1);
        footer.Children.Add(settings);
        panel.Children.Add(footer);
        agentsBody.Child = panel;
    }

    private Button AgentChip(AgentRow row)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        content.Children.Add(AgentIcon(row.Agent.Name, row.IconSource, 20));
        content.Children.Add(new TextBlock
        {
            Text = row.Agent.Name, FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = Ui.Pal("Ink95"), Opacity = row.IsPresent ? 1 : 0.6,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (row.IsAdded)
        {
            content.Children.Add(Ui.Icon("", 12, AgentGreen));
        }

        var chip = new Button
        {
            // The icon button style is a fixed 36 wide; a chip sizes to its name.
            Style = Ui.StyleOf("NsIconButton"), Content = content, Width = double.NaN, Height = 32, Padding = new Thickness(6, 0, 10, 0),
            CornerRadius = new CornerRadius(8), Background = Ui.Pal("Ink04"), BorderBrush = Ui.Pal("Ink10"), BorderThickness = new Thickness(1)
        };
        if (!row.IsPresent)
        {
            Ui.Tip(chip, "Not found on this PC");
        }

        AutomationProperties.SetName(chip, row.Agent.Name);
        AutomationProperties.SetHelpText(chip, row.IsAdded ? Loc.T("Added") : row.IsPresent ? "" : Loc.T("Not found on this PC"));
        chip.Click += (_, _) => _ = ShowAgentDetail(row.Agent);
        return chip;
    }

    // MARK: Detail

    private async Task ShowAgentDetail(McpAgent agent, string? error = null, bool added = false)
    {
        var page = ++agentsPage;
        McpAgentPlan? plan = null;
        try
        {
            plan = await Task.Run(() => McpAgentInstaller.Plan(agent));
        }
        catch (McpAgentInstallException exception)
        {
            error ??= exception.Message;
        }

        if (page != agentsPage || closed)
        {
            return;
        }

        var row = agentRows.FirstOrDefault(item => item.Agent.Id == agent.Id);
        var panel = new StackPanel { Spacing = 12 };

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        header.Children.Add(AgentIcon(agent.Name, row?.IconSource, 28));
        var titles = new StackPanel { Spacing = 2, Width = AgentsWidth - 32 - 38 };
        titles.Children.Add(AgentsTitle(Loc.F("Add Native Screen to %@", agent.Name)));
        var path = plan?.Path ?? agent.ConfigPath();
        // Selectable, so the path can be copied; Ctrl+C in the flyout copies the selection, not the editor's frame.
        titles.Children.Add(new TextBlock
        {
            Text = Loc.F(plan is { FileExists: false } ? "Native Screen will create %@ with this." : "Native Screen will add this to %@.", path),
            FontSize = 11.5, Foreground = Ui.Pal("Ink60"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
        });
        header.Children.Add(titles);
        panel.Children.Add(header);

        if (plan is { Diff.Count: > 0 })
        {
            panel.Children.Add(DiffView(plan));
        }

        var done = added || plan?.State == McpConfigState.AlreadyAdded;
        var canWrite = agent.CanWrite;
        string? note = error
            ?? (added ? Loc.F(agent.RestartApp ? "Added. Quit and reopen %@ to use Native Screen." : "Added. Start a new session in %@ to use Native Screen.", agent.Name)
            : plan?.State == McpConfigState.AlreadyAdded ? Loc.F("Native Screen is already in %@.", agent.Name)
            : !canWrite ? Loc.T("The Microsoft Store version cannot change this file. Copy the entry and paste it into the file yourself.")
            : plan?.State == McpConfigState.Update ? Loc.T("Native Screen is in this file with another path. Updating points it at this copy of the app.")
            : null);
        if (note is not null)
        {
            var row2 = new Grid { ColumnSpacing = 6 };
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition());
            var glyph = error is not null ? Ui.Icon("", 12, AgentOrange) : done ? Ui.Icon("", 12, AgentGreen) : Ui.Icon("", 12, Ui.Pal("Ink60"));
            glyph.VerticalAlignment = VerticalAlignment.Top;
            glyph.Margin = new Thickness(0, 2, 0, 0);
            row2.Children.Add(glyph);
            var text = new TextBlock { Text = note, FontSize = 12, Foreground = Ui.Pal(error is not null ? "Ink95" : "Ink60"), TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(text, 1);
            row2.Children.Add(text);
            panel.Children.Add(row2);
        }

        var buttons = new Grid();
        var back = new Button { Style = Ui.StyleOf("NsOptionButton"), Height = 32, Padding = new Thickness(10, 0, 14, 0) };
        var backContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        backContent.Children.Add(Ui.Icon("", 11));
        backContent.Children.Add(new TextBlock { Text = Loc.T("Back"), VerticalAlignment = VerticalAlignment.Center });
        back.Content = backContent;
        AutomationProperties.SetName(back, Loc.T("Back"));
        back.Click += (_, _) => _ = ShowAgentList();
        buttons.Children.Add(back);

        Button? primary = null;
        if (done)
        {
            primary = new Button { Style = Ui.StyleOf("NsOptionButton"), Content = Loc.T("Done"), Height = 32, Padding = new Thickness(16, 0, 16, 0) };
            primary.Click += (_, _) => _ = ShowAgentList();
        }
        else if (plan is not null && canWrite)
        {
            var title = Loc.F(plan.State == McpConfigState.Update ? "Update %@" : "Add to %@", agent.ConfigFileName);
            primary = new Button { Style = Ui.StyleOf("NsPrimaryButton"), Content = title, Height = 32, Padding = new Thickness(16, 0, 16, 0), CornerRadius = new CornerRadius(8) };
            primary.Click += (_, _) => _ = AddAgent(plan);
        }

        if (primary is not null)
        {
            primary.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Children.Add(primary);
        }

        panel.Children.Add(buttons);
        agentsBody.Child = panel;
        (primary ?? back).Focus(FocusState.Programmatic);
    }

    private async Task AddAgent(McpAgentPlan plan)
    {
        string? error = null;
        try
        {
            await Task.Run(() => McpAgentInstaller.Apply(plan));
        }
        catch (McpAgentInstallException exception)
        {
            error = exception.Message;
        }

        if (closed)
        {
            return;
        }

        if (error is null)
        {
            CrashLog.Note($"agent added: {plan.Agent.Id}");
            McpServer.Shared.ApplySetting();
            RefreshAgentsServer();
        }

        await ShowAgentDetail(plan.Agent, error, added: error is null);
    }

    // MARK: Pieces

    private static TextBlock AgentsTitle(string text)
    {
        var title = new TextBlock { Text = text, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Pal("Ink95"), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        return title;
    }

    /// <summary>The agent's app icon, or a letter on a colored square when its app is not on this PC (no third-party artwork ships with the app).</summary>
    private FrameworkElement AgentIcon(string name, object? source, double size)
    {
        var host = new Grid { Width = size, Height = size };
        A11y.Decorative(host);
        var monogram = new Border
        {
            Width = size * 0.84, Height = size * 0.84, CornerRadius = new CornerRadius(size * 0.2),
            Background = new SolidColorBrush(MonogramColors[name.Sum(c => c) % MonogramColors.Length]),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = name[..1].ToUpperInvariant(), FontSize = size * 0.46, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        host.Children.Add(monogram);
        if (source is not null)
        {
            _ = LoadAgentIcon(host, monogram, source, size);
        }

        return host;
    }

    private async Task LoadAgentIcon(Grid host, Border monogram, object source, double size)
    {
        var key = source.ToString() ?? "";
        if (!agentIconCache.TryGetValue(key, out var image))
        {
            try
            {
                if (source is Uri logo)
                {
                    image = new BitmapImage(logo);
                }
                else if (source is string file)
                {
                    var storage = await Windows.Storage.StorageFile.GetFileFromPathAsync(file);
                    using var thumbnail = await storage.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.SingleItem, 48);
                    var bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(thumbnail);
                    image = bitmap;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                image = null;
            }

            if (image is null)
            {
                return;
            }

            agentIconCache[key] = image;
        }

        if (image is null)
        {
            return;
        }

        monogram.Visibility = Visibility.Collapsed;
        host.Children.Add(new Image { Source = image, Width = size, Height = size, Stretch = Stretch.Uniform });
    }

    /// <summary>
    /// The diff as one selectable text, so lines can be selected across and copied (Ctrl+C or the context menu). The
    /// <c>+</c>/<c>−</c> markers and the line colors are drawn beside and behind the text, so a copy holds only the file's
    /// own lines. The corner button copies the server entry on its own, as a whole file would hold it.
    /// </summary>
    private UIElement DiffView(McpAgentPlan plan)
    {
        const double inset = 6;
        const double gutter = 22;
        var text = new RichTextBlock
        {
            FontFamily = MonoFont, FontSize = 11, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
            Margin = new Thickness(gutter, inset, 10, inset), Foreground = Ui.Pal("Ink60")
        };
        AutomationProperties.SetName(text, Loc.T("Changes to the file"));
        var kinds = new List<(Paragraph Paragraph, McpDiffLine.Kind Kind)>();
        foreach (var line in plan.Diff)
        {
            var paragraph = new Paragraph
            {
                Foreground = line.LineKind switch
                {
                    McpDiffLine.Kind.Added => AgentGreen,
                    McpDiffLine.Kind.Removed => AgentRed,
                    McpDiffLine.Kind.Gap => Ui.Pal("Ink45"),
                    _ => Ui.Pal("Ink60")
                }
            };
            // An empty paragraph takes no height, so a blank line gets a space to keep its row.
            paragraph.Inlines.Add(new Run { Text = line.LineKind == McpDiffLine.Kind.Gap ? "⋯" : line.Text.Length == 0 ? " " : line.Text });
            text.Blocks.Add(paragraph);
            kinds.Add((paragraph, line.LineKind));
        }

        var bands = new Canvas { IsHitTestVisible = false };
        var content = new Grid();
        content.Children.Add(bands);
        content.Children.Add(text);
        double? firstChangeTop = null;
        void DrawBands()
        {
            bands.Children.Clear();
            firstChangeTop = null;
            foreach (var (paragraph, kind) in kinds)
            {
                if (kind is not (McpDiffLine.Kind.Added or McpDiffLine.Kind.Removed))
                {
                    continue;
                }

                var top = paragraph.ContentStart.GetCharacterRect(LogicalDirection.Forward).Top;
                firstChangeTop ??= top;
                var bottom = paragraph.ContentEnd.GetCharacterRect(LogicalDirection.Backward).Bottom;
                var height = Math.Max(bottom - top, text.FontSize * 1.33);
                var color = kind == McpDiffLine.Kind.Added ? Ui.Rgb(0.2, 0.78, 0.35, 0.12) : Ui.Rgb(1, 0.35, 0.35, 0.12);
                var band = new Rectangle { Width = Math.Max(0, content.ActualWidth), Height = height, Fill = color };
                Canvas.SetTop(band, top + inset);
                bands.Children.Add(band);
                var marker = new TextBlock
                {
                    Text = kind == McpDiffLine.Kind.Added ? "+" : "−", FontFamily = MonoFont, FontSize = 11,
                    Foreground = kind == McpDiffLine.Kind.Added ? AgentGreen : AgentRed
                };
                Canvas.SetLeft(marker, 10);
                Canvas.SetTop(marker, top + inset);
                bands.Children.Add(marker);
            }
        }

        var scroll = new ScrollViewer
        {
            Content = content, MaxHeight = 280, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        // Character positions are known only after layout; the bands follow every resize. The first layout also scrolls to
        // the change: a context line can be very long (a token in a config wraps over many rows) and fill the whole view.
        var scrolledToChange = false;
        text.SizeChanged += (_, _) =>
        {
            DrawBands();
            if (scrolledToChange || firstChangeTop is not { } changeTop)
            {
                return;
            }

            scrolledToChange = true;
            var offset = Math.Max(0, changeTop + inset - 3 * text.FontSize * 1.33);
            DispatcherQueue.TryEnqueue(() => scroll.ChangeView(null, offset, null, true));
        };
        var frame = new Grid();
        frame.Children.Add(new Border
        {
            Background = Ui.Pal("Ink04"), BorderBrush = Ui.Pal("Ink07"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = scroll
        });

        var icon = Ui.Icon("", 12);
        var copy = Ui.IconButton(icon, "Click to copy", static () => { }, 26);
        copy.CornerRadius = new CornerRadius(6);
        copy.Padding = new Thickness(0);
        copy.Background = Ui.Pal("SurfacePanel");
        copy.HorizontalAlignment = HorizontalAlignment.Right;
        copy.VerticalAlignment = VerticalAlignment.Top;
        copy.Margin = new Thickness(6);
        Microsoft.UI.Dispatching.DispatcherQueueTimer? reset = null;
        copy.Click += (_, _) =>
        {
            var package = new DataPackage();
            package.SetText(plan.Snippet);
            Clipboard.SetContent(package);
            icon.Glyph = "";
            icon.Foreground = AgentGreen;
            Ui.Tip(copy, "Copied");
            A11y.Announce(copy, Loc.T("Copied") ?? "");
            reset?.Stop();
            reset = DispatcherQueue.CreateTimer();
            reset.Interval = TimeSpan.FromSeconds(2);
            reset.IsRepeating = false;
            reset.Tick += (_, _) =>
            {
                icon.Glyph = "";
                icon.ClearValue(IconElement.ForegroundProperty);
                Ui.Tip(copy, "Click to copy");
            };
            reset.Start();
        };
        frame.Children.Add(copy);
        return frame;
    }
}
