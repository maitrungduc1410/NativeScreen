using System.Diagnostics;
using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using NativeScreen.Core;
using NativeScreen.Media;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using Vortice.WIC;
using AlphaMode = Vortice.DCommon.AlphaMode;
using D2DPixelFormat = Vortice.DCommon.PixelFormat;
using PixelRect = NativeScreen.Media.PixelRect;

namespace NativeScreen.App;

/// <summary>
/// The picker over the whole desktop, like WindowAndAreaPickerOverlayView on macOS: dims everything, follows the window or
/// display under the pointer, and carries the Start button itself. A per-pixel-alpha Win32 window drawn with Direct2D, because
/// WinUI has no transparent windows. Runs on the UI thread, whose loop already pumps Win32 messages.
/// </summary>
internal sealed class TargetOverlay : IDisposable
{
    private const uint WsPopup = 0x80000000;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WmKeyDown = 0x0100;
    private const uint WmMouseMove = 0x0200;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmTimer = 0x0113;
    private const nuint AnimationTimer = 1;
    private const uint AnimationIntervalMs = 8;
    private const int VkEscape = 0x1B;
    private const int SwShowNoActivate = 4;
    private const int IdcArrow = 32512;
    private const uint TpmReturnCommand = 0x0100;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const int MinimumAreaSize = 64;
    private const int HandleHitSize = 16;

    private static readonly (string Label, int Width, int Height)[] WindowSizes =
    [
        ("16:9 HD (1280 × 720)", 1280, 720),
        ("16:9 HD+ (1600 × 900)", 1600, 900),
        ("16:9 Full HD (1920 × 1080)", 1920, 1080),
        ("16:10 (1440 × 900)", 1440, 900),
        ("1:1 Square (1080 × 1080)", 1080, 1080),
        ("9:16 Vertical (608 × 1080)", 608, 1080)
    ];

    private static readonly Color4 Dim = new(0, 0, 0, 0.22f);
    private static readonly Color4 Accent = new(0.36f, 0.22f, 0.98f, 1);
    private static readonly Color4 AccentBorder = new(0.44f, 0.30f, 1, 0.95f);
    private static readonly Color4 CardFill = new(0.12f, 0.12f, 0.15f, 0.94f);
    private static readonly Color4 CardBorder = new(1, 1, 1, 0.18f);
    private static readonly Color4 White = new(1, 1, 1, 1);
    private static readonly Color4 StartFill = new(0x5E / 255f, 0x49 / 255f, 0xED / 255f, 1);

    /// <summary>Dark navy shadow that keeps white text readable on light windows.</summary>
    private static readonly Color4 TextShadow = new(0, 0, 0.2f, 0.55f);

    private const float IconPoints = 84;

    /// <summary>The record glyph at a 16 pt font is a ring about 15.5 pt across.</summary>
    private const float RecordGlyphPoints = 15.5f;
    private const uint SwayIntervalMs = 16;

    // The highlight moves to the next window on the spring the macOS picker uses (response 0.20 s, damping 0.86, mass 1).
    private static readonly float SpringStiffness = (float)Math.Pow(2 * Math.PI / 0.20, 2);
    private static readonly float SpringDamping = (float)(4 * Math.PI * 0.86 / 0.20);

    private static readonly nint ClassAtom;
    private static readonly WndProc ClassProc = StaticProc;
    private static readonly Dictionary<nint, TargetOverlay> Instances = [];

    private readonly CaptureTargetMode mode;
    private readonly Action<CaptureTarget> start;
    private readonly Action cancelled;
    private readonly PixelRect screen;
    private nint hwnd;
    private readonly IOverlaySurface surface;
    private readonly IDWriteFactory write;
    private readonly IWICImagingFactory imaging = new();
    private readonly List<(RectangleF Rect, Action Click)> buttons = [];
    private IReadOnlyList<CaptureWindow> windows;
    private CaptureWindow? hovered;
    private System.Numerics.Vector4? shown;
    private System.Numerics.Vector4 velocity;
    private long lastStep;
    private bool animating;
    private static readonly string? StatsFile = Environment.GetEnvironmentVariable("NS_PICKER_STATS");
    private readonly List<double> frameMs = [];
    private long animationStart;
    private CaptureDisplay display;
    private PixelRect area;
    private (int X, int Y)? pressed;
    private PixelRect pressedArea;
    private int resizeX;
    private int resizeY;
    private ID2D1Bitmap? icon;
    private string? iconPath;
    private bool disposed;
    private readonly long openedAt = Stopwatch.GetTimestamp();
    private readonly bool reduceMotion = A11y.ReduceMotion;
    private uint timerInterval;

