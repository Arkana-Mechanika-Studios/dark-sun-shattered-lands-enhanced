using System.Text.Json;

namespace DarkSun.Host.Tests;

/// <summary>The shared save lookup (tests/Shared/TestInputs.cs): the checkout's test saves folder, then the project folder's, then the "saves" key of dsun.local.json, in that order.</summary>
public sealed class TestInputsTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dsun-testinputs-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private string Folder(params string[] parts)
    {
        var path = Directory.CreateDirectory(Path.Combine([_root, .. parts])).FullName;
        return path;
    }

    private static void Put(string folder, string name, string text) => File.WriteAllText(Path.Combine(folder, name), text);

    [Fact]
    public void TheCheckoutsOwnSavesComeFirstThenTheProjectFolderThenTheNamedFolder()
    {
        var checkout = Folder("project", ".worktrees", "w");
        var start = Folder("project", ".worktrees", "w", "bin", "x");
        var project = Path.Combine(_root, "project");
        var own = Folder("project", ".worktrees", "w", "build", "saves");
        var shared = Folder("project", "build", "saves");
        var named = Folder("elsewhere");
        File.WriteAllText(Path.Combine(project, "dsun.local.json"), JsonSerializer.Serialize(new { saves = named }));
        Put(named, "C.SAV", "named"); Put(named, "A.SAV", "named"); Put(named, "B.SAV", "named");
        Put(shared, "B.SAV", "shared"); Put(shared, "A.SAV", "shared");
        Put(own, "A.SAV", "own");
        Assert.Equal("own", File.ReadAllText(TestInputs.Save("A.SAV", start, project)!));
        Assert.Equal("shared", File.ReadAllText(TestInputs.Save("B.SAV", start, project)!));
        Assert.Equal("named", File.ReadAllText(TestInputs.Save("C.SAV", start, project)!));
        Assert.Null(TestInputs.Save("D.SAV", start, project));
        Assert.Equal([own, Path.Combine(project, "build", "saves"), named], TestInputs.SaveFolders(start, project).Select(Path.GetFullPath));
        Assert.Equal(["A.SAV", "B.SAV", "C.SAV"], TestInputs.AllSaves(start, project).Select(Path.GetFileName).Order());
        Assert.True(checkout.Length > 0);
    }

    [Fact]
    public void TheProjectFolderIsTheMainFolderOfAWorktreeAndANamedFolderMayBeRelativeOrAListed()
    {
        var project = Folder("main");
        Folder("main", ".git", "worktrees", "w");
        File.WriteAllText(Path.Combine(project, ".git", "worktrees", "w", "commondir"), "../..");
        var checkout = Folder("main", ".worktrees", "w");
        File.WriteAllText(Path.Combine(checkout, ".git"), "gitdir: " + Path.Combine(project, ".git", "worktrees", "w").Replace(Path.DirectorySeparatorChar, '/'));
        Assert.Equal(project, TestInputs.ProjectFolder(checkout, null));
        Assert.Equal(project, TestInputs.ProjectFolder(project, null));
        var relative = Folder("main", "saved");
        var absolute = Folder("other");
        File.WriteAllText(Path.Combine(project, "dsun.local.json"), JsonSerializer.Serialize(new { saves = new[] { "saved", absolute } }));
        Put(relative, "R.SAV", "r"); Put(absolute, "S.SAV", "s");
        Assert.NotNull(TestInputs.Save("R.SAV", checkout, null));
        Assert.NotNull(TestInputs.Save("S.SAV", checkout, null));
    }

    [Fact]
    public void WithoutAnyOfTheThreePlacesNothingIsFound()
    {
        var start = Folder("lonely");
        Assert.Null(TestInputs.Save("SAVE01.SAV", start, Folder("empty-project")));
    }

    [Fact]
    public void AGameFileHeldOpenWithWriteAccessByAnotherProcessStillReads()
    {
        var path = Path.Combine(Folder("game"), "HELD.GFF");
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        // another process (a DOSBox-X job running the game) holds the file read/write: File.ReadAllBytes fails with a sharing violation, the helper reads
        using var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        // (only Windows refuses that read: Linux and macOS take no file locks, and the helper reads there as well)
        if (OperatingSystem.IsWindows())
        {
            Assert.Throws<IOException>(() => File.ReadAllBytes(path));
        }
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, TestInputs.ReadGameFile(path));
    }
}
