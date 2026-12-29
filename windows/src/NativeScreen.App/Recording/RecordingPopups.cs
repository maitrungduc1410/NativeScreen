using System.Runtime.InteropServices;
using NativeScreen.Media;

namespace NativeScreen.App;

/// <summary>
/// Keeps tooltips and menus of the recording windows out of the video. WinUI shows each in a window of its own, which does not
/// take over that its owner is left out of capture, so "Finish recording" ended up in recordings (spec/06 ADR-130). While
/// recording, every window of the UI thread that is about to show follows its owner. UI thread only.
/// </summary>
internal static class RecordingPopups
{
    private const int WhCallWndProc = 4;
    private const uint WmShowWindow = 0x0018;
    private const uint WmWindowPosChanging = 0x0046;
    private const uint SwpShowWindow = 0x0040;
    private const uint GwOwner = 4;

    private static readonly HookProc Proc = Hook;
    private static readonly HashSet<nint> Excluded = [];
    private static nint hook;

    /// <summary>Starts following owners. Call it once the recording windows are left out, so popups already open follow too.</summary>
    public static void Start()
    {
        if (hook == 0)
        {
            hook = SetWindowsHookExW(WhCallWndProc, Proc, 0, GetCurrentThreadId());
        }

        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            FollowOwner(window);
            return true;
        }, 0);
    }

    /// <summary>WinUI may use a popup's window again, so what was left out shows in captures again.</summary>
    public static void Stop()
    {
        if (hook != 0)
        {
            UnhookWindowsHookEx(hook);
            hook = 0;
        }

        foreach (var window in Excluded)
        {
            CaptureTargets.SetExcludedFromCapture(window, false);
        }

        Excluded.Clear();
    }

    private static nint Hook(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            var sent = Marshal.PtrToStructure<SentMessage>(lParam);
            // Both arrive before the window is on screen, so not even one frame has it.
            if (sent.Message == WmShowWindow && sent.WParam != 0
                || sent.Message == WmWindowPosChanging && (Marshal.PtrToStructure<WindowPos>(sent.LParam).Flags & SwpShowWindow) != 0)
            {
                FollowOwner(sent.Window);
            }
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static void FollowOwner(nint window)
    {
        var owner = GetWindow(window, GwOwner);
        if (owner != 0 && CaptureTargets.IsExcludedFromCapture(owner) && !CaptureTargets.IsExcludedFromCapture(window))
        {
            CaptureTargets.SetExcludedFromCapture(window, true);
            Excluded.Add(window);
        }
    }

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    private delegate bool EnumProc(nint window, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct SentMessage
    {
        public nint LParam;
        public nint WParam;
        public uint Message;
        public nint Window;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public nint Window;
        public nint InsertAfter;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint SetWindowsHookExW(int id, HookProc proc, nint module, uint threadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, EnumProc proc, nint lParam);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