    static TargetOverlay()
    {
        var name = Marshal.StringToHGlobalUni("NativeScreenTargetOverlay");
        var cls = new WndClass
        {
            Size = (uint)Marshal.SizeOf<WndClass>(),
            Proc = Marshal.GetFunctionPointerForDelegate(ClassProc),
            Instance = GetModuleHandleW(null),
            Cursor = LoadCursorW(0, IdcArrow),
            ClassName = name
        };
        ClassAtom = RegisterClassExW(ref cls);
    }

    public TargetOverlay(CaptureTargetMode mode, CaptureDisplay initialDisplay, Action<CaptureTarget> start, Action cancelled, nint recordingBar = 0)
    {
        this.mode = mode;
        this.start = start;
        this.cancelled = cancelled;
        display = initialDisplay;
        screen = CaptureTargets.VirtualScreen();
        // The recording bar is not a target. It is only left out of capture while recording, so it is removed here; without
        // this, a pick opened from its Window button started on the bar itself, since the pointer was still on it.
        windows = mode == CaptureTargetMode.Window ? CaptureTargets.WindowsFrontToBack().Where(window => window.Handle != recordingBar).ToList() : [];
        var width = Math.Min((int)(1280 * display.Scale), (int)(display.Bounds.Width * 0.7));
        var height = Math.Min((int)(720 * display.Scale), (int)(display.Bounds.Height * 0.7));
        area = new PixelRect(display.Bounds.X + (display.Bounds.Width - width) / 2, display.Bounds.Y + (display.Bounds.Height - height) / 2, width, height);

        // DirectComposition when it works, so the highlight can animate; a layered window otherwise (spec/06 ADR-101).
        IOverlaySurface? chosen = null;
        if (CompositionSurface.TryCreate(screen.Width, screen.Height) is { } composition)
        {
            hwnd = CreateWindowExW(CompositionSurface.WindowExStyle | WsExTopmost | WsExToolWindow, ClassAtom, null, WsPopup, screen.X, screen.Y, screen.Width, screen.Height, 0, 0, GetModuleHandleW(null), 0);
            if (composition.Attach(hwnd))
            {
                chosen = composition;
            }
            else
            {
                composition.Dispose();
                DestroyWindow(hwnd);
            }
        }

        if (chosen is null)
        {
            hwnd = CreateWindowExW(WsExLayered | WsExTopmost | WsExToolWindow, ClassAtom, null, WsPopup, screen.X, screen.Y, screen.Width, screen.Height, 0, 0, GetModuleHandleW(null), 0);
            chosen = new LayeredSurface(screen.Width, screen.Height);
        }

        surface = chosen;
        Instances[hwnd] = this;
        // Nothing is being recorded while picking, so a screenshot may show the picker. It is closed before the countdown and
        // before the capture starts, so it never reaches a recording (spec/06 ADR-36).
        CaptureTargets.SetExcludedFromCapture(hwnd, false);
        write = DWrite.DWriteCreateFactory<IDWriteFactory>();
        target.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;

        GetCursorPos(out var cursor);
        UpdateHover(cursor.X, cursor.Y);
        Retarget(animate: false);
        Present();
        ShowWindow(hwnd, SwShowNoActivate);
        SetForegroundWindow(hwnd);
        SetFocus(hwnd);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        KillTimer(hwnd, AnimationTimer);
        Instances.Remove(hwnd);
        DestroyWindow(hwnd);
        icon?.Dispose();
        surface.Dispose();
        write.Dispose();
        imaging.Dispose();
    }

    private ID2D1RenderTarget target => surface.Target;

    /// <summary>Clicking the mode again, or anything else that ends picking without a choice.</summary>
    public void Cancel() => Dispose();

    private static nint StaticProc(nint window, uint message, nint wParam, nint lParam)
    {
        if (Instances.TryGetValue(window, out var overlay) && overlay.Handle(message, wParam, lParam))
        {
            return 0;
        }

        return DefWindowProcW(window, message, wParam, lParam);
    }

