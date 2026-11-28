using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Regions;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The region transition of the travel cases (the maintainers' notes (not published), part "rtrans"): the lockstep party save, the transition called as PartyTport calls it, the
/// world compared with the checkpoints at the stages the case observes (after the outgoing bank, after the restore attempt, entering the master script).
/// The bank blocks themselves are part "rbanks"'s cells.
/// </summary>
public sealed class TravelRtransReplayTests(ITestOutputHelper output)
{
    private static readonly (string Name, int Offset, int Width, bool Signed)[] ItemFields =
    [
        ("external_id", 0, 2, true), ("quantity_or_counter", 2, 2, true), ("next_item", 4, 2, true), ("value", 6, 2, true), ("pack", 8, 2, true),
        ("template_index", 10, 2, true), ("icon", 12, 2, true), ("counter", 14, 1, true), ("context", 15, 1, false), ("priority", 16, 1, false),
        ("position", 17, 1, true), ("name_link", 18, 2, true), ("tail", 20, 1, true),
    ];

    internal static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private sealed record Ready(Step6Case Case, CombatInputWorld World, string Folder, RegionTransition Transition, ScriptMachine Machine, JsonObject Step6Types, ScriptEvents Events);

    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 1;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    // the display of the case's world: only what the world reads back, the bitmap sizes of the region now current
    private sealed class CaseHost(GameWorld world, string folder, GffArchive resource, GffArchive objects, GffArchive gpl) : IRegionHost
    {
        public void SuspendScene(int region) { }
        public void RebuildScene(int region, bool fresh) => world.BitmapSizes = new BitmapSizes(resource, objects, gpl, TravelRegionState.RegionArchive(folder, region));
        public void Waiting() { }
        public void GuestLeaves(int selected) { }
        public void Message(string text) { }
    }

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
        var built = CombatInputWorld.Build(folder, save, c.States[0], c.Root["load_segment"]!.GetValue<int>());
        var world = built.World;
        var resources = new GameResources(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "SEGOBJEX.GFF"))),
            GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "RESOURCE.GFF"))));
        var source = RegionFiles.In(folder);
        GffArchive? Region(int number) => File.Exists(Path.Combine(folder, $"RGN{number:X2}.GFF")) ? GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, $"RGN{number:X2}.GFF"))) : null;
        var regional = new RegionResources(resources, () => world.Region, Region);
        ActorCreationServices.Attach(world, regional, null, null, out _);
        var banks = new RegionBanks(SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))), GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))),
            Region, regional);
        world.SceneMode = 1;
        world.WorldEnabled = true;
        world.RemovalServices = new RegionRemovalServices(world);
        var transition = world.Regions;
        transition.Banks = banks;
        transition.Source = source;
        world.Teleports.Transition = transition.Enter;
        world.Teleports.Transfer = transition.Transfer.Send;
        var gpl = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var objects = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "RESOURCE.GFF")));
        transition.Host = new CaseHost(world, folder, resource, objects, gpl);
        world.BitmapSizes = new BitmapSizes(resource, objects, gpl, TravelRegionState.RegionArchive(folder, 42));
        var machine = new ScriptMachine(new ScriptLibrary(gpl), new ScriptHost(world.Registers, world.Objects, new NoText(), world, world.Random.Next)) { InstructionLimit = 10_000_000 };
        var events = new ScriptEvents(machine, world);
        world.MovementHost = new ScriptMovementHost(events);
        world.Creation!.Arrival = new ScriptArrivalEvents(events, NoArrivalEvents.Instance);
        transition.Script = (chunk, entry, type) => machine.Run(chunk, entry, type);
        var step6 = JsonNode.Parse(File.ReadAllText(Path.Combine(Step6Case.Directory(), "types.json")))!.AsObject();
        TravelRegionState.Load(built, c.States[0], c.Types, folder, machine);
        return new Ready(c, built, folder, transition, machine, step6, events);
    }

    private static long Int(JsonNode? node) => node!.GetValue<long>();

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

    /// <summary>The cells of a checkpoint that the world models, compared with the world.</summary>
    private static List<string> Compare(Ready r, JsonObject state, out int compared)
    {
        var world = r.World.World;
        var diffs = r.World.Differences(state, only: ["actors", "catalog", "combat", "camera"]);
        compared = r.World.Compared;
        diffs.AddRange(TravelRtransState.Compare(world, r.Machine, state, r.Step6Types, ref compared));
        Rows(diffs, ref compared, "orders", state["orders"], i => world.Orders.Records.Slice(i * OrderTable.RecordSize, OrderTable.RecordSize),
            WorldFieldTables.CanonicalOrderFields);
        var items = world.Objects.Pool(ObjectKind.Item)!;
        Rows(diffs, ref compared, "items", state["items"], i => items.AsSpan(i * 21, 21), ItemFields);
        var visible = world.Resolver.Visible;
        var count = (int)Int(state["visible_count"]);
        compared++;
        if (visible.Count != count)
        {
            diffs.Add($"visible_count: original {count}, C# {visible.Count}");
        }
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
        var free = state["free_lists"]!.AsArray().Select(Int).ToArray();
        var counts = state["catalog_counts"]!.AsArray().Select(Int).ToArray();
        (string, long, long)[] scalars =
        [("active_order_head", Int(state["active_order_head"]), world.Orders.Head), ("free_lists[0]", free[0], lists.Head(CatalogList.OrderSlots)),
         ("free_lists[1]", free[1], lists.Head(CatalogList.Reserved)), ("free_lists[2]", free[2], lists.Head(CatalogList.Actors)),
         ("free_lists[3]", free[3], world.Objects.FreeItemRecord), ("catalog_counts[0]", counts[0], lists.Count(CatalogList.Reserved)),
         ("catalog_counts[1]", counts[1], lists.Count(CatalogList.Actors)), ("region", Int(state["region"]), world.Region),
         ("scene_mode", Int(state["region_session"]!["scene_mode"]), world.SceneMode), ("world_enabled", Int(state["region_session"]!["world_enabled"]), world.WorldEnabled ? 1 : 0)];
        foreach (var (name, want, got) in scalars)
        {
            compared++;
            if (want != got)
            {
                diffs.Add($"{name}: original {want}, C# {got}");
            }
        }
        return diffs;
    }

    private static readonly Dictionary<string, string> Stages = new()
    {
        ["serialized"] = "save_serialize_bank_return",
        ["restored"] = "save_restore_bank_return",
        ["master"] = "region_run_master",
        ["mastered"] = "region_run_master_return",
    };

    // the running original's clock and its video bitmap cache decide these cells (clock_policy; the C# bitmap slots follow ActorBitmaps, not the original cache)
    private static readonly string[] NotReplayable = [".animation_tick:", ".bitmap_cache_index:"];

    // runs one PartyTport call of the case through the world, comparing the stages with the nth occurrence of each boundary
    private List<string> Travel(Ready r, int firstCall, int occurrence)
    {
        var failures = new List<string>();
        r.Transition.Probe = stage =>
        {
            if (!Stages.TryGetValue(stage, out var boundary))
            {
                return;
            }
            var index = r.Case.Checkpoints.Select((c, i) => (c, i)).Where(x => x.c!["boundary"]!.GetValue<string>() == boundary).Skip(occurrence).First().i;
            var diffs = Compare(r, r.Case.States[index], out var compared);
            diffs.RemoveAll(d => NotReplayable.Any(n => d.Contains(n, StringComparison.Ordinal)));
            output.WriteLine($"{stage} (checkpoint {index}): {compared} cells compared, {diffs.Count} differ");
            foreach (var g in diffs.GroupBy(d => d.Substring(0, d.IndexOf(']') + 1)).Take(40))
            {
                output.WriteLine($"  {g.Key}: {string.Join("; ", g.Take(4).Select(d => d.Substring(d.IndexOf(']') + 2)))}{(g.Count() > 4 ? $" (+{g.Count() - 4})" : "")}");
            }
            failures.AddRange(diffs.Select(d => $"{stage}: {d}"));
        };
        var call = r.Case.Calls[firstCall]!["argument_words"]!.AsArray().Select(x => (int)Int(x)).ToArray();
        r.World.World.Teleports.Party(call[0], call[1], call[2]);
        r.Transition.Probe = null;
        return failures;
    }

    [Fact]
    public void TheTransitionBuildsWhitesandsAsTheOriginalDid()
    {
        if (Open("arena-to-whitesands.json") is not { } r)
        {
            return;
        }
        output.WriteLine("NOT REPLAYABLE: animation_tick (the running clock) and bitmap_cache_index (the original's video bitmap cache)");
        var failures = Travel(r, 0, 0);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(60)));
    }

    [Fact]
    public void TheReturnRestoresTheArenaBankAndRunsItsMaster()
    {
        if (Open("whitesands-return-arena-bank.json") is not { } r)
        {
            return;
        }
        output.WriteLine("NOT REPLAYABLE: animation_tick (the running clock) and bitmap_cache_index (the original's video bitmap cache)");
        var failures = Travel(r, 0, 0);
        output.WriteLine("-- the return into region 42");
        failures.AddRange(Travel(r, 22, 1));
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(60)));
    }

    [Fact]
    public void ThePartyWalksOutOfWhitesandsEastAndArrivesInRegion7()
    {
        if (Open("whitesands-east-scripted-exit.json") is not { } r)
        {
            return;
        }
        var game = r.World.World;
        var failures = Travel(r, 0, 0);
        Assert.Empty(failures);
        var update = new WorldUpdate(game, r.Events);
        update.SceneMode = 1;
        var click = r.Case.Root["recipe"]!["destination_screen_point"]!.AsArray();
        output.WriteLine($"click ({Int(click[0])}, {Int(click[1])}): {game.CombatInput.LeftClick((int)Int(click[0]), (int)Int(click[1]))}");
        // the walk to the box (126, 66): ticks at 96 Hz and a frame per tick, until the exit script has moved the party
        var frames = 0;
        while (game.Region == 10 && frames < 4000)
        {
            update.Tick();
            update.Frame();
            frames++;
        }
        output.WriteLine($"region {game.Region} after {frames} frames; leader at {game.Actors.CachedPosition(0)}");
        Assert.Equal(7, game.Region);
        var end = r.Case.Checkpoint("region_transition_return");
        var last = r.Case.Checkpoints.Select((c, i) => (c, i)).Last(x => x.c!["boundary"]!.GetValue<string>() == "region_transition_return").i;
        var diffs = Compare(r, r.Case.States[last], out var compared);
        diffs.RemoveAll(d => NotReplayable.Any(n => d.Contains(n, StringComparison.Ordinal)) || d.StartsWith("random_state", StringComparison.Ordinal));
        output.WriteLine($"region 7 (checkpoint {last}, first at {end}): {compared} cells compared, {diffs.Count} differ");
        foreach (var d in diffs.Take(30))
        {
            output.WriteLine("  " + d);
        }
        // NOT REPLAYABLE: the cursor of the path record of the idle NPC (slot 47), which the original's running clock steps a different number of times
        var unexplained = diffs.Where(d => !d.StartsWith("paths[47].cursor", StringComparison.Ordinal)).ToList();
        Assert.True(unexplained.Count == 0, string.Join(Environment.NewLine, unexplained));
    }

    // The arena's exit box (28, 11, 5, 1) runs GPL3:1854: it needs global flag 11 (set by the arena script once the fight is won, GPL2:3000) and name 0x20 == 0
    // (no combat); with both, the corridor prompt is answered Yes and the script's PartyTport sends the party to (41, 113, 27). No original case walks this exit:
    // this checks that the transition completes into a region built fresh from its file.
    [Fact]
    public void TheArenaExitLeadsToRegion41WhenTheFightIsWon()
    {
        if (Open("arena-to-whitesands.json") is not { } r)
        {
            return;
        }
        var game = r.World.World;
        Assert.True(r.Machine.Memory.Variables.GlobalFlags[1] >> 3 << 7 == 0, "flag 11 is clear in the party save");
        Assert.False(r.Events.MoveTile(0, 30, 11, 0) && game.Region != 42, "without flag 11 the script does nothing");
        Assert.Equal(42, game.Region);
        r.Machine.Memory.Variables.GlobalFlags[1] |= 8;
        Assert.True(r.Events.MoveTile(0, 30, 11, 0));
        Assert.Equal(41, game.Region);
        var (x, y) = game.Actors.CachedPosition(0);
        output.WriteLine($"region {game.Region}, leader at ({x >> 4}, {y >> 4}), visible {game.Resolver.Visible.Count}");
        Assert.Equal((113, 27), (x >> 4, y >> 4));
    }
}
