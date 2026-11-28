using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.World;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Regions;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the travel cases of part "rmap" (the maintainers' notes (not published), oracle/contracts/travel): the automap opener, its callback and the camera service
/// (<c>arena-automap-pan</c>), and the encounter selector (<c>party-monr-selection-reuse</c>). Every cell the C# models is compared with the case's expanded
/// checkpoint; what it does not model is named NOT REPLAYABLE with the reason, never passed.
/// </summary>
public sealed class TravelRmapReplayTests(ITestOutputHelper output)
{
    internal sealed record Ready(Step6Case Case, CombatInputWorld World, string Folder);

    internal static Ready? OpenCase(ITestOutputHelper output, string file)
    {
        var folder = GameDirectory.Locate();
        var save = CombatTurnsReplayTests.Save();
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
        var game = world.World;
        GffArchive Archive(string name) => GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, name)));
        game.BitmapSizes = new BitmapSizes(Archive("RESOURCE.GFF"), Archive("SEGOBJEX.GFF"), Archive("GPLDATA.GFF"), Archive("RGN02.GFF"));
        // the scene state of the first checkpoint: running, enabled (the lockstep save is restored with the scene mode unset)
        game.SceneMode = (short)c.States[0]["region_session"]!["scene_mode"]!.GetValue<int>();
        game.WorldEnabled = c.States[0]["world_enabled"]!.GetValue<int>() != 0;
        game.Engine.Animations.ResourcesEnabled = c.States[0]["animation_enabled"]!.GetValue<int>() != 0;
        return new Ready(c, world, folder);
    }

    private sealed class MapHost(Action<string> log, (int, int) mouse) : IAutomapHost
    {
        public IReadOnlyList<AutomapMarker> Markers { get; private set; } = [];

        public bool Shown { get; private set; }

        public void Show(int region, IReadOnlyList<AutomapMarker> markers)
        {
            Shown = true;
            Markers = markers;
            log($"map window shown for region {region} with {markers.Count} dots");
        }

        public void Hide() => Shown = false;

        public (int X, int Y) MousePosition() => mouse;
    }

    private static long Word(JsonNode? node) => node!.GetValue<long>();

    // the world cells the automap and the camera service move, read as the case's state names them
    private static List<string> Compare(GameWorld world, JsonObject want, bool afterCamera)
    {
        var failures = new List<string>();
        void Cell(string name, long original, long actual)
        {
            if (original != actual)
            {
                failures.Add($"{name}: original {original}, C# {actual}");
            }
        }
        Cell("region_session.scene_mode", Word(want["region_session"]!["scene_mode"]), world.SceneMode);
        Cell("inventory.region_mode", Word(want["inventory"]!["region_mode"]), world.SceneMode);
        Cell("world_enabled", Word(want["world_enabled"]), world.WorldEnabled ? 1 : 0);
        Cell("region_session.world_enabled", Word(want["region_session"]!["world_enabled"]), world.WorldEnabled ? 1 : 0);
        Cell("animation_enabled", Word(want["animation_enabled"]), world.Engine.Animations.ResourcesEnabled ? 1 : 0);
        Cell("cursor_mode", Word(want["cursor_mode"]), world.Engine.Input.UpdateMode);
        Cell("camera[0]", Word(want["camera"]![0]), world.Engine.View.X);
        Cell("camera[1]", Word(want["camera"]![1]), world.Engine.View.Y);
        Cell("region", Word(want["region"]), world.Region);
        var lists = world.Resolver.FreeLists;
        var free = want["free_lists"]!.AsArray();
        Cell("free_lists[0]", Word(free[0]), lists.Head(CatalogList.OrderSlots));
        Cell("free_lists[1]", Word(free[1]), lists.Head(CatalogList.Reserved));
        Cell("free_lists[2]", Word(free[2]), lists.Head(CatalogList.Actors));
        var counts = want["catalog_counts"]!.AsArray();
        Cell("catalog_counts[0]", Word(counts[0]), lists.Count(CatalogList.Reserved));
        Cell("catalog_counts[1]", Word(counts[1]), lists.Count(CatalogList.Actors));
        foreach (var row in want["visible"]!.AsArray())
        {
            var index = (int)Word(row!["index"]);
            var record = world.Resolver.Visible.Get(index);
            Cell($"visible[{index}].actor", Word(row["actor"]), record.Owner);
            Cell($"visible[{index}].x", Word(row["x"]), record.X);
            Cell($"visible[{index}].y", Word(row["y"]), record.Y);
            Cell($"visible[{index}].flags", Word(row["flags"]), record.Flags);
        }
        _ = afterCamera;
        return failures;
    }

    // the actor fields the C# models for the catalog kind 0 slots and the gameplay objects; the bitmap slot and the animation tick are the
    // original's bitmap cache and running clock
    private static readonly HashSet<string> NotReplayableFields = ["bitmap_cache_index", "animation_tick"];

    [Fact]
    public void ArenaAutomapPan()
    {
        if (OpenCase(output, "arena-automap-pan.json") is not { } r)
        {
            return;
        }
        var game = r.World.World;
        var c = r.Case;
        var mouse = c.Root["recipe"]!["mouse_position"]!.AsArray();
        var host = new MapHost(output.WriteLine, ((int)Word(mouse[0]), (int)Word(mouse[1])));
        game.Automap.Host = host;
        var failures = new List<string>();

        // checkpoint 1 -> 2: the native opener
        game.Automap.Open();
        Assert.True(game.Automap.IsOpen && host.Shown);
        var open = Compare(game, c.States[2], false);
        // the window pointer is a heap address of the original; its presence is the C#'s IsOpen
        var pointer = c.States[2]["inventory"]!["pointers"]!["active_window"]!["present"]!.GetValue<bool>();
        output.WriteLine($"after the opener: {(open.Count == 0 ? "equal" : string.Join("; ", open))}; active_window present {pointer}, C# {game.Automap.IsOpen}");
        failures.AddRange(open);
        if (pointer != game.Automap.IsOpen)
        {
            failures.Add("active_window.present differs");
        }
        Assert.NotEmpty(host.Markers);

        // checkpoint 3 -> 4: the callback with the call's twelve words
        var words = c.Calls.First(x => x!["name"]!.GetValue<string>() == "automap_callback")!["argument_words"]!.AsArray().Select(w => (short)Word(w)).ToArray();
        var answer = game.Automap.Callback(words);
        Assert.Equal(Word(c.Calls.First(x => x!["name"]!.GetValue<string>() == "automap_callback_return")!["returned_ax"]), answer);
        var closed = Compare(game, c.States[4], true);
        pointer = c.States[4]["inventory"]!["pointers"]!["active_window"]!["present"]!.GetValue<bool>();
        output.WriteLine($"after the callback: {(closed.Count == 0 ? "equal" : string.Join("; ", closed))}; active_window present {pointer}, C# {game.Automap.IsOpen}");
        failures.AddRange(closed);
        Assert.False(game.Automap.IsOpen);

        // the actors and catalog rows the camera service's redraw acquired (checkpoint 4's delta), field by field
        var changed = 0;
        foreach (var row in c.Checkpoints[4]!["state"]!["actors"]!.AsArray())
        {
            var index = (int)Word(row!["index"]);
            // the slot numbers are the original's bitmap cache's; that the draw loaded a bitmap is checked
            if (row.AsObject().ContainsKey("bitmap_cache_index") && game.Actors.BitmapSlot(index) == -1)
            {
                failures.Add($"actors[{index}].bitmap_cache_index: original {row["bitmap_cache_index"]}, C# no bitmap loaded");
            }
            foreach (var (field, cell) in row.AsObject().Where(p => p.Key != "index" && !NotReplayableFields.Contains(p.Key)))
            {
                var (offset, width, signed) = WorldFieldTables.ActorFields[field];
                var actual = WorldFieldTables.Read(game.Actors.Records[(index * ActorTable.RecordSize + offset)..], width, signed);
                changed++;
                if (actual != Word(cell))
                {
                    failures.Add($"actors[{index}].{field}: original {cell}, C# {actual}");
                }
            }
        }
        foreach (var row in c.Checkpoints[4]!["state"]!["catalog"]!.AsArray())
        {
            var index = (int)Word(row!["index"]);
            var entry = game.Objects.Entry(index);
            changed += 2;
            if ((int)Word(row["pool_index"]) != entry.Index || entry.Kind != DarkSun.Core.Objects.ObjectKind.None)
            {
                failures.Add($"catalog[{index}]: original pool_index {row["pool_index"]} kind 0, C# {entry.Kind} {entry.Index}");
            }
        }
        output.WriteLine($"{changed} acquired actor and catalog cells compared");
        output.WriteLine("NOT REPLAYABLE: the acquired actors' bitmap_cache_index (the original's bitmap cache slots) and animation_tick (the running clock); "
            + "game_time, clock and timed_clocks (the running timer)");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void PartyMonrSelectionReuse()
    {
        if (OpenCase(output, "party-monr-selection-reuse.json") is not { } r)
        {
            return;
        }
        var game = r.World.World;
        var c = r.Case;
        // the table is wired by the actor creation services from the player's archives (MONR/1 of RESOURCE.GFF)
        Assert.NotNull(game.Encounters);
        game.Encounters!.LastId = (short)Word(c.States[0]["encounter_last_id"]);
        var failures = new List<string>();
        void Check(string step, int returned, int fromCall, int checkpoint)
        {
            var want = c.States[checkpoint];
            var expected = Word(c.Calls[fromCall]!["returned_ax"]);
            var cells = new (string, long, long)[]
            {
                ("return value", expected, returned),
                ("random_state", Word(want["random_state"]), game.Random.State),
                ("encounter_last_id", Word(want["encounter_last_id"]), (ushort)game.Encounters.LastId),
                ("region", Word(want["region"]), game.Region),
            };
            var bad = cells.Where(x => x.Item2 != x.Item3).Select(x => $"{x.Item1}: original {x.Item2}, C# {x.Item3}").ToList();
            output.WriteLine($"{step}: {(bad.Count == 0 ? "equal" : string.Join("; ", bad))} (return {returned}, random state {game.Random.State}, last id {game.Encounters.LastId})");
            failures.AddRange(bad);
        }
        var budget = c.Calls.Where(x => x!["name"]!.GetValue<string>() == "party_encounter_budget_return").Select(x => Word(x!["returned_ax"])).ToArray();
        Assert.All(budget, b => Assert.Equal(b, game.Encounters.PartyBudget()));
        // the first selection (current region 42: no row), the explicit region 255 selection, then the count of the last pick
        Check("Request 8 (0, 0)", game.Request(8, 0, 0, 0), 1, 2);
        Check("Request 8 (0, 1)", game.Request(8, 0, 0, 1), 5, 4);
        Check("Request 8 (1, 1)", game.Request(8, 0, 1, 1), 9, 6);
        output.WriteLine("NOT REPLAYABLE: clock, timed_clocks (the running timer); the allocator and file activity of the table read (the DOS heap, not modelled)");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private sealed class NoText : DarkSun.Core.Scripting.IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    // the family rows and scalars the C# models, compared against a complete state; fields the original's running clock or bitmap cache decide are skipped
    private static List<string> CompareRows(CombatInputWorld world, JsonObject want, params string[] skipFields)
    {
        var failures = world.Differences(want, only: ["actors", "catalog", "combat", "turns", "random_state", "death_count"]);
        return [.. failures.Where(f => !skipFields.Any(s => f.Contains(s, StringComparison.Ordinal)))];
    }

    // the world of a case that starts in region 43: bitmap sizes of the region, the script machine and the events over it, the creature arrivals running scripts
    private static (GameWorld Game, DarkSun.Core.Scripting.ScriptMachine Machine, ScriptEvents Events) Region43(Ready r)
    {
        var game = r.World.World;
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(r.Folder, name)));
        var gpl = Archive("GPLDATA.GFF");
        game.BitmapSizes = new BitmapSizes(Archive("RESOURCE.GFF"), Archive("SEGOBJEX.GFF"), gpl, TravelRegionState.RegionArchive(r.Folder, 43));
        var machine = new DarkSun.Core.Scripting.ScriptMachine(new DarkSun.Content.Scripting.ScriptLibrary(gpl),
            new DarkSun.Core.Scripting.ScriptHost(game.Registers, game.Objects, new NoText(), game, game.Random.Next)) { InstructionLimit = 10_000_000 };
        var events = new ScriptEvents(machine, game);
        game.MovementHost = new ScriptMovementHost(events);
        // the creature that appears announces its tile to the scripts (the original's actor_create does)
        game.Creation!.Arrival = new ScriptArrivalEvents(events, NoArrivalEvents.Instance);
        return (game, machine, events);
    }

    private static int CheckpointAt(Step6Case c, int callSequence) =>
        c.Checkpoints.Select((x, i) => (x, i)).First(p => p.x!["call_sequence"]!.GetValue<int>() == callSequence && p.x["boundary"]!.GetValue<string>() is not "before_idle_pump").i;

    [Fact]
    public void NaturalEncounterGuiWalk()
    {
        if (OpenCase(output, "natural-encounter-clone-hunt.json") is not { } r)
        {
            return;
        }
        var c = r.Case;
        var (game, machine, _) = Region43(r);
        // checkpoint 17 (before the GUI poll) to 18 (after it): the real mouse click at screen (176, 104) walks the leader to tile (18, 90)
        var before = c.Checkpoint("before_gui_poll_message");
        var after = c.Checkpoint("after_gui_poll_message");
        TravelRegionState.Load(r.World, c.States[before], c.Types, r.Folder, machine);
        var click = c.Root["recipe"]!["destination_screen_point"]!.AsArray();
        var result = game.CombatInput.LeftClick((int)Word(click[0]), (int)Word(click[1]));
        output.WriteLine($"left click at ({click[0]}, {click[1]}): {result}");
        var failures = CompareLists(game, machine, c.States[after]);
        failures.AddRange(CompareRows(r.World, c.States[after], "animation_tick", "bitmap_cache_index").Where(f => !f.StartsWith("random_state", StringComparison.Ordinal)));
        output.WriteLine(failures.Count == 0 ? "equal" : $"{failures.Count} cells differ");
        foreach (var f in failures.Take(40))
        {
            output.WriteLine("  " + f);
        }
        output.WriteLine("NOT REPLAYABLE: formation_direction (not modelled), game_time, clock, timed_clocks (the running timer)");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(40)));
    }

    [Fact]
    public void NaturalEncounterCloneHunt()
    {
        if (OpenCase(output, "natural-encounter-clone-hunt.json") is not { } r)
        {
            return;
        }
        var c = r.Case;
        var (game, machine, events) = Region43(r);

        // the walked step has just reached (18, 90): the state when the box dispatch finds the registration (checkpoint 28, script_fired at call 58),
        // the state when its script returned (checkpoint 29, script_fired_return at call 89)
        var start = CheckpointAt(c, 58);
        var end = CheckpointAt(c, 89);
        TravelRegionState.Load(r.World, c.States[start], c.Types, r.Folder, machine);
        Assert.Equal(43, game.Region);
        var leader = game.Actors.CachedPosition(0);
        output.WriteLine($"start: checkpoint {start}, leader at tile ({leader.X >> 4}, {leader.Y >> 4}), free actor head {game.Resolver.FreeLists.Head(CatalogList.Actors)}");

        var fired = events.MoveTile(0, 18, 90, 0);
        Assert.True(fired);
        output.WriteLine($"MoveTile(0, 18, 90, 0) fired GPL106:1 (last opcode {machine.LastOpcode:X2}); checkpoint {end}");
        var failures = CompareRows(r.World, c.States[end], "animation_tick", "bitmap_cache_index");
        failures.AddRange(CompareLists(game, machine, c.States[end]));
        output.WriteLine(failures.Count == 0 ? "equal" : $"{failures.Count} cells differ");
        foreach (var f in failures.Take(40))
        {
            output.WriteLine("  " + f);
        }
        // the new creature: template 150 at (15, 8), handle 31 after the order slot took it, the Hunt order 18
        var template = game.Actors.RecordBytes(31)[26] | game.Actors.RecordBytes(31)[27] << 8;
        Assert.Equal(150, template);
        Assert.Equal(18, game.Orders.Kind(31));
        Assert.Equal(ObjectKind.Combatant, game.Objects.Entry(31).Kind);
        output.WriteLine("NOT REPLAYABLE: the stretch before it: the transition into region 43 (part rtrans; checkpoint 10 is written instead), the GUI click and the four idle "
            + "frames (the running clock and the animation's draws); game_time, clock, timed_clocks, and the new actor's animation_tick and bitmap slots");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(40)));
    }

    // the lists and cells a travel state holds besides the combat families: free lists, order and path rows, the visible list, the characters the
    // case projects, the trigger table and the script variables; the game time and the clocks follow the running timer (not compared)
    private static List<string> CompareLists(GameWorld game, DarkSun.Core.Scripting.ScriptMachine machine, JsonObject want)
    {
        var failures = new List<string>();
        void Cell(string name, long original, long actual)
        {
            if (original != actual)
            {
                failures.Add($"{name}: original {original}, C# {actual}");
            }
        }
        var lists = game.Resolver.FreeLists;
        var free = want["free_lists"]!.AsArray();
        Cell("free_lists[0]", Word(free[0]), lists.Head(CatalogList.OrderSlots));
        Cell("free_lists[1]", Word(free[1]), lists.Head(CatalogList.Reserved));
        Cell("free_lists[2]", Word(free[2]), lists.Head(CatalogList.Actors));
        Cell("free_lists[3]", Word(free[3]), game.Objects.FreeItemRecord);
        Cell("catalog_counts[0]", Word(want["catalog_counts"]![0]), lists.Count(CatalogList.Reserved));
        Cell("catalog_counts[1]", Word(want["catalog_counts"]![1]), lists.Count(CatalogList.Actors));
        Cell("active_order_head", Word(want["active_order_head"]), game.Orders.Head);
        Cell("visible_count", Word(want["visible_count"]), (ushort)game.Resolver.Visible.Count);
        Cell("encounter_last_id", Word(want["encounter_last_id"]), (ushort)game.Encounters!.LastId);
        Cell("other", Word(want["other"]), game.Registers.EventActor);
        foreach (var row in want["visible"]!.AsArray())
        {
            var index = (int)Word(row!["index"]);
            var v = game.Resolver.Visible.Get(index);
            Cell($"visible[{index}].actor", Word(row["actor"]), v.Owner);
            Cell($"visible[{index}].x", Word(row["x"]), v.X);
            Cell($"visible[{index}].y", Word(row["y"]), v.Y);
            Cell($"visible[{index}].z", Word(row["z"]), v.Z);
            Cell($"visible[{index}].flags", Word(row["flags"]), v.Flags);
        }
        foreach (var row in want["orders"]!.AsArray())
        {
            var index = (int)Word(row!["index"]);
            foreach (var (field, offset, width, signed) in WorldFieldTables.CanonicalOrderFields)
            {
                Cell($"orders[{index}].{field}", Word(row[field]), WorldFieldTables.Read(game.Orders.Records[(index * OrderTable.RecordSize + offset)..], width, signed));
            }
        }
        foreach (var row in want["paths"]!.AsArray())
        {
            var index = (int)Word(row!["index"]);
            var path = game.Paths.Records.Slice(index * PathTable.RecordSize, PathTable.RecordSize);
            // the steps after the route's end marker (-1) are the route builder's uninitialised scratch in the original: not compared
            for (var i = 0; i < 16; i++)
            {
                Cell($"paths[{index}].steps[{i}]", Word(row["steps"]![i]), (sbyte)path[i]);
                if (Word(row["steps"]![i]) == -1 && Word(row["steps"]![0]) != 0)
                {
                    break;
                }
            }
            Cell($"paths[{index}].cursor", Word(row["cursor"]), path[16]);
            Cell($"paths[{index}].direction", Word(row["direction"]), (sbyte)path[17]);
            for (var i = 0; i < 10; i++)
            {
                Cell($"paths[{index}].tail[{i}]", Word(row["tail"]![i]), path[18 + i]);
            }
        }
        var triggers = want["triggers"]!.AsObject();
        Cell("triggers.free_head", Word(triggers["free_head"]), game.Triggers.FreeHead);
        foreach (var row in triggers["records"]!.AsArray())
        {
            var node = game.Triggers.Node((int)Word(row!["index"]));
            Cell($"triggers[{row["index"]}].entry", Word(row["entry"]), BinaryPrimitives.ReadUInt16LittleEndian(node));
            Cell($"triggers[{row["index"]}].chunk", Word(row["chunk"]), BinaryPrimitives.ReadInt16LittleEndian(node[2..]));
            Cell($"triggers[{row["index"]}].key1", Word(row["key1"]), BinaryPrimitives.ReadInt16LittleEndian(node[4..]));
            Cell($"triggers[{row["index"]}].key2", Word(row["key2"]), BinaryPrimitives.ReadInt16LittleEndian(node[6..]));
            Cell($"triggers[{row["index"]}].next", Word(row["next"]), BinaryPrimitives.ReadInt16LittleEndian(node[11..]));
        }
        // the character and item records the case projects (the clone's character record is new)
        var step6 = JsonNode.Parse(File.ReadAllText(Path.Combine(Step6Case.Directory(), "types.json")))!.AsObject();
        foreach (var (kind, key) in new[] { (ObjectKind.Character, "characters"), (ObjectKind.Item, "items") })
        {
            var pool = game.Objects.Pool(kind)!;
            var stride = game.Objects.Layout.Stride(kind);
            foreach (var row in want[key]!.AsArray())
            {
                var index = (int)Word(row!["index"]);
                foreach (var f in step6[key]!["fields"]!.AsArray().Where(f => row.AsObject().ContainsKey(f![1]!.GetValue<string>())))
                {
                    var at = pool.AsSpan(index * stride + f![0]!.GetValue<int>());
                    var type = f[2]!.GetValue<string>();
                    long actual = type switch { "i8" => (sbyte)at[0], "u8" => at[0], "i16" => BinaryPrimitives.ReadInt16LittleEndian(at), "u16" => BinaryPrimitives.ReadUInt16LittleEndian(at), _ => BinaryPrimitives.ReadInt32LittleEndian(at) };
                    Cell($"{key}[{index}].{f[1]}", Word(row[f[1]!.GetValue<string>()]), actual);
                }
            }
        }
        var vm = want["vm"]!.AsObject();
        var v2 = machine.Memory.Variables;
        for (var i = 0; i < v2.GlobalFlags.Length && i < vm["global_flags"]!.AsArray().Count; i++)
        {
            Cell($"vm.global_flags[{i}]", Word(vm["global_flags"]![i]), v2.GlobalFlags[i]);
        }
        for (var i = 0; i < v2.GlobalWords.Length && i < vm["global_words"]!.AsArray().Count; i++)
        {
            Cell($"vm.global_words[{i}]", Word(vm["global_words"]![i]), v2.GlobalWords[i]);
        }
        for (var i = 0; i < v2.GlobalLongs.Length && i < vm["global_longs"]!.AsArray().Count; i++)
        {
            Cell($"vm.global_longs[{i}]", Word(vm["global_longs"]![i]), v2.GlobalLongs[i]);
        }
        foreach (var (name, value) in vm["names"]!.AsObject().Where(p => p.Key != "29"))
        {
            Cell($"vm.names[{name}]", Word(value), game.Registers.Read(Convert.ToInt32(name, 16)));
        }
        return failures;
    }
}
