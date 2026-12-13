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
        artifacts.Discard();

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

        Assert.Equal("gif", File.ReadAllText(destination));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(destination)!));
    }

    [Fact]
    public void LeftoversAreRemovedAndAMissingRootIsFine()
    {
        var artifacts = new ExportArtifacts(".mp4", root);
        File.WriteAllText(artifacts.PrimaryPath, "partial");
        ExportArtifacts.RemoveLeftovers(root);
        Assert.False(Directory.Exists(root));
        ExportArtifacts.RemoveLeftovers(root);
    }
}
