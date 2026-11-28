using System.Buffers.Binary;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Persistence.Tests;

/// <summary>
/// A saved game loads as the original restores it: the saved heads, counts, registers and triggers
/// are read, not rebuilt, and the actors are built again. The tests that need the player's game and the lockstep party save
/// (the maintainers' saved game SAVE01.SAV (not published) of the project, or the file DSUN_LOCKSTEP_SAVE names) pass without them.
/// </summary>
public sealed class SavedWorldRestoreTests
{
    private sealed record Setup(SaveBank Bank, GffArchive Gpl, GffArchive? Region, GameResources Resources);

    private static short Word(SaveBank bank, int block) => BinaryPrimitives.ReadInt16LittleEndian(bank.Blocks[block]);

    private static Setup? Load()
    {
        var game = GameDirectory.Locate();
        var save = Environment.GetEnvironmentVariable("DSUN_LOCKSTEP_SAVE") is { Length: > 0 } fromEnvironment ? fromEnvironment
            : TestInputs.Save("SAVE01.SAV");
        if (game is null || save is null || !File.Exists(save) || !File.Exists(Path.Combine(game, "SEGOBJEX.GFF")))
        {
            return null;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))).Banks[0];
        var region = Path.Combine(game, $"RGN{SavedWorld.RegionNumber(bank):X2}.GFF");
        return new Setup(bank, GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF"))),
            File.Exists(region) ? GffArchive.Parse(File.ReadAllBytes(region)) : null,
            new GameResources(GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")))));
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

    private static GameWorld Restore(Setup s, WorldRegisters? registers = null) =>
        SavedWorld.Restore(s.Bank, s.Gpl, s.Region, registers ?? new WorldRegisters(), new LoggedScriptWorld(_ => { }), s.Resources);

    [Fact]
    public void TheTriggerTableIsTheSavedPoolWithItsHeads()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var world = Restore(s);
        var pool = world.Triggers.Pool;
        for (var node = 0; node < GameWorld.TriggerCapacity; node++)
        {
            // the entry and chunk words are the decoded script references (DecodedTriggersNameTheirScriptsEntries)
            var at = node * TriggerTable.NodeSize;
            Assert.Equal(s.Bank.Blocks[37].AsSpan(at + 4, TriggerTable.NodeSize - 4).ToArray(), pool.Slice(at + 4, TriggerTable.NodeSize - 4).ToArray());
        }
        Assert.Equal(Word(s.Bank, 50), world.Triggers.FreeHead);
        var lists = Enum.GetValues<TriggerList>().Order().ToArray();
        for (var i = 0; i < lists.Length; i++)
        {
            Assert.Equal(Word(s.Bank, 51 + i), world.Triggers.Head(lists[i]));
        }
    }

    [Fact]
    public void DecodedTriggersNameTheirScriptsEntries()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var world = Restore(s);
        var saved = new TriggerTable((byte[])s.Bank.Blocks[37].Clone(), Word(s.Bank, 50), new Dictionary<TriggerList, short>());
        // the arena master's talk trigger is saved as GPLI reference 10 of GPL 4; it runs GPL 4 from offset 1 (its ShowPicture)
        var node = world.Triggers.MatchKey(TriggerList.Talk, (short)world.Objects.ReadField(318, 72));
        Assert.NotEqual(TriggerTable.End, node);
        Assert.Equal(((short)4, (ushort)10), saved.Script(node));
        Assert.Equal(((short)4, (ushort)1), world.Triggers.Script(node));
    }

    [Fact]
    public void TheRegistersAreTheSavedValues()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var world = Restore(s);
        Assert.Equal(Word(s.Bank, 43), world.Registers.Mode);
        Assert.Equal(BinaryPrimitives.ReadInt32LittleEndian(s.Bank.Blocks[38]), world.Registers.Money);
        Assert.Equal(BinaryPrimitives.ReadInt32LittleEndian(s.Bank.Blocks[39]), world.Registers.Time);
        Assert.Equal(Word(s.Bank, 45), world.Registers.SelectedActor);
        Assert.Equal(Word(s.Bank, 46), world.Registers.EventActor);
        Assert.Equal(Word(s.Bank, 47), world.Registers.Target);
        Assert.Equal(Word(s.Bank, 48), world.Registers.SecondTarget);
        Assert.Equal(Word(s.Bank, 49), world.Registers.Reference);
        Assert.Equal(Word(s.Bank, 44), world.Registers.RegionContext);
    }

    [Fact]
    public void TheOrderHeadAndTheFreeListsAreTheSavedWords()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var world = Restore(s);
        var lists = world.Resolver.FreeLists;
        Assert.Equal(Word(s.Bank, 11), world.Orders.Head);
        Assert.Equal(Word(s.Bank, 10), lists.Head(CatalogList.OrderSlots));
        Assert.Equal(Word(s.Bank, 14), lists.Head(CatalogList.Reserved));
        Assert.Equal(Word(s.Bank, 12), lists.Head(CatalogList.Actors));
        Assert.Equal(Word(s.Bank, 13), world.Objects.FreeItemRecord);
        Assert.Equal(Word(s.Bank, 16), lists.Count(CatalogList.Reserved));
        Assert.Equal(Word(s.Bank, 15), lists.Count(CatalogList.Actors));
    }

    // the diagnostic of oracle/contracts/loader/region02-load.json: one original observation of the save with the hash
    // it names, 40 s into the main loop. The words it shows equal to the saved ones are the restored ones too; the others (actor
    // and item free heads, the actors count, the time) the scripts running since have changed, not the scene rebuild: the
    // original's values at its restore return and after its whole load equal the saved ones (LoaderReplayTests)
    [Fact]
    public void TheValuesTheOriginalKeepsAtItsFirstMainLoopPassAreTheRestoredOnes()
    {
        var contract = Ancestor(Path.Combine("oracle", "contracts", "loader", "region02-load.json"))
            ?? Ancestor(Path.Combine("oracle", "contracts", "loader", "region02-load.json"));
        var save = TestInputs.Save("region02-contract.SAV");
        var game = GameDirectory.Locate();
        if (contract is null || save is null || game is null || !File.Exists(Path.Combine(game, "SEGOBJEX.GFF")))
        {
            return;
        }
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(contract));
        var bytes = File.ReadAllBytes(save);
        if (Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) != json.RootElement.GetProperty("save_sha256").GetString())
        {
            return;
        }
        var bank = SaveGame.Read(GffArchive.Parse(bytes)).Banks[0];
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF")));
        var region = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, $"RGN{SavedWorld.RegionNumber(bank):X2}.GFF")));
        var resources = new GameResources(GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF"))));
        var world = SavedWorld.Restore(bank, gpl, region, new WorldRegisters(), new LoggedScriptWorld(_ => { }), resources);
        var lists = world.Resolver.FreeLists;
        var triggerLists = Enum.GetValues<TriggerList>().Order().ToArray();
        var checkedFields = 0;
        foreach (var field in json.RootElement.GetProperty("fields").EnumerateArray())
        {
            var block = field.GetProperty("save_block").GetInt32();
            var saved = field.GetProperty("saved_value").GetInt32();
            // the restore returns the saved word in every case; where the original still shows it later, the contract agrees
            int restored = block switch
            {
                10 => lists.Head(CatalogList.OrderSlots),
                11 => world.Orders.Head,
                12 => lists.Head(CatalogList.Actors),
                13 => world.Objects.FreeItemRecord,
                14 => lists.Head(CatalogList.Reserved),
                15 => lists.Count(CatalogList.Actors),
                16 => lists.Count(CatalogList.Reserved),
                38 => world.Registers.Money,
                39 => world.Registers.Time,
                43 => world.Registers.Mode,
                50 => world.Triggers.FreeHead,
                >= 51 and <= 60 => world.Triggers.Head(triggerLists[block - 51]),
                _ => throw new InvalidOperationException($"the contract names block {block}"),
            };
            Assert.True(restored == saved, $"{field.GetProperty("field").GetString()}: restored {restored}, saved {saved}");
            if (field.GetProperty("equal_after_load").GetBoolean())
            {
                Assert.Equal(field.GetProperty("loaded_value").GetInt32(), restored);
            }
            checkedFields++;
        }
        Assert.Equal(21, checkedFields);
    }

    [Fact]
    public void TheSavedFreeListsAreWalkableAndFreeHandlesHaveNoKind()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var world = Restore(s);
        foreach (var list in new[] { CatalogList.OrderSlots, CatalogList.Reserved, CatalogList.Actors })
        {
            var seen = new HashSet<int>();
            for (int handle = world.Resolver.FreeLists.Head(list); handle != ObjectStore.NoObject; handle = world.Objects.Entry(handle).Index)
            {
                Assert.True(seen.Add(handle), $"list {list} loops at {handle}");
                Assert.Equal(ObjectKind.None, world.Objects.Entry(handle).Kind);
            }
        }
    }

    [Fact]
    public void EveryVisibleActorIsBuiltAgainAndKeepsItsSavedBytes()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var saved = (byte[])s.Bank.Blocks[SavedWorld.Actors].Clone();
        var world = Restore(s);
        var visible = 0;
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            var before = saved.AsSpan(actor * ActorTable.RecordSize, ActorTable.RecordSize);
            if (BinaryPrimitives.ReadInt16LittleEndian(before[1..]) == -1)
            {
                continue;
            }
            visible++;
            var after = world.Actors.RecordBytes(actor);
            foreach (var kept in new[] { 0, 7, 8, 14, 17, 20, 23 })
            {
                Assert.True(before[kept] == after[kept], $"actor {actor} byte {kept}: saved {before[kept]:X2}, restored {after[kept]:X2}");
            }
            Assert.Equal(BinaryPrimitives.ReadInt16LittleEndian(before[9..]) - (sbyte)before[7],
                BinaryPrimitives.ReadInt16LittleEndian(after[3..]));                    // the sprite origin follows the cached position
            Assert.Equal(-1, BinaryPrimitives.ReadInt16LittleEndian(after[15..]));       // the bitmap cache index is invalidated
            Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(after[28..]));
        }
        Assert.True(visible > 0);
        Assert.Equal(visible, Enumerable.Range(0, ActorTable.Capacity).Count(a => world.Actors.VisibleIndex(a) != -1));
    }

    [Fact]
    public void TheItemRecordsSecondWordsAreCleared()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var world = Restore(s);
        var items = world.Objects.Pool(ObjectKind.Item)!;
        for (var index = 0; index < items.Length / 21; index++)
        {
            Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(items.AsSpan(index * 21 + 12)));
        }
    }

    [Fact]
    public void AttachKeepsSavedListsAndRebuildsOnlyWhereNothingWasSaved()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var restored = SavedWorld.Read(s.Bank, s.Gpl, s.Region, new WorldRegisters(), new LoggedScriptWorld(_ => { }));
        Assert.True(restored.Resolver.FreeLists.Restored);
        var item = restored.Objects.FreeItemRecord;
        var actors = restored.Resolver.FreeLists.Head(CatalogList.Actors);
        ActorCreationServices.Attach(restored, s.Resources);
        Assert.Equal(actors, restored.Resolver.FreeLists.Head(CatalogList.Actors));
        Assert.Equal(item, restored.Objects.FreeItemRecord);

        var blocks = new Dictionary<int, byte[]>(s.Bank.Blocks);
        foreach (var block in new[] { 10, 12, 13, 14, 15, 16 })
        {
            blocks.Remove(block);
        }
        var unsaved = SavedWorld.Read(new SaveBank(0, blocks), s.Gpl, s.Region, new WorldRegisters(), new LoggedScriptWorld(_ => { }));
        Assert.False(unsaved.Resolver.FreeLists.Restored);
        ActorCreationServices.Attach(unsaved, s.Resources);
        Assert.NotEqual(ObjectStore.NoObject, unsaved.Resolver.FreeLists.Head(CatalogList.Actors));
    }

    [Fact]
    public void ASaveWithoutTheEngineBlocksLoadsWithEmptyTriggersAndTheDerivedHead()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var blocks = new Dictionary<int, byte[]>(s.Bank.Blocks);
        foreach (var block in new[] { 11, 37, 38, 39, 43, 50 })
        {
            blocks.Remove(block);
        }
        var world = SavedWorld.Read(new SaveBank(0, blocks), s.Gpl, s.Region, new WorldRegisters(), new LoggedScriptWorld(_ => { }));
        Assert.Equal(0, world.Triggers.FreeHead);
        Assert.Equal(0, world.Registers.Money);
    }

    // the numbered-save wrapper sets DS:1168 to 1 and clears it when a visible actor has the flag 0x80 (exe 0x69218, matched C)
    [Fact]
    public void TheWrapperSetsPlaceFollowersFromTheVisibleActorsFlags()
    {
        if (Load() is not { } s)
        {
            return;
        }
        var world = Restore(s);
        var expected = true;
        for (var index = 0; index < world.Resolver.Visible.Count; index++)
        {
            var owner = world.Resolver.Visible.Owner(index);
            if ((uint)owner < ActorTable.Capacity && (world.Actors.RecordBytes(owner)[0] & 0x80) != 0)
            {
                expected = false;
            }
        }
        Assert.Equal(expected, world.PlaceFollowers);
    }
}
