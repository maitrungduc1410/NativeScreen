using System.Runtime.InteropServices;
using NativeScreen.Media;

namespace NativeScreen.App;

/// <summary>
/// System-wide keys for the recording bar, only while a recording runs (spec/06 ADR-130). Two modifiers, because a plain letter
/// would end the recording when the user types it. UI thread only.
/// </summary>
internal sealed class RecordingShortcuts
{
    public const string FinishKeys = "Ctrl+Shift+F";
    public const string PauseKeys = "Ctrl+Shift+P";

    private const uint WmHotKey = 0x0312;
    private const uint ControlShiftNoRepeat = 0x0002 | 0x0004 | 0x4000;
    private const nuint SubclassId = 1;

    private readonly nint window;
    private readonly (int Key, Action Run)[] keys;
    private readonly SubclassProc proc;
    private readonly HashSet<int> registered = [];

    public RecordingShortcuts(nint window, Action finish, Action pause)
    {
        this.window = window;
        keys = [('F', finish), ('P', pause)];
        proc = WindowProc;
        SetWindowSubclass(window, proc, SubclassId, 0);
    }

    /// <summary>A tooltip with its keys, or without them when another app has them.</summary>
    public string WithKeys(string tooltip, string shortcut) =>
        registered.Contains(shortcut[^1]) ? $"{Loc.T(tooltip)} ({shortcut})" : tooltip;

    public void Register()
    {
        foreach (var (key, _) in keys)
        {
            if (!registered.Contains(key))
            {
                if (RegisterHotKey(window, key, ControlShiftNoRepeat, (uint)key))
                {
                    registered.Add(key);
                }
                else
                {
                    CrashLog.Note($"recording shortcut {(char)key} is taken by another app");
                }
            }
        }

        TelemetryRecorder.AppShortcutKeys = [.. registered];
    }

    public void Unregister()
    {
        foreach (var key in registered)
        {
            UnregisterHotKey(window, key);
        }

        registered.Clear();
        TelemetryRecorder.AppShortcutKeys = [];
    }

    private nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == WmHotKey)
        {
            foreach (var (key, run) in keys)
            {
                if (key == wParam)
                {
                    run();
                    return 0;
                }
            }
        }

        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private delegate nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint window, SubclassProc proc, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);
}
