using System.Runtime.InteropServices;

namespace NativeScreen.App;

/// <summary>Shows a finished file selected in its folder, as macOS does after an export (spec/06 ADR-131).</summary>
internal static class FileReveal
{
    /// <summary>
    /// Off the UI thread: a slow network folder must not hold the editor. The shell call uses a window that already shows the
    /// folder, so a second export does not open a second one.
    /// </summary>
    public static void Show(string path) => _ = Task.Run(() =>
    {
        try
        {
            var item = ILCreateFromPathW(path);
            if (item != 0)
            {
                try
                {
                    if (SHOpenFolderAndSelectItems(item, 0, 0, 0) >= 0)
                    {
                        return;
                    }
                }
                finally
                {
                    ILFree(item);
                }
            }

            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
        }
        catch (Exception exception)
        {
            // The file is there and the toast said so; not showing it is no reason to report a failed export.
            CrashLog.Write(exception, "showing an exported file", ending: false);
        }
    });

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint ILCreateFromPathW(string path);

    [DllImport("shell32.dll")]
    private static extern void ILFree(nint item);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(nint folder, uint count, nint items, uint flags);
}
