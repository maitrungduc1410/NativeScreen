using NativeScreen.Export;

namespace NativeScreen.Rendering.Tests;

/// <summary>The scratch folder an export to file writes into while the save dialog is open (spec/06 ADR-119).</summary>
public sealed class ExportArtifactsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ns-artifacts-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void EachRunGetsItsOwnFolder()
    {
        var first = new ExportArtifacts(".mp4", root);
        var second = new ExportArtifacts("gif", root);
        using var _ = first;
        using var __ = second;
        Assert.NotEqual(first.Directory, second.Directory);
        Assert.True(Directory.Exists(first.Directory));
        Assert.Equal("export.mp4", Path.GetFileName(first.PrimaryPath));
        Assert.Equal("export.gif", Path.GetFileName(second.PrimaryPath));
        Assert.Equal(Path.Combine(first.Directory, "export-hevc.mp4"), ExportArtifacts.CompanionPath(first.PrimaryPath));
    }

    [Fact]
    public async Task MovesTheFileAndCompanionReplacingWhatIsThere()
    {
        var artifacts = new ExportArtifacts(".mp4", root);
        File.WriteAllText(artifacts.PrimaryPath, "h264");
        File.WriteAllText(ExportArtifacts.CompanionPath(artifacts.PrimaryPath), "hevc");
        var target = Directory.CreateDirectory(Path.Combine(root, "picked")).FullName;
        var destination = Path.Combine(target, "Demo.mp4");
        File.WriteAllText(destination, "old");
        File.WriteAllText(Path.Combine(target, "Demo-hevc.mp4"), "old");

        await artifacts.MoveToAsync(destination);
        await artifacts.Discard();

        Assert.Equal("h264", File.ReadAllText(destination));
        Assert.Equal("hevc", File.ReadAllText(Path.Combine(target, "Demo-hevc.mp4")));
        Assert.False(Directory.Exists(artifacts.Directory));
    }

    [Fact]
    public async Task OneCodecMovesOnlyThePrimary()
    {
        var artifacts = new ExportArtifacts(".gif", root);
        File.WriteAllText(artifacts.PrimaryPath, "gif");
        var destination = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "picked")).FullName, "Demo.gif");

        await artifacts.MoveToAsync(destination);
        await artifacts.Discard();

        Assert.Equal("gif", File.ReadAllText(destination));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(destination)!));
    }

    [Fact]
    public async Task AMissingFileIsAnErrorNotASilentSuccess()
    {
        var artifacts = new ExportArtifacts(".mp4", root);
        var destination = Path.Combine(root, "Demo.mp4");
        await Assert.ThrowsAsync<FileNotFoundException>(() => artifacts.MoveToAsync(destination));
        Assert.False(File.Exists(destination));
        await artifacts.Discard();
    }

    [Fact]
    public async Task LeftoversGoButARunningExportIsKept()
    {
        // A crash leaves the lock file, but nobody holds it any more.
        var crashed = Directory.CreateDirectory(Path.Combine(root, "CRASHED")).FullName;
        File.WriteAllText(Path.Combine(crashed, "in-use.lock"), "");
        File.WriteAllText(Path.Combine(crashed, "export.mp4"), "partial");
        var unlocked = Directory.CreateDirectory(Path.Combine(root, "NO-LOCK")).FullName;
        var running = new ExportArtifacts(".mp4", root);
        File.WriteAllText(running.PrimaryPath, "finished, waiting for the dialog");

        ExportArtifacts.RemoveLeftovers(root);

        Assert.False(Directory.Exists(crashed));
        Assert.False(Directory.Exists(unlocked));
        Assert.True(File.Exists(running.PrimaryPath));
        await running.Discard();
        ExportArtifacts.RemoveLeftovers(root);
        ExportArtifacts.RemoveLeftovers(Path.Combine(root, "missing"));
    }
}
