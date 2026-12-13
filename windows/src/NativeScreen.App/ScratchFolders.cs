namespace NativeScreen.App;

/// <summary>
/// Short-lived files (exports put on the clipboard, a pasted image, a still for a preview) live in folders of their own
/// under one root in %TEMP%, so they can be found again and removed. Before, each went to a folder of its own in %TEMP%
/// and stayed there: every export to the clipboard left a full video behind (spec/06 ADR-120).
/// </summary>
internal static class ScratchFolders
{
    private const string ClipboardPrefix = "clipboard-";

    // The names used before the root existed, removed once at start.
    private static readonly string[] OldPrefixes = ["ns-clipboard-", "ns-paste-", "ns-still-"];

    private static string Root => Path.Combine(Path.GetTempPath(), "NativeScreen Scratch");

    /// <summary>A new folder for a file that will be put on the clipboard.</summary>
    public static string NewClipboardFolder() => New(ClipboardPrefix);

    public static string New(string prefix)
    {
        var directory = Path.Combine(Root, prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>
    /// The clipboard holds one item at a time, so once <paramref name="file"/> is on it the files copied before can no
    /// longer be pasted and go.
    /// </summary>
    public static void PlacedOnClipboard(string file)
    {
        var keep = Path.GetDirectoryName(Path.GetFullPath(file));
        _ = Task.Run(() => RemoveIn(Root, folder => folder.Name.StartsWith(ClipboardPrefix, StringComparison.Ordinal) && !string.Equals(folder.FullName, keep, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Removes a folder and what is in it, ignoring a file still in use.</summary>
    public static void Delete(string? directory)
    {
        if (directory is null)
        {
            return;
        }

        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Removed at the next start.
        }
    }

    /// <summary>
    /// At start, by the first instance: everything left by earlier runs except the newest clipboard folder, whose file
    /// may still be what the clipboard holds.
    /// </summary>
    public static void RemoveLeftovers()
    {
        var newestClipboard = Folders(Root)
            .Where(folder => folder.Name.StartsWith(ClipboardPrefix, StringComparison.Ordinal))
            .OrderByDescending(folder => folder.CreationTimeUtc)
            .FirstOrDefault()?.FullName;
        RemoveIn(Root, folder => !string.Equals(folder.FullName, newestClipboard, StringComparison.OrdinalIgnoreCase));
        RemoveIn(Path.GetTempPath(), folder => OldPrefixes.Any(prefix => folder.Name.StartsWith(prefix, StringComparison.Ordinal)));
    }

    private static void RemoveIn(string root, Func<DirectoryInfo, bool> remove)
    {
        foreach (var folder in Folders(root))
        {
            if (remove(folder))
            {
                Delete(folder.FullName);
            }
        }
    }

    private static DirectoryInfo[] Folders(string root)
    {
        try
        {
            return Directory.Exists(root) ? new DirectoryInfo(root).GetDirectories() : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
