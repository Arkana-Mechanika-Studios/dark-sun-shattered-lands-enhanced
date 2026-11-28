using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The bank cells of the travel cases (the maintainers' notes (not published), part "rbanks"). At the case's first save_serialize_bank_return the checkpoint holds the outgoing
/// arena as the original's bank writer sees it: the world takes those cells, the bank serializer writes bank 42, and the blocks must hold them (actors, orders,
/// catalog, items, visible records and count, the list words). In whitesands-return-arena-bank the return into region 42 restores that bank
/// (save_restore_bank_return): a world that was not in the arena restores it through <see cref="RegionBanks"/> and must equal the checkpoint's cells.
/// What the bank does not hold (the party's removal before the write, the fresh build of a region without a bank, the scene) belongs to the transition (rtrans)
/// and is not compared here.
/// </summary>
public sealed class TravelRbanksReplayTests(ITestOutputHelper output)
{
    private static readonly (string Name, int Offset, int Width, bool Signed)[] ItemFields =
    [
        ("external_id", 0, 2, true), ("quantity_or_counter", 2, 2, true), ("next_item", 4, 2, true), ("value", 6, 2, true), ("pack", 8, 2, true),
        ("template_index", 10, 2, true), ("icon", 12, 2, true), ("counter", 14, 1, true), ("context", 15, 1, false), ("priority", 16, 1, false),
        ("position", 17, 1, true), ("name_link", 18, 2, true), ("tail", 20, 1, true),
    ];

    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private sealed record Ready(Step6Case Case, CombatInputWorld World, string Folder, GffArchive Gpl, GameResources Resources);

    private Ready? Open(string file)
    {
        var folder = GameDirectory.Locate();
        var save = Save();
        if (folder is null || save is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")))
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return null;
        }
        var (c, reason) = Step6Case.Travel(file, folder, save);
        if (c is null)
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, {reason}");
            return null;
        }
        var world = CombatInputWorld.Build(folder, save, c.States[0], c.Root["load_segment"]!.GetValue<int>());
        var resources = new GameResources(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "SEGOBJEX.GFF"))),
            GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "RESOURCE.GFF"))));
        return new Ready(c, world, folder, GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))), resources);
    }

    private RegionBanks Banks(Ready r) => new(SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(Save()!))), r.Gpl,
        region => File.Exists(Path.Combine(r.Folder, $"RGN{region:X2}.GFF")) ? GffArchive.Parse(File.ReadAllBytes(Path.Combine(r.Folder, $"RGN{region:X2}.GFF"))) : null,
        r.Resources);

    private static long Int(JsonNode? node) => node!.GetValue<long>();

    /// <summary>Writes the cells of the families the bank holds into the world (actors, catalog and combat through the shared overlay).</summary>
    private static void Apply(Ready r, JsonObject state)
    {
        var world = r.World.World;
        r.World.Apply(state);
        var records = world.Orders.Records.ToArray();
        foreach (var row in state["orders"]!.AsArray())
        {
            var at = (int)Int(row!["index"]) * OrderTable.RecordSize;
            foreach (var (name, offset, width, _) in WorldFieldTables.CanonicalOrderFields.Where(f => row.AsObject().ContainsKey(f.Name)))
            {
                Put(records.AsSpan(at + offset), width, Int(row[name]));
            }
        }
        var head = state["active_order_head"] is { } h ? (int)Int(h) : world.Orders.Head;
        world.Orders.Load(records, head);
        var visible = world.Resolver.Visible;
        foreach (var row in state["visible"]!.AsArray())
        {
            visible.Set((int)Int(row!["index"]), new VisibleRecord((ushort)Int(row["x"]), (ushort)Int(row["y"]), (sbyte)Int(row["z"]), (byte)Int(row["flags"]),
                (short)Int(row["actor"])));
        }
        visible.Count = (int)Int(state["visible_count"]);
        var pool = world.Objects.Pool(ObjectKind.Item)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Item);
        foreach (var row in state["items"]!.AsArray())
        {
            foreach (var (name, offset, width, _) in ItemFields)
            {
                Put(pool.AsSpan((int)Int(row!["index"]) * stride + offset), width, Int(row[name]));
            }
        }
        var free = state["free_lists"]!.AsArray().Select(x => (int)Int(x)).ToArray();
        var counts = state["catalog_counts"]!.AsArray().Select(x => (int)Int(x)).ToArray();
        world.Resolver.FreeLists.Restore((short)free[0], (short)free[1], (short)free[2], (short)counts[0], (short)counts[1]);
        world.Objects.FreeItemRecord = free[3];
    }

    private static void Put(Span<byte> at, int width, long value)
    {
        switch (width)
        {
            case 1: at[0] = (byte)value; break;
            case 2: BinaryPrimitives.WriteInt16LittleEndian(at, (short)value); break;
            default: BinaryPrimitives.WriteInt32LittleEndian(at, (int)value); break;
        }
    }

    // the cells of the rows a state names, read from record bytes
    private static void Rows(List<string> diffs, ref int compared, string family, JsonNode? rows, Func<int, ReadOnlySpan<byte>> record,
        IEnumerable<(string Name, int Offset, int Width, bool Signed)> fields, params string[] skip)
    {
        if (rows is not JsonArray array)
        {
            return;
        }
        foreach (var row in array)
        {
            var index = (int)Int(row!["index"]);
            foreach (var (name, offset, width, signed) in fields.Where(f => row.AsObject().ContainsKey(f.Name) && !skip.Contains(f.Name)))
            {
                compared++;
                var got = WorldFieldTables.Read(record(index)[offset..], width, signed);
                if (got != Int(row[name]))
                {
                    diffs.Add($"{family}[{index}].{name}: original {Int(row[name])}, C# {got}");
                }
            }
        }
    }

    private static IEnumerable<(string, int, int, bool)> Actor => WorldFieldTables.ActorFields.Select(f => (f.Key, f.Value.Offset, f.Value.Width, f.Value.Signed));

    private static void Scalars(List<string> diffs, ref int compared, JsonObject state, short head, short orderSlots, short reserved, short actors, int item,
        short reservedCount, short actorsCount, int visibleCount)
    {
        var count = 0;
        void Check(string cell, long want, long got)
        {
            count++;
            if (want != got)
            {
                diffs.Add($"{cell}: original {want}, C# {got}");
            }
        }
        if (state["active_order_head"] is { } h)
        {
            Check("active_order_head", Int(h), head);
        }
        var free = state["free_lists"]!.AsArray().Select(Int).ToArray();
        Check("free_lists[0]", free[0], orderSlots);
        Check("free_lists[1]", free[1], reserved);
        Check("free_lists[2]", free[2], actors);
        Check("free_lists[3]", free[3], item);
        var counts = state["catalog_counts"]!.AsArray().Select(Int).ToArray();
        Check("catalog_counts[0]", counts[0], reservedCount);
        Check("catalog_counts[1]", counts[1], actorsCount);
        Check("visible_count", Int(state["visible_count"]), visibleCount);
        compared += count;
    }

    private static short Word(byte[] block) => BinaryPrimitives.ReadInt16LittleEndian(block);

    /// <summary>The cells of a state that the blocks of a bank hold, compared with the blocks.</summary>
    private static List<string> AgainstBlocks(JsonObject state, SaveBank bank, out int compared)
    {
        var diffs = new List<string>();
        compared = 0;
        var b = bank.Blocks;
        Rows(diffs, ref compared, "actors", state["actors"], i => b[1].AsSpan(i * ActorTable.RecordSize, ActorTable.RecordSize), Actor);
        // the entries of the idle and visibility scripts are written as GPLI ids; the world's own are decoded (compared in the world check)
        Rows(diffs, ref compared, "orders", state["orders"], i => b[2].AsSpan(i * OrderTable.RecordSize, OrderTable.RecordSize),
            WorldFieldTables.CanonicalOrderFields, "idle_entry", "visible_entry");
        Rows(diffs, ref compared, "items", state["items"], i => b[7].AsSpan(i * 21, 21), ItemFields);
        foreach (var row in state["catalog"]!.AsArray())
        {
            var index = (int)Int(row!["index"]);
            if (row.AsObject().ContainsKey("kind"))
            {
                compared++;
                if (b[3][index * 3] != Int(row["kind"]))
                {
                    diffs.Add($"catalog[{index}].kind: original {Int(row["kind"])}, C# {b[3][index * 3]}");
                }
            }
            if (row.AsObject().ContainsKey("pool_index"))
            {
                compared++;
                var got = BinaryPrimitives.ReadInt16LittleEndian(b[3].AsSpan(index * 3 + 1));
                if (got != Int(row["pool_index"]))
                {
                    diffs.Add($"catalog[{index}].pool_index: original {Int(row["pool_index"])}, C# {got}");
                }
            }
        }
        var count = (int)Int(state["visible_count"]);
        compared++;
        if (b[8].Length != count * 8)
        {
            diffs.Add($"block 8 length: original {count * 8}, C# {b[8].Length}");
        }
        foreach (var row in state["visible"]!.AsArray())
        {
            var index = (int)Int(row!["index"]);
            if ((index + 1) * 8 > b[8].Length)
            {
                continue;
            }
            var at = b[8].AsSpan(index * 8);
            (string, long, long)[] cells =
            [("x", Int(row["x"]), BinaryPrimitives.ReadUInt16LittleEndian(at)), ("y", Int(row["y"]), BinaryPrimitives.ReadUInt16LittleEndian(at[2..])),
             ("z", Int(row["z"]), (sbyte)at[4]), ("flags", Int(row["flags"]), at[5]), ("actor", Int(row["actor"]), BinaryPrimitives.ReadInt16LittleEndian(at[6..]))];
            foreach (var (name, want, got) in cells)
            {
                compared++;
                if (want != got)
                {
                    diffs.Add($"visible[{index}].{name}: original {want}, C# {got}");
                }
            }
        }
        // block 10 order-slot head, 11 active order head, 12 actors head, 13 item head, 14 reserved head, 15 actors count, 16 reserved count
        Scalars(diffs, ref compared, state, Word(b[11]), Word(b[10]), Word(b[14]), Word(b[12]), Word(b[13]), Word(b[16]), Word(b[15]), count);
        return diffs;
    }

    /// <summary>The cells of a state that a world holds, compared with the world (the checkpoint's cells for the families the bank restores).</summary>
    private List<string> AgainstWorld(Ready r, JsonObject state, out int compared)
    {
        var world = r.World.World;
        var diffs = r.World.Differences(state, only: ["actors", "catalog", "combat"]);
        compared = r.World.Compared;
        Rows(diffs, ref compared, "orders", state["orders"], i => world.Orders.Records.Slice(i * OrderTable.RecordSize, OrderTable.RecordSize), WorldFieldTables.CanonicalOrderFields);
        var items = world.Objects.Pool(ObjectKind.Item)!;
        Rows(diffs, ref compared, "items", state["items"], i => items.AsSpan(i * 21, 21), ItemFields);
        var visible = world.Resolver.Visible;
        foreach (var row in state["visible"]!.AsArray())
        {
            var index = (int)Int(row!["index"]);
            var v = visible.Get(index);
            (string, long, long)[] cells =
            [("x", Int(row["x"]), v.X), ("y", Int(row["y"]), v.Y), ("z", Int(row["z"]), v.Z), ("flags", Int(row["flags"]), v.Flags), ("actor", Int(row["actor"]), v.Owner)];
            foreach (var (name, want, got) in cells)
            {
                compared++;
                if (want != got)
                {
                    diffs.Add($"visible[{index}].{name}: original {want}, C# {got}");
                }
            }
        }
        var lists = world.Resolver.FreeLists;
        Scalars(diffs, ref compared, state, world.Orders.Head, lists.Head(CatalogList.OrderSlots), lists.Head(CatalogList.Reserved), lists.Head(CatalogList.Actors),
            world.Objects.FreeItemRecord, lists.Count(CatalogList.Reserved), lists.Count(CatalogList.Actors), visible.Count);
        return diffs;
    }

    [Theory]
    [InlineData("arena-to-whitesands.json")]
    [InlineData("whitesands-return-arena-bank.json")]
    public void TheOutgoingArenaBankHoldsTheCheckpointsCells(string file)
    {
        if (Open(file) is not { } r)
        {
            return;
        }
        var serialize = r.Case.Checkpoint("save_serialize_bank_return");
        var state = r.Case.States[serialize];
        Apply(r, state);
        var world = r.World.World;
        var banks = Banks(r);
        Assert.True(banks.Serialize(world, 42));
        var diffs = AgainstBlocks(state, banks.Working.Banks[42], out var compared);
        output.WriteLine($"{file}: bank 42 written at checkpoint {serialize}: {compared} cells compared, {diffs.Count} differ");
        foreach (var d in diffs.Take(40))
        {
            output.WriteLine("  " + d);
        }
        Assert.Empty(diffs);
        // the references are decoded again in the world after the write (the original decodes after its write): its cells are the checkpoint's
        var after = AgainstWorld(r, state, out var comparedWorld);
        output.WriteLine($"  the world after the write: {comparedWorld} cells compared, {after.Count} differ");
        foreach (var d in after.Take(40))
        {
            output.WriteLine("  " + d);
        }
        Assert.Empty(after);
        Assert.Equal(16, banks.Working.Banks[42].Blocks.Count);
    }

    [Fact]
    public void TheReturnIntoTheArenaRestoresTheSavedBank()
    {
        const string file = "whitesands-return-arena-bank.json";
        if (Open(file) is not { } r)
        {
            return;
        }
        var outgoing = r.Case.States[r.Case.Checkpoint("save_serialize_bank_return")];
        Apply(r, outgoing);
        var banks = Banks(r);
        Assert.True(banks.Serialize(r.World.World, 42));
        // the second restore of the case is the return into region 42
        var restore = r.Case.Checkpoints.Select((c, i) => (c, i)).Where(x => x.c!["boundary"]!.GetValue<string>() == "save_restore_bank_return").Skip(1).First().i;
        var want = r.Case.States[restore];
        Assert.Equal(42, (int)Int(want["region"]));
        // a world that is somewhere else: the case's first state (the arena with its party) restored fresh, then the bank over it
        var elsewhere = CombatInputWorld.Build(r.Folder, Save()!, r.Case.States[0], r.Case.Root["load_segment"]!.GetValue<int>());
        var target = new Ready(r.Case, elsewhere, r.Folder, r.Gpl, r.Resources);
        Assert.True(banks.Has(42));
        // control: before the restore the world is not the checkpoint's (the party is there, the arena's creatures are not rebuilt)
        var before = AgainstWorld(target, want, out _);
        output.WriteLine($"  before the restore {before.Count} cells differ");
        Assert.NotEmpty(before);
        Assert.True(banks.Restore(elsewhere.World, 42));
        var diffs = AgainstWorld(target, want, out var compared);
        output.WriteLine($"{file}: bank 42 restored, checkpoint {restore}: {compared} cells compared, {diffs.Count} differ");
        foreach (var d in diffs.Take(60))
        {
            output.WriteLine("  " + d);
        }
        Assert.Empty(diffs);
    }
}
