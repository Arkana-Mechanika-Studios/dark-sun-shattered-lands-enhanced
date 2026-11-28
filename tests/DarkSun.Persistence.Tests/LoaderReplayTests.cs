using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Persistence.Tests;

/// <summary>
/// Replays the original's save restore (oracle/contracts/loader, the maintainers' notes (not published)): the world at the return of
/// save_restore_bank (exe 0x69287, the "bank-return" stage of each dsun.world-restore.v1 contract) against
/// <see cref="SavedWorld.RestoreBank"/>, every projected cell; the actor builder's 50 (party) or 4 (region 2) calls against the
/// builder cases; the save blocks the loader bindings name against the restored values; the wrapper's own pass against the
/// post-load events. A contract whose save or the game is not at hand is reported not replayable (never counted as passing):
/// the tests write what ran to the test output, and DSUN_REQUIRE_REPLAY=1 makes a missing input fail.
/// </summary>
// orig: save_restore_bank exe 0x68DDE, save_copy_from_disk exe 0x69218; tests for the loader (SavedWorld, LoadRebuild)
public sealed class LoaderReplayTests(ITestOutputHelper output)
{
    private const int RegionSaveSlot = 0;

    // the six dsun.world-restore.v1 contracts with a bank-return stage: file, and the save file their hash names
    public static TheoryData<string> WorldContracts =>
    [
        "party-restore-rebuild.json", "party-gate-click.json", "party-npc-click.json", "party-open-ground.json",
        "region02-restore-rebuild.json", "region02-after-load.json",
        "seed-party-restore-rebuild.json",   // its save (hash 58c06887...) is not in the project: reported not replayable
    ];

    private sealed record Inputs(JsonDocument Contract, SaveBank Bank, GffArchive Gpl, GffArchive? Region, GameResources Resources);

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

    private static string? Contract(string name) =>
        Ancestor(Path.Combine("oracle", "contracts", "loader", name)) ?? Ancestor(Path.Combine("oracle", "contracts", "loader", name));

