namespace NativeScreen.Export;

/// <summary>
/// Scratch folder for one export to file. The export starts writing here as soon as the user clicks Export, while the
/// save dialog is still open, and the files move to the chosen path once both are done (spec/06 ADR-119).
/// </summary>
public sealed class ExportArtifacts
{
    public const string RootName = "NativeScreen Export Artifacts";

    /// <summary>Parent of every run's folder. Leftovers from a crash or a killed process are removed at launch.</summary>
    public static string DefaultRoot => Path.Combine(Path.GetTempPath(), RootName);

    public string Directory { get; }

    /// <summary>Where the exporter writes. Both codecs (MP4) also write <c>export-hevc.mp4</c> next to it.</summary>
    public string PrimaryPath { get; }

    public ExportArtifacts(string extension, string? root = null)
    {
        Directory = Path.Combine(root ?? DefaultRoot, Guid.NewGuid().ToString("D").ToUpperInvariant());
        System.IO.Directory.CreateDirectory(Directory);
        PrimaryPath = Path.Combine(Directory, "export" + (extension.StartsWith('.') ? extension : "." + extension));
    }

    /// <summary>The exporter names the HEVC companion after the primary file: <c>&lt;name&gt;-hevc.mp4</c> in the same folder.</summary>
    public static string CompanionPath(string primary) =>
        Path.Combine(Path.GetDirectoryName(primary) ?? "", Path.GetFileNameWithoutExtension(primary) + "-hevc.mp4");

    /// <summary>
    /// Moves what the export wrote to <paramref name="destination"/> (and its companion next to it), replacing what is
    /// there: the save dialog already asked. A move renames on the same volume and copies across volumes, so this runs
    /// off the UI thread.
    /// </summary>
    public Task MoveToAsync(string destination) => Task.Run(() =>
    {
        foreach (var (source, target) in new[] { (PrimaryPath, destination), (CompanionPath(PrimaryPath), CompanionPath(destination)) })
        {
            if (File.Exists(source))
            {
                File.Move(source, target, overwrite: true);
            }
        }
    });

    public void Discard()
    {
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Removed at the next launch.
        }
    }

    /// <summary>Called once at launch, by the instance that owns the app, before any export can start.</summary>
    public static void RemoveLeftovers(string? root = null)
    {
        try
        {
            System.IO.Directory.Delete(root ?? DefaultRoot, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Missing, or a file is still open: try again next launch.
        }
    }
}