    private bool Handle(uint message, nint wParam, nint lParam)
    {
        var x = (short)(lParam & 0xFFFF) + screen.X;
        var y = (short)((lParam >> 16) & 0xFFFF) + screen.Y;
        switch (message)
        {
            case WmKeyDown when wParam == VkEscape:
                Dispose();
                cancelled();
                return true;
            case WmMouseMove:
                Moved(x, y);
                return true;
            case WmTimer when wParam == (nint)AnimationTimer:
            {
                var moving = animating;
                if (moving)
                {
                    StepAnimation();
                }

                var started = Stopwatch.GetTimestamp();
                Present();
                if (moving)
                {
                    frameMs.Add((Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency);
                }

                return true;
            }
            case WmLButtonDown:
                Pressed(x, y);
                return true;
            case WmLButtonUp:
                pressed = null;
                ReleaseCapture();
                return true;
            default:
                return false;
        }
    }

    private void Moved(int x, int y)
    {
        if (pressed is { } origin)
        {
            var dx = x - origin.X;
            var dy = y - origin.Y;
            var left = pressedArea.X + (resizeX < 0 ? dx : resizeX == 0 ? dx : 0);
            var top = pressedArea.Y + (resizeY < 0 ? dy : resizeY == 0 ? dy : 0);
            var width = pressedArea.Width + (resizeX > 0 ? dx : resizeX < 0 ? -dx : 0);
            var height = pressedArea.Height + (resizeY > 0 ? dy : resizeY < 0 ? -dy : 0);
            if (resizeX == 0 && resizeY == 0)
            {
                left = Math.Clamp(left, display.Bounds.X, display.Bounds.X + display.Bounds.Width - width);
                top = Math.Clamp(top, display.Bounds.Y, display.Bounds.Y + display.Bounds.Height - height);
            }

            area = new PixelRect(left, top, Math.Max(MinimumAreaSize, width), Math.Max(MinimumAreaSize, height));
            Present();
            return;
        }

        if (UpdateHover(x, y))
        {
            Retarget(animate: true);
            Present();
        }
    }

    private System.Numerics.Vector4? Wanted => hovered is { } window ? new(window.Bounds.X - screen.X, window.Bounds.Y - screen.Y, window.Bounds.Width, window.Bounds.Height) : null;

    /// <summary>Starts the highlight moving to the hovered window. From nothing, or to nothing, it appears or goes at once.</summary>
    private void Retarget(bool animate)
    {
        if (mode != CaptureTargetMode.Window)
        {
            return;
        }

        if (!animate || shown is null || Wanted is null)
        {
            shown = Wanted;
            velocity = default;
            StopAnimation();
            return;
        }

        if (!animating)
        {
            animating = true;
            lastStep = Stopwatch.GetTimestamp();
            animationStart = lastStep;
            frameMs.Clear();
            UpdateTimer();
        }
    }

    private void StopAnimation()
    {
        if (animating)
        {
            animating = false;
            UpdateTimer();
            WriteStats();
        }
    }

    /// <summary>
    /// The app icon rocks while a window is picked, except with animations off in Windows and on the layered fallback, where a
    /// full-screen frame costs 18 to 50 ms (spec/06 ADR-101).
    /// </summary>
    private bool Sways => mode == CaptureTargetMode.Window && hovered is not null && icon is not null && !reduceMotion && surface is CompositionSurface;

    /// <summary>One timer: fast while the highlight moves, at 60 Hz while only the icon rocks, off otherwise.</summary>
    private void UpdateTimer()
    {
        var wanted = animating ? AnimationIntervalMs : Sways ? SwayIntervalMs : 0;
        if (wanted == timerInterval || disposed)
        {
            return;
        }

        timerInterval = wanted;
        if (wanted == 0)
        {
            KillTimer(hwnd, AnimationTimer);
        }
        else
        {
            SetTimer(hwnd, AnimationTimer, wanted, 0);
        }
    }

    /// <summary>NS_PICKER_STATS=<file>: one line per move of the highlight, with its frames and the time each took to draw.</summary>
    private void WriteStats()
    {
        if (StatsFile is null || frameMs.Count == 0)
        {
            return;
        }

        var kind = surface is CompositionSurface ? "composition" : "layered";

        var total = (Stopwatch.GetTimestamp() - animationStart) * 1000.0 / Stopwatch.Frequency;
        File.AppendAllText(StatsFile, $"{kind}: move {total:F0} ms, {frameMs.Count} frames ({frameMs.Count * 1000 / Math.Max(1, total):F0} fps), draw avg {frameMs.Average():F1} ms max {frameMs.Max():F1} ms{Environment.NewLine}");
    }

    /// <summary>Advances the spring by the time since the last frame, in 1 ms steps so a late frame stays stable.</summary>
    private void StepAnimation()
    {
        if (shown is not { } position || Wanted is not { } goal)
        {
            StopAnimation();
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var elapsed = Math.Min(0.1, (now - lastStep) / (double)Stopwatch.Frequency);
        lastStep = now;
        for (var left = elapsed; left > 0; left -= 0.001)
        {
            var dt = (float)Math.Min(0.001, left);
            var acceleration = SpringStiffness * (goal - position) - SpringDamping * velocity;
            velocity += acceleration * dt;
            position += velocity * dt;
        }

        var distance = goal - position;
        if (Math.Max(Math.Max(Math.Abs(distance.X), Math.Abs(distance.Y)), Math.Max(Math.Abs(distance.Z), Math.Abs(distance.W))) < 0.5f && velocity.Length() < 5)
        {
            position = goal;
            velocity = default;
            StopAnimation();
        }

        shown = position;
    }

    private bool UpdateHover(int x, int y)
    {
        var changed = false;
        if (mode == CaptureTargetMode.Window)
        {
            var next = windows.FirstOrDefault(window => window.Bounds.Contains(x, y));
            changed = next?.Handle != hovered?.Handle;
            hovered = next;
        }

        if (mode != CaptureTargetMode.Area)
        {
            var next = hovered is { } window ? CaptureTargets.DisplayOf(window.Bounds) : CaptureTargets.DisplayAt(x, y);
            changed |= next.Handle != display.Handle;
            display = next;
        }

        return changed;
    }

    private void Pressed(int x, int y)
    {
        foreach (var (rect, click) in buttons)
        {
            if (rect.Contains(x, y))
            {
                click();
                return;
            }
        }

        if (mode != CaptureTargetMode.Area || !area.Contains(x, y) && !NearCorner(x, y))
        {
            return;
        }

        resizeX = Math.Abs(x - area.X) < HandleHitSize ? -1 : Math.Abs(x - area.X - area.Width) < HandleHitSize ? 1 : 0;
        resizeY = Math.Abs(y - area.Y) < HandleHitSize ? -1 : Math.Abs(y - area.Y - area.Height) < HandleHitSize ? 1 : 0;
        if (resizeX == 0 || resizeY == 0)
        {
            resizeX = 0;
            resizeY = 0;
        }

        pressed = (x, y);
        pressedArea = area;
        SetCapture(hwnd);
    }

    private bool NearCorner(int x, int y) =>
        (Math.Abs(x - area.X) < HandleHitSize || Math.Abs(x - area.X - area.Width) < HandleHitSize)
        && (Math.Abs(y - area.Y) < HandleHitSize || Math.Abs(y - area.Y - area.Height) < HandleHitSize);

    private void Finish(CaptureTarget chosen)
    {
        Dispose();
        start(chosen);
    }

    private void Present()
    {
        buttons.Clear();
        surface.Begin();
        target.Clear(Dim);
        switch (mode)
        {
            case CaptureTargetMode.Window:
                DrawWindowMode();
                break;
            case CaptureTargetMode.Area:
                DrawAreaMode();
                break;
            default:
                DrawDisplayMode();
                break;
        }

        surface.Show(hwnd, screen.X, screen.Y);
        // A new window or icon may start or stop the rocking.
        UpdateTimer();
    }

    private float S => (float)display.Scale;

    private RectangleF Local(PixelRect rect) => new(rect.X - screen.X, rect.Y - screen.Y, rect.Width, rect.Height);

    private void DrawWindowMode()
    {
        if (hovered is not { } window)
        {
            DrawHint(Loc.T("Move the pointer over a window"));
            return;
        }

        var radius = (Environment.OSVersion.Version.Build >= 22000 && !window.IsMaximized ? 8 : 0) * S;
        var rect = shown is { } moving ? new RectangleF(moving.X, moving.Y, moving.Z, moving.W) : Local(window.Bounds);
        Fill(rect, radius, new Color4(0.36f, 0.22f, 0.98f, 0.24f));
        Stroke(rect, radius, AccentBorder, 2.5f * S);

        // No card: the purple highlight is the backdrop, and white text gets a soft navy shadow (spec/04 §2.2).
        var loaded = IconFor(window);
        using var title = Text(window.AppName, 27, FontWeight.Bold, Math.Max(1, rect.Width - 48 * S));
        // Plain digits: no thousands separator.
        using var sizeLayout = Text($"{window.Bounds.Width} × {window.Bounds.Height}", 12, FontWeight.Regular);
        using var resizeLayout = Text(Loc.T("Resize"), 12, FontWeight.Regular);
        using var startLayout = Text(Loc.T("Start recording"), 13, FontWeight.Regular);
        var iconSize = IconPoints * S;
        var resize = new SizeF(resizeLayout.Metrics.Width + 16 * S, resizeLayout.Metrics.Height + 6 * S);
        var rowHeight = Math.Max(sizeLayout.Metrics.Height, resize.Height);
        var row = sizeLayout.Metrics.Width + 6 * S + resize.Width;
        var height = (loaded is null ? 0 : iconSize + 6 * S) + title.Metrics.Height + 4 * S + rowHeight + 16 * S + StartButtonHeight(startLayout);
        var middle = rect.X + rect.Width / 2;
        var y = rect.Y + (rect.Height - height) / 2;
        if (loaded is not null)
        {
            // Rocks 4° each way about its bottom edge, once every 2.4 s, unless animations are off in Windows.
            var angle = Sways ? Math.Sin(Stopwatch.GetElapsedTime(openedAt).TotalSeconds * 2 * Math.PI / 2.4) * 4 : 0;
            var turn = Matrix3x2.CreateRotation((float)(angle * Math.PI / 180), new Vector2(middle, y + iconSize));
            var iconRect = new Rect(middle - iconSize / 2, y, iconSize, iconSize);
            Shadowed(6, 2, TextShadow, () =>
            {
                target.Transform = turn;
                target.DrawBitmap(loaded, iconRect, 1, Vortice.Direct2D1.BitmapInterpolationMode.Linear, new Rect(0, 0, loaded.Size.Width, loaded.Size.Height));
                target.Transform = Matrix3x2.Identity;
            });
            y += iconSize + 6 * S;
        }

        Shadowed(4, 1, TextShadow, () => DrawText(title, middle - title.Metrics.Width / 2, y, White));
        y += title.Metrics.Height + 4 * S;
        var rowLeft = middle - row / 2;
        Shadowed(3, 1, TextShadow, () => DrawText(sizeLayout, rowLeft, y + (rowHeight - sizeLayout.Metrics.Height) / 2, White));
        var pill = new RectangleF(rowLeft + sizeLayout.Metrics.Width + 6 * S, y + (rowHeight - resize.Height) / 2, resize.Width, resize.Height);
        Fill(pill, 5 * S, new Color4(1, 1, 1, 0.14f));
        DrawText(resizeLayout, pill.X + 8 * S, pill.Y + 3 * S, White);
        AddButton(pill, () => ShowResizeMenu(window));
        y += rowHeight + 16 * S;
        var targetWindow = window;
        DrawStartButton(middle, y, startLayout, () =>
        {
            CaptureTargets.BringToFront(targetWindow.Handle);
            var fresh = CaptureTargets.WindowInfo(targetWindow.Handle) ?? targetWindow;
            Finish(new CaptureTarget(CaptureTargetMode.Window, display, fresh, fresh.Bounds));
        });
    }

    private void DrawDisplayMode()
    {
        var bounds = Local(display.Bounds);
        var inset = new RectangleF(bounds.X + 8 * S, bounds.Y + 8 * S, bounds.Width - 16 * S, bounds.Height - 16 * S);
        Fill(inset, 14 * S, new Color4(0.36f, 0.22f, 0.98f, 0.10f));
        Stroke(inset, 14 * S, new Color4(0.44f, 0.30f, 1, 1), 4 * S);
        using var title = Text(display.IsPrimary ? Loc.T("Primary display") : Loc.F("Display %lld", display.Id), 20, FontWeight.Bold);
        using var detail = Text(Loc.F("%lld × %lld • Press ESC to cancel", display.Bounds.Width, display.Bounds.Height), 13, FontWeight.Regular);
        using var startLayout = Text(Loc.T("Record This Display"), 13, FontWeight.Regular);
        var padding = 24 * S;
        var startWidth = StartButtonWidth(startLayout);
        var contentWidth = Math.Max(Math.Max(title.Metrics.Width, detail.Metrics.Width), startWidth);
        var height = padding * 2 + title.Metrics.Height + 12 * S + detail.Metrics.Height + 16 * S + StartButtonHeight(startLayout);
        var card = CenteredCard(inset, contentWidth + padding * 2, height);
        DrawCard(card);
        var middle = card.X + card.Width / 2;
        var y = card.Y + padding;
        DrawText(title, middle - title.Metrics.Width / 2, y, new Color4(1, 1, 1, 1));
        y += title.Metrics.Height + 12 * S;
        DrawText(detail, middle - detail.Metrics.Width / 2, y, new Color4(1, 1, 1, 0.75f));
        y += detail.Metrics.Height + 16 * S;
        var chosen = display;
        DrawStartButton(middle, y, startLayout, () => Finish(new CaptureTarget(CaptureTargetMode.Display, chosen, null, chosen.Bounds)));
    }

    private void DrawAreaMode()
    {
        var rect = Local(area);
        Fill(rect, 10 * S, new Color4(0.36f, 0.22f, 0.98f, 0.12f));
        using var white = target.CreateSolidColorBrush(new Color4(1, 1, 1, 1));
        using var style = target.Factory.CreateStrokeStyle(new StrokeStyleProperties { DashStyle = DashStyle.Custom }, [4f, 2f]);
        target.DrawRoundedRectangle(new RoundedRectangle(rect, 10 * S, 10 * S), white, 2 * S, style);
        foreach (var (x, y) in new[] { (rect.Left, rect.Top), (rect.Right, rect.Top), (rect.Left, rect.Bottom), (rect.Right, rect.Bottom) })
        {
            target.FillEllipse(new Ellipse(new Vector2(x, y), 5 * S, 5 * S), white);
        }

        using var sizeLayout = Text($"{area.Width} × {area.Height}", 13.5f, FontWeight.Medium);
        using var startLayout = Text(Loc.T("Start Area Recording"), 13, FontWeight.Regular);
        var padding = 16 * S;
        var presets = WindowSizes.Take(4).ToArray();
        var layouts = presets.Select(preset => Text($"{preset.Width}x{preset.Height}", 11.5f, FontWeight.Medium)).ToList();
        var row = layouts.Sum(layout => layout.Metrics.Width + 16 * S) + 8 * S * (layouts.Count - 1);
        var startWidth = startLayout.Metrics.Width + 32 * S;
        var contentWidth = Math.Max(Math.Max(sizeLayout.Metrics.Width, row), startWidth);
        var height = padding * 2 + sizeLayout.Metrics.Height + 10 * S + 26 * S + 10 * S + StartButtonHeight(startLayout);
        var card = CenteredCard(rect, contentWidth + padding * 2, height);
        DrawCard(card);
        var middle = card.X + card.Width / 2;
        var top = card.Y + padding;
        DrawText(sizeLayout, middle - sizeLayout.Metrics.Width / 2, top, new Color4(1, 1, 1, 1));
        top += sizeLayout.Metrics.Height + 10 * S;
        var left = middle - row / 2;
        for (var index = 0; index < presets.Length; index++)
        {
            var layout = layouts[index];
            var (_, presetWidth, presetHeight) = presets[index];
            var pill = new RectangleF(left, top, layout.Metrics.Width + 16 * S, 26 * S);
            Fill(pill, 6 * S, Accent);
            DrawText(layout, pill.X + 8 * S, pill.Y + (pill.Height - layout.Metrics.Height) / 2, new Color4(1, 1, 1, 1));
            AddButton(pill, () =>
            {
                var newWidth = Math.Min((int)(presetWidth * display.Scale), display.Bounds.Width);
                var newHeight = Math.Min((int)(presetHeight * display.Scale), display.Bounds.Height);
                area = new PixelRect(
                    Math.Clamp(area.X, display.Bounds.X, display.Bounds.X + display.Bounds.Width - newWidth),
                    Math.Clamp(area.Y, display.Bounds.Y, display.Bounds.Y + display.Bounds.Height - newHeight),
                    newWidth,
                    newHeight);
                Present();
            });
            left += pill.Width + 8 * S;
            layout.Dispose();
        }

        top += 26 * S + 10 * S;
        DrawStartButton(middle, top, startLayout, () =>
        {
            var chosen = CaptureTargets.DisplayOf(area);
            Finish(new CaptureTarget(CaptureTargetMode.Area, chosen, null, area));
        });
    }

    private void DrawHint(string text)
    {
        using var layout = Text(text, 14, FontWeight.Medium);
        var bounds = Local(display.Bounds);
        var card = CenteredCard(bounds, layout.Metrics.Width + 40 * S, layout.Metrics.Height + 24 * S);
        DrawCard(card);
        DrawText(layout, card.X + 20 * S, card.Y + 12 * S, new Color4(1, 1, 1, 0.9f));
    }

    private void ShowResizeMenu(CaptureWindow window)
    {
        var menu = CreatePopupMenu();
        for (var index = 0; index < WindowSizes.Length; index++)
        {
            AppendMenuW(menu, 0, (nuint)(index + 1), WindowSizes[index].Label);
        }

        GetCursorPos(out var cursor);
        var chosen = TrackPopupMenu(menu, TpmReturnCommand, cursor.X, cursor.Y, 0, hwnd, 0);
        DestroyMenu(menu);
        if (chosen <= 0)
        {
            return;
        }

        var (_, width, height) = WindowSizes[chosen - 1];
        SetWindowPos(window.Handle, 0, 0, 0, (int)(width * display.Scale), (int)(height * display.Scale), SwpNoMove | SwpNoZOrder);
        windows = CaptureTargets.WindowsFrontToBack();
        hovered = CaptureTargets.WindowInfo(window.Handle) ?? window;
        Retarget(animate: true);
        Present();
    }

    private ID2D1Bitmap? IconFor(CaptureWindow window)
    {
        if (window.ProcessPath == iconPath)
        {
            return icon;
        }

        iconPath = window.ProcessPath;
        icon?.Dispose();
        icon = null;
        if (iconPath is null)
        {
            return null;
        }

        var handles = new nint[1];
        if (PrivateExtractIconsW(iconPath, 0, (int)(IconPoints * S), (int)(IconPoints * S), handles, null, 1, 0) < 1 || handles[0] == 0)
        {
            return null;
        }

        try
        {
            using var source = imaging.CreateBitmapFromHICON(handles[0]);
            using var converter = imaging.CreateFormatConverter();
            converter.Initialize(source, Vortice.WIC.PixelFormat.Format32bppPBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
            icon = target.CreateBitmapFromWicBitmap(converter);
        }
        catch (SharpGen.Runtime.SharpGenException)
        {
            icon = null;
        }
        finally
        {
            DestroyIcon(handles[0]);
        }

        return icon;
    }

    private static RectangleF CenteredCard(RectangleF within, float width, float height) =>
        new(within.X + (within.Width - width) / 2, within.Y + (within.Height - height) / 2, width, height);

    private void DrawCard(RectangleF card)
    {
        Fill(card, 18 * S, CardFill);
        Stroke(card, 18 * S, CardBorder, 1 * S);
    }

    private float StartButtonHeight(IDWriteTextLayout label) => Math.Max(40 * S, label.Metrics.Height);

    private float StartButtonWidth(IDWriteTextLayout label) => Math.Max(162 * S, RecordGlyphPoints * S + 9 * S + label.Metrics.Width + 52 * S);

    /// <summary>
    /// The start button every picker shares (`CaptureStartButton` on macOS): at least 162 × 40 pt, #5E49ED with a 6 pt radius and
    /// a small shadow, a 16 pt record glyph and 13 pt regular text, both with the navy text shadow. Centered on <paramref name="middle"/>.
    /// </summary>
    private void DrawStartButton(float middle, float top, IDWriteTextLayout label, Action click)
    {
        var glyph = RecordGlyphPoints * S;
        var content = glyph + 9 * S + label.Metrics.Width;
        var width = StartButtonWidth(label);
        var rect = new RectangleF(middle - width / 2, top, width, StartButtonHeight(label));
        Shadowed(3, 1, new Color4(0, 0, 0, 0.25f), () => Fill(rect, 6 * S, StartFill));
        var left = rect.X + (rect.Width - content) / 2;
        var center = new Vector2(left + glyph / 2, rect.Y + rect.Height / 2);
        Shadowed(2, 1, TextShadow, () =>
        {
            using var white = target.CreateSolidColorBrush(White);
            target.DrawEllipse(new Ellipse(center, glyph / 2 - 0.7f * S, glyph / 2 - 0.7f * S), white, 1.4f * S);
            target.FillEllipse(new Ellipse(center, glyph * 0.23f, glyph * 0.23f), white);
            DrawText(label, left + glyph + 9 * S, rect.Y + (rect.Height - label.Metrics.Height) / 2, White);
        });
        AddButton(rect, click);
    }

    /// <summary>
    /// Draws <paramref name="draw"/> over its own blurred copy in <paramref name="color"/>, like a SwiftUI shadow of that radius
    /// and drop (in points). Without a Direct2D device context (the software fallback) it draws no shadow.
    /// </summary>
    private void Shadowed(float radius, float drop, Color4 color, Action draw)
    {
        if (target is ID2D1DeviceContext context)
        {
            using var commands = context.CreateCommandList();
            using (var previous = context.Target)
            {
                context.Target = commands;
                draw();
                context.Target = previous;
            }

            commands.Close();
            using var shadow = new Vortice.Direct2D1.Effects.Shadow(context)
            {
                BlurStandardDeviation = radius / 2 * S,
                Color = new Vector4(color.R, color.G, color.B, color.A)
            };
            shadow.SetInput(0, commands, true);
            using var output = shadow.Output;
            context.Transform = Matrix3x2.CreateTranslation(0, drop * S);
            context.DrawImage(output);
            context.Transform = Matrix3x2.Identity;
        }

        draw();
    }

    private void AddButton(RectangleF local, Action click) =>
        buttons.Add((new RectangleF(local.X + screen.X, local.Y + screen.Y, local.Width, local.Height), click));

    /// <summary>One line of text; past <paramref name="maxWidth"/> it ends in an ellipsis.</summary>
    private IDWriteTextLayout Text(string text, float size, FontWeight weight, float maxWidth = 4096)
    {
        using var format = write.CreateTextFormat("Segoe UI", weight, Vortice.DirectWrite.FontStyle.Normal, FontStretch.Normal, size * S);
        format.WordWrapping = WordWrapping.NoWrap;
        var layout = write.CreateTextLayout(text, format, maxWidth, 4096);
        if (maxWidth < 4096)
        {
            using var ellipsis = write.CreateEllipsisTrimmingSign(format);
            layout.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, ellipsis);
        }

        return layout;
    }

    private void DrawText(IDWriteTextLayout layout, float x, float y, Color4 color)
    {
        using var brush = target.CreateSolidColorBrush(color);
        target.DrawTextLayout(new Vector2(x, y), layout, brush);
    }

    private void Fill(RectangleF rect, float radius, Color4 color)
    {
        using var brush = target.CreateSolidColorBrush(color);
        target.FillRoundedRectangle(new RoundedRectangle(rect, radius, radius), brush);
    }

    private void Stroke(RectangleF rect, float radius, Color4 color, float width)
    {
        using var brush = target.CreateSolidColorBrush(color);
        target.DrawRoundedRectangle(new RoundedRectangle(rect, radius, radius), brush, width);
    }

    private delegate nint WndProc(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct WndClass
    {
        public uint Size;
        public uint Style;
        public nint Proc;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public nint MenuName;
        public nint ClassName;
        public nint IconSmall;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? name);

    [DllImport("user32.dll")]
    private static extern nint RegisterClassExW(ref WndClass cls);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, nint className, string? title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint window);

    [DllImport("user32.dll")]
    private static extern nint SetCapture(nint window);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point32 point);

    [DllImport("user32.dll")]
    private static extern nuint SetTimer(nint window, nuint id, uint elapse, nint callback);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool KillTimer(nint window, nuint id);

    [DllImport("user32.dll")]
    private static extern nint LoadCursorW(nint instance, nint name);

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string text);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint rect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(nint menu);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(string file, int index, int width, int height, nint[] icons, uint[]? ids, uint count, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
}