    // the save a contract names by hash: the lockstep party save (the maintainers' saved game SAVE01.SAV (not published), or DSUN_LOCKSTEP_SAVE), or the
    // region 2 save (the maintainers' saved game region02-contract.SAV (not published): a copy of the recording track's capture data/SAVE01.SAV with the same hash)
    private static string? SaveFor(string sha256)
    {
        var candidates = new List<string?>
        {
            Environment.GetEnvironmentVariable("DSUN_LOCKSTEP_SAVE"),
            TestInputs.Save("SAVE01.SAV"),
            TestInputs.Save("region02-contract.SAV"),
        };
        return candidates.Where(c => c is { Length: > 0 } && File.Exists(c))
            .FirstOrDefault(c => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(c!))) == sha256);
    }

    private static Inputs? Load(string contractName, out string reason)
    {
        reason = "";
        var path = Contract(contractName);
        var game = GameDirectory.Locate();
        if (path is null || game is null || !File.Exists(Path.Combine(game, "SEGOBJEX.GFF")))
        {
            reason = "contract or game not at hand";
            return null;
        }
        var contract = JsonDocument.Parse(File.ReadAllText(path));
        var hash = contract.RootElement.GetProperty("save_sha256").GetString()!;
        if (SaveFor(hash) is not { } save)
        {
            reason = $"no save with hash {hash[..8]}";
            return null;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))).Banks[RegionSaveSlot];
        var regionFile = Path.Combine(game, $"RGN{SavedWorld.RegionNumber(bank):X2}.GFF");
        return new Inputs(contract, bank, GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF"))),
            File.Exists(regionFile) ? GffArchive.Parse(File.ReadAllBytes(regionFile)) : null,
            new GameResources(GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")))));
    }

    private bool Available(string contract, out Inputs inputs)
    {
        inputs = Load(contract, out var reason)!;
        if (inputs is not null)
        {
            return true;
        }
        output.WriteLine($"NOT REPLAYABLE {contract}: {reason}");
        Assert.False(Environment.GetEnvironmentVariable("DSUN_REQUIRE_REPLAY") == "1", $"{contract}: {reason}");
        return false;
    }

    // the world at the bank return, with the registers in the shared cells
    private static (GameWorld World, ActorBuilder Builder) AtBankReturn(Inputs i)
    {
        var world = SavedWorld.RestoreBank(i.Bank, i.Gpl, i.Region, new WorldRegisters(), new LoggedScriptWorld(_ => { }), i.Resources, out var builder);
        return (world, builder);
    }

    private static long Int(JsonElement e) => e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var v) ? v : throw new InvalidDataException(e.ToString());

    /// <summary>The cells of a stage that the C# world holds, compared; each mismatch is "cell: original, C#".</summary>
    private static List<string> Compare(JsonElement stage, GameWorld world, int savedRegion, out int cells)
    {
        var diffs = new List<string>();
        var count = 0;
        void Check(string cell, long original, long actual)
        {
            count++;
            if (original != actual)
            {
                diffs.Add($"{cell}: original {original}, C# {actual}");
            }
        }
        var lists = world.Resolver.FreeLists;
        Check("active_order_head", Int(stage.GetProperty("active_order_head")), world.Orders.Head);
        var free = stage.GetProperty("free_lists").EnumerateArray().Select(Int).ToArray();
        Check("free_lists[0]", free[0], lists.Head(CatalogList.OrderSlots));
        Check("free_lists[1]", free[1], lists.Head(CatalogList.Reserved));
        Check("free_lists[2]", free[2], lists.Head(CatalogList.Actors));
        Check("free_lists[3]", free[3], world.Objects.FreeItemRecord);
        var counts = stage.GetProperty("catalog_counts").EnumerateArray().Select(Int).ToArray();
        Check("catalog_counts[0]", counts[0], lists.Count(CatalogList.Reserved));
        Check("catalog_counts[1]", counts[1], lists.Count(CatalogList.Actors));
        Check("mode", Int(stage.GetProperty("mode")), world.Registers.Mode);
        Check("selected", Int(stage.GetProperty("selected")), world.Registers.SelectedActor);
        Check("other", Int(stage.GetProperty("other")), world.Registers.EventActor);
        Check("region", Int(stage.GetProperty("region")), savedRegion);
        Check("visible_count", Int(stage.GetProperty("visible_count")), world.Resolver.Visible.Count);

        foreach (var actor in stage.GetProperty("actors").EnumerateArray())
        {
            var index = (int)Int(actor.GetProperty("index"));
            var record = world.Actors.Records[(index * ActorTable.RecordSize)..];
            foreach (var (field, (offset, width, signed)) in WorldFieldTables.ActorFields)
            {
                Check($"actor_{index}_{field}", Int(actor.GetProperty(field)), WorldFieldTables.Read(record[offset..], width, signed));
            }
        }
        foreach (var order in stage.GetProperty("orders").EnumerateArray())
        {
            var index = (int)Int(order.GetProperty("index"));
            var record = world.Orders.Records[(index * OrderTable.RecordSize)..];
            foreach (var (field, offset, width, signed) in WorldFieldTables.CanonicalOrderFields)
            {
                Check($"order_{index}_{field}", Int(order.GetProperty(field)), WorldFieldTables.Read(record[offset..], width, signed));
            }
        }
        foreach (var path in stage.GetProperty("paths").EnumerateArray())
        {
            var index = (int)Int(path.GetProperty("index"));
            var record = world.Paths.Record(index);
            var steps = path.GetProperty("steps").EnumerateArray().Select(Int).ToArray();
            for (var j = 0; j < steps.Length; j++)
            {
                Check($"path_{index}_step_{j}", steps[j], (sbyte)record[j]);
            }
            Check($"path_{index}_cursor", Int(path.GetProperty("cursor")), record[16]);
            Check($"path_{index}_direction", Int(path.GetProperty("direction")), (sbyte)record[17]);
            var tail = path.GetProperty("tail").EnumerateArray().Select(Int).ToArray();
            for (var j = 0; j < tail.Length; j++)
            {
                Check($"path_{index}_tail_{j}", tail[j], record[18 + j]);
            }
        }
        var visible = world.Resolver.Visible;
        foreach (var row in stage.GetProperty("visible").EnumerateArray())
        {
            var index = (int)Int(row.GetProperty("index"));
            var record = visible.Get(index);
            Check($"visible_{index}_x", Int(row.GetProperty("x")), record.X);
            Check($"visible_{index}_y", Int(row.GetProperty("y")), record.Y);
            Check($"visible_{index}_z", Int(row.GetProperty("z")), record.Z);
            Check($"visible_{index}_flags", Int(row.GetProperty("flags")), record.Flags);
            Check($"visible_{index}_actor", Int(row.GetProperty("actor")), record.Owner);
        }
        if (stage.TryGetProperty("catalog", out var catalog))
        {
            var bytes = world.Objects.Catalog;
            foreach (var row in catalog.EnumerateArray())
            {
                var index = (int)Int(row.GetProperty("index"));
                Check($"catalog_{index}_kind", Int(row.GetProperty("kind")), bytes[index * 3]);
                Check($"catalog_{index}_pool_index", Int(row.GetProperty("pool_index")), BinaryPrimitives.ReadInt16LittleEndian(bytes[(index * 3 + 1)..]));
            }
        }
        // the guest cells the party contracts of the click scenes record: neither is in a save block; the guest joined word 3972:000A
        // and the handle DS:179E keep the values the world starts with
        if (stage.TryGetProperty("party_guest_handle", out var guestHandle))
        {
            Check("party_guest_handle", Int(guestHandle), world.Objects.Party.GuestHandle);
            Check("party_guest_joined", Int(stage.GetProperty("party_guest_joined")), world.Objects.Party.GuestJoined ? 1 : 0);
        }
        cells = count;
        return diffs;
    }

    [Theory]
    [MemberData(nameof(WorldContracts))]
    public void TheWorldAtTheBankReturnIsTheOriginals(string contract)
    {
        if (!Available(contract, out var i))
        {
            return;
        }
        var (world, _) = AtBankReturn(i);
        var stage = i.Contract.RootElement.GetProperty("stages").GetProperty("bank-return");
        var diffs = Compare(stage, world, SavedWorld.RegionNumber(i.Bank), out var cells);
        // game time: the original's timer keeps running after the block is read (the callback adds one to name 0x29 every 64 ticks
        // when it may, the maintainers' notes (not published)), so the observation is the saved time plus the ticks since the block was read: at most
        // those between the copy's entry and the bank return, /64 rounded up (the party save's 50 builder calls take ~20 game time)
        var savedTime = BinaryPrimitives.ReadInt32LittleEndian(i.Bank.Blocks[39]);
        var observed = Int(stage.GetProperty("game_time"));
        var entry = i.Contract.RootElement.GetProperty("stages").GetProperty("copy-entry");
        var ticks = Int(stage.GetProperty("clock")) - Int(entry.GetProperty("clock"));
        Assert.InRange(observed - savedTime, 0, (ticks + 63) / 64);
        output.WriteLine($"{contract}: {cells} cells compared; game_time saved {savedTime}, observed {observed} ({ticks} ticks since the copy's entry)");
        foreach (var group in diffs.GroupBy(d => string.Concat(d.TakeWhile(c => !char.IsDigit(c)).Concat(d.SkipWhile(c => !char.IsDigit(c)).SkipWhile(char.IsDigit)).TakeWhile(c => c != ':'))))
        {
            output.WriteLine($"  {group.Count()} x {group.Key}: e.g. {group.First()}");
        }
        Assert.Empty(diffs);
    }

    // the original's trigger pool in a world_stops capture (the first 64 nodes, free head and list heads at an AttackList call),
    // whose session loaded the region 2 save and then ran scripts. Case 012 runs when the free head is still the load-time one
    // (44), so no node was allocated since; every list head word and node the scripts did not touch is the decoded load
    [Fact]
    public void TheDecodedTriggerNodesAreTheOriginalsAfterItsLoad()
    {
        if (!Available("region02-restore-rebuild.json", out var i))
        {
            return;
        }
        var root = Path.GetDirectoryName(Contract("region02-restore-rebuild.json"))!;
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "..", "world_stops", "cases", "0b946.json")));
        using var values = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "..", "world_stops", "values.json")));
        long[] Array(JsonElement state, string field)
        {
            var entry = values.RootElement.GetProperty("values").GetProperty(state.GetProperty(field).GetProperty("value").GetString()!);
            var array = new long[entry.GetProperty("length").GetInt32()];
            System.Array.Fill(array, entry.GetProperty("default").GetInt64());
            foreach (var pair in entry.GetProperty("set").EnumerateArray())
            {
                array[pair[0].GetInt32()] = pair[1].GetInt64();
            }
            return array;
        }
        var c = fixture.RootElement.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("id").GetString() == "012").GetProperty("input");
        var (world, _) = AtBankReturn(i);
        var pool = Array(c, "trigger_pool_first_64").Select(x => (byte)x).ToArray();
        var differing = new List<string>();
        for (var node = 0; node < 64; node++)
        {
            var original = pool.AsSpan(node * TriggerTable.NodeSize, TriggerTable.NodeSize);
            var decoded = world.Triggers.Pool.Slice(node * TriggerTable.NodeSize, TriggerTable.NodeSize);
            if (!original.SequenceEqual(decoded))
            {
                differing.Add($"node {node}: original {Convert.ToHexString(original)}, C# {Convert.ToHexString(decoded)}");
            }
        }
        output.WriteLine($"trigger nodes 0..63: {64 - differing.Count} equal, {differing.Count} differ");
        foreach (var d in differing.Take(10))
        {
            output.WriteLine("  " + d);
        }
        Assert.Equal(c.GetProperty("trigger_free_head").GetInt32(), world.Triggers.FreeHead);
        Assert.Empty(differing);
    }

    // the actor builder's calls during the restore: the arguments of each call the original made (50 on the
    // party save, 4 on the region 2 save), the record at its entry (the saved one), the record at the bank return
    [Theory]
    [InlineData("party-restore-rebuild.json")]
    [InlineData("party-gate-click.json")]
    [InlineData("party-npc-click.json")]
    [InlineData("party-open-ground.json")]
    [InlineData("region02-restore-rebuild.json")]
    [InlineData("region02-after-load.json")]
    [InlineData("seed-party-restore-rebuild.json")]
    public void TheBuilderIsCalledAsTheOriginalCalledIt(string contract)
    {
        if (!Available(contract, out var i))
        {
            return;
        }
        var calls = new List<LoadRebuild.BuilderCall>();
        var saved = (byte[])i.Bank.Blocks[SavedWorld.Actors].Clone();
        var world = SavedWorld.RestoreBank(i.Bank, i.Gpl, i.Region, new WorldRegisters(), new LoggedScriptWorld(_ => { }), i.Resources, out _, calls);
        var cases = i.Contract.RootElement.GetProperty("cases").EnumerateArray().ToArray();
        Assert.Equal(cases.Length, calls.Count);
        var diffs = new List<string>();
        for (var n = 0; n < cases.Length; n++)
        {
            var words = cases[n].GetProperty("call").GetProperty("argument_words").EnumerateArray().Select(Int).ToArray();
            var call = calls[n];
            long[] ours = [call.Template, call.VisibleIndex, call.Actor, call.PlacementClass, 0];
            if (!words.SequenceEqual(ours))
            {
                diffs.Add($"call {n}: arguments original [{string.Join(",", words)}], C# [{string.Join(",", ours)}]");
            }
            Assert.NotEqual(-1, call.Result);
            var actor = (int)words[2];
            foreach (var (key, record) in new[] { ("actor_before", saved.AsSpan(actor * ActorTable.RecordSize, ActorTable.RecordSize).ToArray()),
                ("actor_after_restore", world.Actors.RecordBytes(actor).ToArray()) })
            {
                var original = cases[n].GetProperty(key);
                foreach (var (field, (offset, width, signed)) in WorldFieldTables.ActorFields)
                {
                    if (Int(original.GetProperty(field)) != WorldFieldTables.Read(record.AsSpan(offset), width, signed))
                    {
                        diffs.Add($"call {n} {key} actor {actor} {field}: original {Int(original.GetProperty(field))}, C# {WorldFieldTables.Read(record.AsSpan(offset), width, signed)}");
                    }
                }
            }
        }
        output.WriteLine($"{contract}: {cases.Length} builder calls, {diffs.Count} differences");
        Assert.Empty(diffs);
        Assert.Equal(calls.Count, Enumerable.Range(0, ActorTable.Capacity).Count(a => BinaryPrimitives.ReadInt16LittleEndian(saved.AsSpan(a * ActorTable.RecordSize + 1)) != -1));
    }

    // the scalar cells of the loader bindings (loader.py): every saved block the loader reads, its saved value and the value the
    // original holds at the bank return (region02-restore-return.json) or at the return of the whole disk load
    // (region02-event-load.json "loaded_bindings", which also names the registers 0x21..0x28 and 0x2B)
    [Theory]
    [InlineData("region02-restore-return.json", "bank-return")]
    [InlineData("region02-event-load.json", "")]
    public void TheBoundScalarsHoldTheSavedValues(string contract, string stage)
    {
        if (!Available(contract, out var i))
        {
            return;
        }
        var fields = stage == "" ? i.Contract.RootElement.GetProperty("loaded_bindings")
            : i.Contract.RootElement.GetProperty("stages").EnumerateArray().First(s => s.GetProperty("stage").GetString() == stage).GetProperty("fields");
        var world = stage == "" ? SavedWorld.Restore(i.Bank, i.Gpl, i.Region, new WorldRegisters(), new LoggedScriptWorld(_ => { }), i.Resources)
            : AtBankReturn(i).World;
        var lists = world.Resolver.FreeLists;
        var triggerLists = Enum.GetValues<TriggerList>().Order().ToArray();
        var checkedFields = 0;
        foreach (var field in fields.EnumerateArray())
        {
            var block = (int)Int(field.GetProperty("save_block"));
            var saved = Int(field.GetProperty("saved_value"));
            var original = Int(field.GetProperty("loaded_value"));
            long restored = block switch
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
                40 => world.Registers.EventX,
                41 => world.Registers.EventY,
                42 => world.Registers.EventZ,
                43 => world.Registers.Mode,
                44 => world.Registers.RegionContext,
                45 => world.Registers.SelectedActor,
                46 => world.Registers.EventActor,
                47 => world.Registers.Target,
                48 => world.Registers.SecondTarget,
                49 => world.Registers.Reference,
                50 => world.Triggers.FreeHead,
                >= 51 and <= 60 => world.Triggers.Head(triggerLists[block - 51]),
                _ => throw new InvalidOperationException($"the contract names block {block}"),
            };
            Assert.True(saved == original, $"{field.GetProperty("field").GetString()}: saved {saved}, original {original}");
            Assert.True(restored == original, $"{field.GetProperty("field").GetString()}: original {original}, C# {restored}");
            checkedFields++;
        }
        output.WriteLine($"{contract}: {checkedFields} bound scalars equal in the original and the C#");
        Assert.Equal(stage == "" ? 30 : 21, checkedFields);
    }
}
