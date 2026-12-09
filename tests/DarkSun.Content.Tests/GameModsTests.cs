using DarkSun.Content.Gff;

namespace DarkSun.Content.Tests;

/// <summary>The mods folder (<see cref="GameMods"/>) over a fake game folder of made-up archives in a scratch folder of the build output (no game bytes).</summary>
public sealed class GameModsTests : IDisposable
{
    private static readonly GffTag Text = GffTag.Parse("TEXT");
    private static readonly GffTag Bmp = GffTag.Parse("BMP ");

    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "mods-tests", Guid.NewGuid().ToString("N"));
    private readonly string _game;
    private readonly string _mods;

    public GameModsTests()
    {
        _game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        _mods = Directory.CreateDirectory(Path.Combine(_root, "mods")).FullName;
        File.WriteAllBytes(Path.Combine(_game, "RESOURCE.GFF"), new GffBuilder().Add(Bmp, 1, [1, 1]).Add(Text, 5, [5]).Add(Bmp, 2, [2, 2]).Build(0, 3).ToBytes());
        File.WriteAllBytes(Path.Combine(_game, "STDPATCH.AD"), [0xAA]);
    }

    public void Dispose()
    {
        GameMods.Deactivate();
        Directory.Delete(_root, recursive: true);
    }

    private string Mod(string name, params (string File, byte[] Bytes)[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_mods, name)).FullName;
        foreach (var (file, bytes) in files)
        {
            File.WriteAllBytes(Path.Combine(folder, file), bytes);
        }
        return folder;
    }

    private Dictionary<string, byte[]> Snapshot() =>
        Directory.EnumerateFiles(_game).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);

    [Fact]
    public void WithoutModsEveryReadIsTheInstalledFile()
    {
        Mod("Unused", ("RESOURCE.GFF", new GffBuilder().Add(Bmp, 1, [9]).Build().ToBytes()));
        var installed = File.ReadAllBytes(Path.Combine(_game, "RESOURCE.GFF"));

        Assert.Equal(installed, GameFiles.Read(_game, "RESOURCE.GFF"));
        GameMods.Activate(_game, _mods, [], out _);
        Assert.Equal(installed, GameFiles.Read(_game, "RESOURCE.GFF"));
        Assert.Equal(["Mods: none"], GameMods.Describe());
    }

    [Fact]
    public void AModArchiveReplacesOnlyTheChunksItHolds()
    {
        Mod("Sprite", ("resource.gff", new GffBuilder().Add(Bmp, 2, [7, 7, 7]).Add(Bmp, 40, [4]).Build().ToBytes()));
        var before = Snapshot();

        GameMods.Activate(_game, _mods, ["Sprite"], out var problems);
        var archive = GameFiles.Open(_game, "RESOURCE.GFF");

        Assert.Empty(problems);
        Assert.Equal([1, 1], archive.ReadChunk(Bmp, 1));
        Assert.Equal([7, 7, 7], archive.ReadChunk(Bmp, 2));
        Assert.Equal([4], archive.ReadChunk(Bmp, 40));
        Assert.Equal([5], archive.ReadChunk(Text, 5));
        Assert.Equal([1, 2, 40], archive.Chunks(Bmp).Select(c => c.Id));
        Assert.Equal(3u, archive.Header.Extra);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void AWholeEditedArchiveWorksAsItIs()
    {
        var edited = new GffBuilder().Add(Bmp, 1, [1, 1]).Add(Text, 5, [6, 6]).Add(Bmp, 2, [2, 2]).Build(0, 3).ToBytes();
        Mod("Edited", ("RESOURCE.GFF", edited));

        GameMods.Activate(_game, _mods, ["Edited"], out _);

        var archive = GameFiles.Open(_game, "RESOURCE.GFF");
        var source = GffArchive.Parse(edited);
        foreach (var type in new[] { Bmp, Text })
        {
            Assert.Equal(source.Chunks(type).Select(c => (c.Id, source.Read(c).ToArray())), archive.Chunks(type).Select(c => (c.Id, archive.Read(c).ToArray())));
        }
        Assert.Contains(GameMods.Describe(), l => l.Contains("Edited/RESOURCE.GFF") && l.Contains("1 chunks changed, 0 added"));
    }

    [Fact]
    public void ALaterModWinsAndOtherFilesReplaceWhole()
    {
        Mod("First", ("RESOURCE.GFF", new GffBuilder().Add(Bmp, 1, [10]).Add(Bmp, 2, [20]).Build().ToBytes()), ("STDPATCH.AD", [0x01]));
        Mod("Second", ("RESOURCE.GFF", new GffBuilder().Add(Bmp, 2, [30]).Build().ToBytes()), ("STDPATCH.AD", [0x02]));

        GameMods.Activate(_game, _mods, ["First", "Second"], out _);
        var archive = GameFiles.Open(_game, "RESOURCE.GFF");
        Assert.Equal([10], archive.ReadChunk(Bmp, 1));
        Assert.Equal([30], archive.ReadChunk(Bmp, 2));
        Assert.Equal([0x02], GameFiles.Read(_game, "STDPATCH.AD"));
        Assert.EndsWith(Path.Combine("Second", "STDPATCH.AD"), GameMods.PathOf(_game, "stdpatch.ad"));

        GameMods.Activate(_game, _mods, ["Second", "First"], out _);
        Assert.Equal([20], GameFiles.Open(_game, "RESOURCE.GFF").ReadChunk(Bmp, 2));
        Assert.Equal([0x01], GameFiles.Read(_game, "STDPATCH.AD"));
    }

    [Fact]
    public void AModMayAddAFileTheGameFolderLacks()
    {
        Mod("Region", ("RGN7F.GFF", new GffBuilder().Add(Text, 1, [3]).Build().ToBytes()));
        Assert.Null(GameFiles.TryOpenRegion(_game, 0x7F));

        GameMods.Activate(_game, _mods, ["Region"], out _);

        Assert.Equal([3], GameFiles.TryOpenRegion(_game, 0x7F)!.ReadChunk(Text, 1));
        Assert.False(File.Exists(Path.Combine(_game, "RGN7F.GFF")));
    }

    [Fact]
    public void ModsApplyOnlyToTheGameFolder()
    {
        var other = Directory.CreateDirectory(Path.Combine(_root, "saves")).FullName;
        File.Copy(Path.Combine(_game, "RESOURCE.GFF"), Path.Combine(other, "RESOURCE.GFF"));
        Mod("Sprite", ("RESOURCE.GFF", new GffBuilder().Add(Bmp, 1, [9]).Build().ToBytes()));

        GameMods.Activate(_game, _mods, ["Sprite"], out _);

        Assert.Equal([1, 1], GameFiles.Open(other, "RESOURCE.GFF").ReadChunk(Bmp, 1));
        Assert.Equal([9], GameFiles.Open(_game, "RESOURCE.GFF").ReadChunk(Bmp, 1));
    }

    [Fact]
    public void MissingModsAndBrokenArchivesAreLeftOutAndSaid()
    {
        Mod("Broken", ("RESOURCE.GFF", [1, 2, 3]), ("STDPATCH.AD", [0x05]));

        var active = GameMods.Activate(_game, _mods, ["Gone", "Broken", "../game"], out var problems);

        Assert.Equal(["Broken"], active.Select(m => m.Name));
        Assert.Equal(3, problems.Count);
        Assert.Contains(problems, p => p.Contains("Gone"));
        Assert.Contains(problems, p => p.Contains("RESOURCE.GFF is not a GFF archive"));
        Assert.Equal([1, 1], GameFiles.Open(_game, "RESOURCE.GFF").ReadChunk(Bmp, 1));
        Assert.Equal([0x05], GameFiles.Read(_game, "STDPATCH.AD"));
    }

    [Fact]
    public void TheModsFolderListsItsSubfolders()
    {
        Mod("b");
        Mod("A");
        File.WriteAllBytes(Path.Combine(_mods, "loose.txt"), [0]);

        Assert.Equal(["A", "b"], GameMods.Available(_mods));
        Assert.Empty(GameMods.Available(Path.Combine(_root, "none")));
    }
}
