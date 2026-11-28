using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Persistence.Tests;

/// <summary>
/// The save slots and the disk service of the load and save selector against the saved party (the maintainers' saved game SAVE01.SAV (not published) of the project; the tests pass without
/// the player's game or the save, saying so): the slot files, their captions, and the round trip of the running game through the selector.
/// </summary>
public sealed class FrontSaveTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "front-save-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed record Setup(SaveGame Save, GffArchive Gpl, string Game, GameResources Resources)
    {
        public GffArchive? Region(int number)
        {
            var file = Path.Combine(Game, $"RGN{number:X2}.GFF");
            return File.Exists(file) ? GffArchive.Parse(File.ReadAllBytes(file)) : null;
        }

        public LoadedGame Load(SaveGame save) => GameLoad.Restore(save, Gpl, Region, Resources);
    }

    private static string? Ancestor(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, relative)))
            {
                return Path.Combine(dir.FullName, relative);
            }
        }
        return null;
    }

    private static Setup? Open()
    {
        var game = GameDirectory.Locate();
        var path = TestInputs.Save("SAVE01.SAV");
        if (game is null || path is null || !File.Exists(Path.Combine(game, "SEGOBJEX.GFF")))
        {
            return null;
        }
        return new Setup(SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path))), GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF"))),
            game, new GameResources(GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")))));
    }

    private static ushort[] Message(int type, int control = 0, int key = 0)
    {
        var message = new ushort[12];
        message[0] = (ushort)type;
        message[1] = (ushort)control;
        message[6] = (ushort)key;
        return message;
    }

    [Fact]
    public void ASlotFileIsFoundByItsNameAndReadByItsCaption()
    {
        var slots = new SaveSlots(_folder);
        Assert.Empty(slots.Find());
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(Path.Combine(_folder, "save03.sav"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(_folder, "SAVE1.SAV"), [1]);
        File.WriteAllBytes(Path.Combine(_folder, "OTHER.SAV"), [1]);
        Assert.Equal(["save03.sav"], slots.Find());
        // not an archive: no caption, so the selector counts the slot as empty
        Assert.Null(slots.ReadCaption("C:\\save03.sav"));
        Assert.Null(slots.ReadCaption("C:\\SAVE04.SAV"));
        // a DOS path maps to its file name inside the folder, never outside
        Assert.Equal(Path.Combine(_folder, "SAVE01.SAV"), slots.Resolve("C:\\GAME\\SAVE01.SAV"));
        Assert.Equal(Path.Combine(_folder, "SAVE01.SAV"), slots.Resolve("..\\..\\SAVE01.SAV"));
    }

    [Fact]
    public void ThePartySaveGoesThroughTheSelectorToASlotAndBack()
    {
        if (Open() is not { } setup)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var first = setup.Load(setup.Save);
        // a script variable changed in play: the save must carry it
        first.Variables.GlobalWords[5] = 1234;
        first.Variables.GlobalFlags[7] = 1;
        var slots = new SaveSlots(_folder);
        LoadedGame? second = null;
        var disk = new SaveMenuDisk(slots, first.World, first.Banks, (save, _) =>
        {
            second = setup.Load(save);
            return true;
        }, "C:\\");
        var screen = new NullSaveMenuScreen();
        var menu = new SaveMenu(disk, screen);

        // the save selector lists no games; the player picks slot 3 and types a caption
        menu.OpenSave();
        Assert.All(Enumerable.Range(0, SaveMenu.Slots), i => Assert.Equal("", menu.Filename(i)));
        Assert.Equal(0, menu.Callback(Message(2, 2061)));
        Assert.Equal(2, menu.SelectedSlot);
        screen.SetEditText("Round trip");
        Assert.Equal(0, menu.Callback(Message(2, SaveMenu.ConfirmControl)));
        Assert.False(menu.IsOpen);
        Assert.Equal("C:\\SAVE03.SAV", menu.Filename(2));
        Assert.Equal("Round trip", menu.Caption(2));
        Assert.Equal(["SAVE03.SAV"], slots.Find());

        // the load selector finds it with its caption, and loads it
        menu.OpenLoad();
        Assert.Equal("C:\\SAVE03.SAV", menu.Filename(2));
        Assert.Equal("Round trip", menu.Caption(2));
        Assert.Equal("", menu.Filename(0));
        Assert.Equal(0, menu.Callback(Message(2, 2061)));
        Assert.Equal(0, menu.Callback(Message(2, SaveMenu.ConfirmControl)));
        Assert.NotNull(second);

        // the saved bank 0, block for block, is the running game's; and the loaded game, written again, is the same bank
        var written = slots.Read("SAVE03.SAV")!;
        Assert.Equal("Round trip", written.CaptionText);
        var original = first.Banks.Working.Banks[0];
        var reread = written.Banks[0];
        var expected = SavedBanks.Serialize(first.World, setup.Gpl, 0, original, first.Variables);
        Assert.Equal(60, reread.Blocks.Count);
        foreach (var (number, bytes) in expected.Blocks.OrderBy(b => b.Key))
        {
            Assert.True(bytes.AsSpan().SequenceEqual(reread.Blocks[number]), $"block {number} of the saved file differs from the running game's");
        }
        var again = SavedBanks.Serialize(second!.World, setup.Gpl, 0, reread, second.Variables);
        var differing = again.Blocks.Where(b => !b.Value.AsSpan().SequenceEqual(expected.Blocks[b.Key])).Select(b => b.Key).Order().ToArray();
        output.WriteLine($"blocks 1..60 of the loaded slot written again against the running game: {differing.Length} differ ({string.Join(",", differing)})");
        Assert.Empty(differing);
        // against the party save the game started from: only what the rebuild of a load changes (actors' animation ticks and placement, the items' second
        // word, the trigger words the reference decoding changed) and the script variables set above
        var against = reread.Blocks.Where(b => !b.Value.AsSpan().SequenceEqual(setup.Save.Banks[0].Blocks[b.Key])).Select(b => b.Key).Order().ToArray();
        output.WriteLine($"the saved slot against the party save: blocks {string.Join(",", against)} differ");
        Assert.All(against, number => Assert.Contains(number, new[] { 1, 7, 29, 30, 37 }));
        Assert.Equal(1234, second.Variables.GlobalWords[5]);
        Assert.Equal(1, second.Variables.GlobalFlags[7]);
        Assert.Equal(first.World.Region, second.World.Region);
        Assert.Equal(first.World.Registers.Read(0x2A), second.World.Registers.Read(0x2A));
        Assert.Equal(first.World.Registers.Read(0x29), second.World.Registers.Read(0x29));
        // the file keeps the chunks the factory archive carries
        Assert.Equal(setup.Save.Others.Select(o => (o.Type, o.Id, o.Bytes.Length)), written.Others.Select(o => (o.Type, o.Id, o.Bytes.Length)));
        output.WriteLine($"SAVE01 loaded, saved to slot 3 ({new FileInfo(slots.Resolve("SAVE03.SAV")).Length} bytes; the party save is "
            + $"{new FileInfo(TestInputs.Save("SAVE01.SAV")!).Length}) and loaded again: every block equal");
    }

    [Fact]
    public void ASaveOverwritesItsSlotAndItsCaption()
    {
        if (Open() is not { } setup)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var game = setup.Load(setup.Save);
        var slots = new SaveSlots(_folder);
        var disk = new SaveMenuDisk(slots, game.World, game.Banks, (_, _) => true);
        for (var i = 0; i < 2; i++)
        {
            Assert.True(disk.Write(@"C:\SAVE01.SAV", "Caption " + i));
        }
        Assert.Equal("Caption 1", SaveSlots.CaptionText(slots.ReadCaption("SAVE01.SAV")!));
        Assert.Single(slots.Find());
        // a file the selector cannot read as a save is an empty slot
        File.WriteAllBytes(Path.Combine(_folder, "SAVE02.SAV"), [1, 2, 3]);
        var menu = new SaveMenu(disk);
        menu.OpenLoad();
        Assert.Equal("SAVE01.SAV", menu.Filename(0));
        Assert.Equal("Caption 1", menu.Caption(0));
        Assert.Equal("", menu.Filename(1));
    }
}
