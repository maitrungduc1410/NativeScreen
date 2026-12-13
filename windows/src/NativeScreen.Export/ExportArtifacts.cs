namespace NativeScreen.Export;

/// <summary>
/// Scratch folder for one export to file. The export starts writing here as soon as the user clicks Export, while the
/// save dialog is still open, and the files move to the chosen path once both are done (spec/06 ADR-119).
/// </summary>
public sealed class ExportArtifacts : IDisposable
{
    public const string RootName = "NativeScreen Export Artifacts";

    /// <summary>
    /// Held open with no sharing while the run lives. The Store, installed and development copies of the app share
    /// %TEMP% but not the single-instance lock, so leftovers are only folders whose lock nobody holds.
    /// </summary>
    private const string LockName = "in-use.lock";

    private FileStream? inUse;

    /// <summary>Parent of every run's folder. Leftovers from a crash or a killed process are removed at launch.</summary>
    public static string DefaultRoot => Path.Combine(Path.GetTempPath(), RootName);

    public string Directory { get; }

    /// <summary>Where the exporter writes. Both codecs (MP4) also write <c>export-hevc.mp4</c> next to it.</summary>
    public string PrimaryPath { get; }

    public ExportArtifacts(string extension, string? root = null)
    {
        Directory = Path.Combine(root ?? DefaultRoot, Guid.NewGuid().ToString("D").ToUpperInvariant());
        PrimaryPath = Path.Combine(Directory, "export" + (extension.StartsWith('.') ? extension : "." + extension));
        for (var attempt = 0; ; attempt++)
        {
            System.IO.Directory.CreateDirectory(Directory);
            try
            {
                inUse = new FileStream(Path.Combine(Directory, LockName), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                break;
            }
            catch (DirectoryNotFoundException) when (attempt < 3)
            {
                // Leftover cleanup in another copy took the folder before it was locked: make it again.
            }
        }
    }

    /// <summary>The exporter names the HEVC companion after the primary file: <c>&lt;name&gt;-hevc.mp4</c> in the same folder.</summary>
    public static string CompanionPath(string primary) =>
        Path.Combine(Path.GetDirectoryName(primary) ?? "", Path.GetFileNameWithoutExtension(primary) + "-hevc.mp4");

    /// <summary>
    /// Moves what the export wrote to <paramref name="destination"/> (and its companion next to it), replacing what is
    /// there: the save dialog already asked. A move renames on the same volume and copies across volumes, so this runs
    /// off the UI thread. A missing primary file is an error: the export must not report a file it did not save.
    /// </summary>
    public Task MoveToAsync(string destination) => Task.Run(() =>
    {
        File.Move(PrimaryPath, destination, overwrite: true);
        var companion = CompanionPath(PrimaryPath);
        if (File.Exists(companion))
        {
            File.Move(companion, CompanionPath(destination), overwrite: true);
        }
    });

    /// <summary>
    /// The scratch folder is on the system drive, which can be full while the picked drive has room. Then the export runs
    /// again straight to the picked path, unless that path is known to be on the same drive (spec/06 ADR-119).
    /// </summary>
    public bool ShouldEncodeAgainAt(string destination, Exception failure) =>
        IsDiskFull(failure) && !SameDrive(Directory, destination);

    public static bool IsDiskFull(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL
            if (exception.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027))
            {
                return true;
            }

            if (exception is AggregateException aggregate && aggregate.InnerExceptions.Any(IsDiskFull))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>False when either root is unknown: then the other drive may have room.</summary>
    public static bool SameDrive(string first, string second)
    {
        var a = Path.GetPathRoot(Path.GetFullPath(first));
        var b = Path.GetPathRoot(Path.GetFullPath(second));
        return !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Deletes what an export straight to <paramref name="destination"/> wrote before it stopped or failed. The companion
    /// only when this export writes one: a file of that name may be the user's own.
    /// </summary>
    public static void DeletePartial(string destination, bool withCompanion)
    {
        foreach (var path in withCompanion ? new[] { destination, CompanionPath(destination) } : [destination])
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Releases the folder and deletes it on a worker thread: it can hold gigabytes.</summary>
    public Task Discard()
    {
        inUse?.Dispose();
        inUse = null;
        var directory = Directory;
        return Task.Run(() => DeleteQuietly(directory));
    }

    public void Dispose() => _ = Discard();

    /// <summary>
    /// Called once at launch, by the instance that owns the app, before any export can start. Deletes every run folder
    /// whose lock can be taken: a crash released it, while a running export in another copy of the app still holds it.
    /// </summary>
    public static void RemoveLeftovers(string? root = null)
    {
        string[] folders;
        try
        {
            folders = System.IO.Directory.GetDirectories(root ?? DefaultRoot);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var folder in folders)
        {
            try
            {
                using (new FileStream(Path.Combine(folder, LockName), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                }
            }
            catch (FileNotFoundException)
            {
                // No lock: a run that crashed before taking it, or one just being made, which makes its folder again.
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            DeleteQuietly(folder);
        }
    }

    private static void DeleteQuietly(string directory)
    {
        try
        {
            System.IO.Directory.Delete(directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Missing, or a file is still open: removed at a later launch.
        }
    }
}
