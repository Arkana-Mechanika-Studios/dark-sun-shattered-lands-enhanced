using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Host.Tests;

/// <summary>
/// The C# world of a combat case: the lockstep party save restored with the story fight started by the C# itself (so the four spawned
/// creatures have their character records, which the cases do not project), then every cell a checkpoint projects written over it
/// (<see cref="Load"/>). <see cref="Project"/> reads the same cells back from the C# world, under the names and widths of the case, so
/// a recorded state and the C# state compare cell by cell.
/// </summary>
internal sealed class CombatWorld
{
    /// <summary>The scalar and vector cells no C# state holds (or whose C# counterpart the cases do not exercise): a replay requires the
    /// original to leave them unchanged by the replayed call (or reports them as foreign to it).</summary>
    public static readonly string[] UnmodelledCells =
    [
        "region", "formation_direction", "formation_offsets", "rolling_cursor", "rolling_time", "queued_effect_count",
    ];

    private readonly List<(string Name, int Offset, string Type)> _combatFields;

    private CombatWorld(GameWorld world, WorldUpdate update, ScriptMachine machine, ScriptEvents events, List<(string, int, string)> combatFields)
    {
        (World, Update, Machine, Events, _combatFields) = (world, update, machine, events, combatFields);
    }

    public GameWorld World { get; }

    public WorldUpdate Update { get; }

    public ScriptMachine Machine { get; }

    public ScriptEvents Events { get; }

    private sealed class NoInput : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window) => 1;
    }

    /// <summary>Projects a world somebody else built (the lockstep host's, with its frame machinery): only <see cref="World"/> and
    /// <see cref="Update"/> are set, <see cref="Project"/> reads nothing else.</summary>
    public static CombatWorld Attach(GameWorld world, WorldUpdate update)
    {
        var types = JsonNode.Parse(File.ReadAllBytes(Path.Combine(CombatCase.ContractFolder(), "types.json")))!.AsObject();
        var fields = types["records"]!["combat"]!.AsArray().Select(f => ((string)f!["name"]!, (int)f["offset"]!, (string)f["type"]!)).ToList();
        return new CombatWorld(world, update, null!, null!, fields);
    }

    public static string? SavePath()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    /// <summary>The party save, restored; the story fight has started (the first frame).</summary>
    public static CombatWorld Create(string game, string savePath)
    {
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath))).Banks[0];
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF")));
        var region = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RGN02.GFF")));
        var segobj = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RESOURCE.GFF")));
        var names = new WorldRegisters();
        var world = SavedWorld.Restore(bank, gpl, region, names, new LoggedScriptWorld(_ => { }), new GameResources(segobj, resource));
        world.BitmapSizes = new BitmapSizes(resource, segobj, gpl, region);
        {
            var exeBytes = File.ReadAllBytes(Path.Combine(game, "DSUN.EXE"));
            world.PowerTable = DarkSun.Core.World.Combat.ExecutablePowerTable.FromExecutable(exeBytes);
            world.Targeting.Powers = world.PowerTable;
            world.Powers.GateTables = DarkSun.Core.World.Powers.PowerGateTables.FromExecutable(exeBytes);
        }
        world.Random = new BorlandRandom { State = 1 };
        var machine = new ScriptMachine(new ScriptLibrary(gpl),
            new ScriptHost(names, world.Objects, new TextWindow(new NoInput()), world, world.Random.Next), SavedScriptVariables.Read(bank));
        var events = new ScriptEvents(machine, world);
        var update = new WorldUpdate(world, events);
        var types = JsonNode.Parse(File.ReadAllBytes(Path.Combine(CombatCase.ContractFolder(), "types.json")))!.AsObject();
        var fields = types["records"]!["combat"]!.AsArray().Select(f => ((string)f!["name"]!, (int)f["offset"]!, (string)f["type"]!)).ToList();
        update.Tick();
        update.Frame();
        return new CombatWorld(world, update, machine, events, fields);
    }

    // ---- typed reads and writes ----

    private static long ReadTyped(ReadOnlySpan<byte> at, string type) => type switch
    {
        "u8" => at[0],
        "i8" => (sbyte)at[0],
        "u16" => BinaryPrimitives.ReadUInt16LittleEndian(at),
        "i16" => BinaryPrimitives.ReadInt16LittleEndian(at),
        "u32" => BinaryPrimitives.ReadUInt32LittleEndian(at),
        "i32" => BinaryPrimitives.ReadInt32LittleEndian(at),
        _ => throw new InvalidDataException($"unknown cell type {type}"),
    };

    private static void WriteTyped(Span<byte> at, string type, long value)
    {
        switch (type)
        {
            case "u8" or "i8":
                at[0] = (byte)value;
                break;
            case "u16" or "i16":
                BinaryPrimitives.WriteUInt16LittleEndian(at, (ushort)value);
                break;
            default:
                BinaryPrimitives.WriteUInt32LittleEndian(at, (uint)value);
                break;
        }
    }

    private static Span<byte> Mutable(ReadOnlySpan<byte> span) => MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(span), span.Length);

    private static string WidthType(int width, bool signed) => (width, signed) switch
    {
        (1, false) => "u8", (1, true) => "i8", (2, false) => "u16", (2, true) => "i16", (4, false) => "u32", _ => "i32",
    };

    private static string Vector(IEnumerable<long> values) => "[" + string.Join(",", values) + "]";

    private Span<byte> CombatRecord(int index)
    {
        var stride = World.Objects.Layout.Stride(ObjectKind.Combatant);
        return World.Objects.Pool(ObjectKind.Combatant)!.AsSpan(index * stride, stride);
    }

    // ---- the scalar cells ----

    private static readonly string[] ScalarNames =
    [
        "mode", "selected", "current_actor", "other", "clock", "random_state", "game_time", "cursor_mode", "input_actor", "party_guest_joined",
        "party_guest_handle", "active_order_head", "visible_count", "actors_enabled", "animation_enabled", "animation_pending", "world_enabled",
        "death_count", "effect_count", "combat_first_round", "combat_saved_selected", "combat_defeat", "combat_actor_scratch",
    ];

    private long Scalar(string name)
    {
        var registers = World.Registers;
        var animations = World.Engine.Animations;
        var state = World.CombatState;
        return name switch
        {
            "mode" => registers.Mode,
            "selected" => registers.SelectedActor,
            "current_actor" => World.Engine.Input.CursorSource,
            "other" => registers.EventActor,
            "clock" => animations.Clock,
            "random_state" => World.Random.State,
            "game_time" => registers.Time,
            "cursor_mode" => World.Engine.Input.UpdateMode,
            "input_actor" => (short)state.TurnActor,
            "party_guest_joined" => World.Objects.Party.GuestJoined ? 1 : 0,
            "party_guest_handle" => (short)World.Objects.Party.GuestHandle,
            "active_order_head" => World.Orders.Head,
            "visible_count" => (ushort)World.Resolver.Visible.Count,
            "actors_enabled" => animations.CommandsEnabled ? 1 : 0,
            "animation_enabled" => animations.ResourcesEnabled ? 1 : 0,
            "animation_pending" => Update.TickPending ? 1 : 0,
            "world_enabled" => Update.Running ? 1 : 0,
            "death_count" => state.DeathCount,
            "effect_count" => World.Effects is { } effects ? effects.Table.Count : 0,
            "combat_first_round" => state.FirstRound ? 1 : 0,
            "combat_saved_selected" => state.SavedActor,
            "combat_defeat" => World.GameOver ? 1 : 0,
            "combat_actor_scratch" => (short)state.CycleCursor,
            _ => throw new ArgumentException(name),
        };
    }

    private void SetScalar(string name, long value)
    {
        var registers = World.Registers;
        var animations = World.Engine.Animations;
        var state = World.CombatState;
        switch (name)
        {
            case "mode": registers.Mode = (short)value; break;
            case "selected": registers.SelectedActor = (short)value; break;
            case "current_actor": World.Engine.Input.CursorSource = (short)value; break;
            case "other": registers.EventActor = (short)value; break;
            case "clock": animations.Clock = (uint)value; break;
            case "random_state": World.Random.State = (uint)value; break;
            case "game_time": registers.Time = (int)value; break;
            case "cursor_mode": World.Engine.Input.UpdateMode = (short)value; break;
            case "input_actor": state.TurnActor = (short)value; break;
            case "party_guest_joined": World.Objects.Party.GuestJoined = value != 0; break;
            case "party_guest_handle": World.Objects.Party.GuestHandle = (short)value; break;
            case "active_order_head":
                typeof(OrderTable).GetProperty(nameof(OrderTable.Head))!.GetSetMethod(true)!.Invoke(World.Orders, [(short)value]);
                break;
            case "visible_count": World.Resolver.Visible.Count = (int)value; break;
            case "actors_enabled": animations.CommandsEnabled = value != 0; break;
            case "animation_enabled": animations.ResourcesEnabled = value != 0; break;
            case "animation_pending": Update.TickPending = value != 0; break;
            case "world_enabled": Update.Running = value != 0; break;
            case "death_count": state.DeathCount = (short)value; break;
            case "effect_count":
                typeof(EffectTable).GetProperty(nameof(EffectTable.Count))!.GetSetMethod(true)!.Invoke(
                    (World.Effects ?? throw new NotSupportedException("The C# world holds no effects.")).Table, [(short)value]);
                break;
            case "combat_first_round": state.FirstRound = value != 0; break;
            case "combat_saved_selected": state.SavedActor = (short)value; break;
            case "combat_defeat": break; // GameOver has no setter; the cases keep it 0 (checked by Project)
            case "combat_actor_scratch": state.CycleCursor = (ushort)value; break;
            default: throw new ArgumentException(name);
        }
    }

    // ---- the state as cells ----

    /// <summary>The C# world's cells under the case's names: every modelled scalar, vector and row field as compact JSON text.</summary>
    public SortedDictionary<string, string> Project()
    {
        var cells = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in ScalarNames)
        {
            cells[name] = Scalar(name).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var lists = World.Resolver.FreeLists;
        cells["camera"] = Vector([World.Engine.View.X, World.Engine.View.Y]);
        cells["free_lists"] = Vector([lists.Head(CatalogList.OrderSlots), lists.Head(CatalogList.Reserved), lists.Head(CatalogList.Actors), (short)World.Objects.FreeItemRecord]);
        cells["catalog_counts"] = Vector([lists.Count(CatalogList.Reserved), lists.Count(CatalogList.Actors)]);
        var state = World.CombatState;
        cells["death_queue"] = Vector(state.DeathQueue.Select(h => (long)h));

        var catalog = World.Objects.Catalog;
        for (var handle = 0; handle < World.Objects.Count; handle++)
        {
            cells[$"catalog[{handle}].kind"] = catalog[handle * 3].ToString();
            cells[$"catalog[{handle}].pool_index"] = BinaryPrimitives.ReadInt16LittleEndian(catalog[(handle * 3 + 1)..]).ToString();
        }
        var actors = World.Actors.Records;
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            foreach (var (field, (offset, width, signed)) in WorldFieldTables.ActorFields)
            {
                cells[$"actors[{actor}].{field}"] = WorldFieldTables.Read(actors[(actor * ActorTable.RecordSize + offset)..], width, signed).ToString();
            }
        }
        var orders = World.Orders.Records;
        var paths = World.Paths.Records;
        for (var slot = 0; slot < OrderTable.Slots; slot++)
        {
            foreach (var (field, offset, width, signed) in WorldFieldTables.CanonicalOrderFields)
            {
                cells[$"orders[{slot}].{field}"] = WorldFieldTables.Read(orders[(slot * OrderTable.RecordSize + offset)..], width, signed).ToString();
            }
            var path = paths.Slice(slot * PathTable.RecordSize, PathTable.RecordSize);
            cells[$"paths[{slot}].steps"] = Vector(path[..16].ToArray().Select(b => (long)(sbyte)b));
            cells[$"paths[{slot}].cursor"] = path[16].ToString();
            cells[$"paths[{slot}].direction"] = ((sbyte)path[17]).ToString();
            cells[$"paths[{slot}].tail"] = Vector(path[18..28].ToArray().Select(b => (long)b));
        }
        var visible = World.Resolver.Visible;
        for (var index = 0; index <= visible.Count && index < VisibleObjects.Capacity; index++)
        {
            var v = visible.Get(index);
            cells[$"visible[{index}].x"] = v.X.ToString();
            cells[$"visible[{index}].y"] = v.Y.ToString();
            cells[$"visible[{index}].z"] = v.Z.ToString();
            cells[$"visible[{index}].flags"] = v.Flags.ToString();
            cells[$"visible[{index}].actor"] = v.Owner.ToString();
        }
        for (var pool = 0; pool < CombatState.Pool; pool++)
        {
            var record = CombatRecord(pool);
            foreach (var (field, offset, type) in _combatFields)
            {
                cells[$"combat[{pool}].{field}"] = ReadTyped(record[offset..], type).ToString();
            }
            cells[$"turns[{pool}].priority"] = state.Initiative[pool].ToString();
            cells[$"turns[{pool}].tie_break"] = state.TieBreak[pool].ToString();
            cells[$"turns[{pool}].actions"] = state.ActionWords[pool].ToString();
            cells[$"turns[{pool}].movement"] = state.Moves(pool).ToString();
            cells[$"turns[{pool}].target"] = state.PlannedTarget[pool].ToString();
            cells[$"turns[{pool}].target_auxiliary"] = state.Waiting[pool].ToString();
            cells[$"turns[{pool}].attack_direction"] = ((sbyte)state.FirstAttackDirection[pool]).ToString();
            cells[$"turns[{pool}].ai_state"] = ((sbyte)state.TargetFound[pool]).ToString();
            cells[$"turns[{pool}].hit"] = state.Acted[pool].ToString();
            cells[$"turns[{pool}].attack_count"] = state.BlowsUsed[pool].ToString();
            cells[$"turns[{pool}].attack_slot"] = state.Swings[pool].ToString();
        }
        if (World.Effects is { } effects)
        {
            var bytes = effects.Table.Bytes;
            for (var i = 0; i < EffectTable.Capacity; i++)
            {
                var r = bytes.Slice(i * EffectTable.RecordSize, EffectTable.RecordSize);
                cells[$"effects[{i}].owner"] = BinaryPrimitives.ReadInt16LittleEndian(r).ToString();
                cells[$"effects[{i}].source"] = BinaryPrimitives.ReadInt16LittleEndian(r[2..]).ToString();
                cells[$"effects[{i}].parameter"] = BinaryPrimitives.ReadInt16LittleEndian(r[4..]).ToString();
                cells[$"effects[{i}].kind"] = r[6].ToString();
                cells[$"effects[{i}].serial"] = r[7].ToString();
                cells[$"effects[{i}].countdown"] = r[8].ToString();
                cells[$"effects[{i}].auxiliary"] = r[9].ToString();
            }
        }
        return cells;
    }

    /// <summary>Writes every cell a state projects into the C# world (the cells <see cref="Project"/> reads).</summary>
    public void Load(JsonObject state)
    {
        foreach (var name in ScalarNames)
        {
            if (state[name] is { } value)
            {
                SetScalar(name, (long)value);
            }
        }
        var lists = World.Resolver.FreeLists;
        var free = state["free_lists"]!.AsArray().Select(x => (int)x!).ToArray();
        lists.SetHead(CatalogList.OrderSlots, free[0]);
        lists.SetHead(CatalogList.Reserved, free[1]);
        lists.SetHead(CatalogList.Actors, free[2]);
        World.Objects.FreeItemRecord = free[3];
        var counts = state["catalog_counts"]!.AsArray().Select(x => (int)x!).ToArray();
        lists.SetCount(CatalogList.Reserved, counts[0]);
        lists.SetCount(CatalogList.Actors, counts[1]);
        World.Engine.View.X = (short)(int)state["camera"]![0]!;
        World.Engine.View.Y = (short)(int)state["camera"]![1]!;
        var queue = state["death_queue"]!.AsArray();
        for (var i = 0; i < CombatState.Pool; i++)
        {
            World.CombatState.DeathQueue[i] = (short)(int)queue[i]!;
        }

        foreach (var row in state["catalog"]!.AsArray())
        {
            World.Objects.SetEntry((int)row!["index"]!, (ObjectKind)(int)row["kind"]!, (int)row["pool_index"]!);
        }
        foreach (var row in state["actors"]!.AsArray())
        {
            var record = World.Actors.RecordBytes((int)row!["index"]!);
            foreach (var (field, (offset, width, signed)) in WorldFieldTables.ActorFields)
            {
                WriteTyped(record[offset..], WidthType(width, signed), (long)row[field]!);
            }
        }
        var orders = Mutable(World.Orders.Records);
        foreach (var row in state["orders"]!.AsArray())
        {
            var at = (int)row!["index"]! * OrderTable.RecordSize;
            foreach (var (field, offset, width, signed) in WorldFieldTables.CanonicalOrderFields)
            {
                WriteTyped(orders[(at + offset)..], WidthType(width, signed), (long)row[field]!);
            }
        }
        var paths = Mutable(World.Paths.Records);
        foreach (var row in state["paths"]!.AsArray())
        {
            var at = (int)row!["index"]! * PathTable.RecordSize;
            var steps = row["steps"]!.AsArray();
            for (var i = 0; i < 16; i++)
            {
                paths[at + i] = (byte)(int)steps[i]!;
            }
            paths[at + 16] = (byte)(int)row["cursor"]!;
            paths[at + 17] = (byte)(int)row["direction"]!;
            var tail = row["tail"]!.AsArray();
            for (var i = 0; i < 10; i++)
            {
                paths[at + 18 + i] = (byte)(int)tail[i]!;
            }
        }
        var visible = World.Resolver.Visible;
        foreach (var row in state["visible"]!.AsArray())
        {
            visible.Set((int)row!["index"]!, new VisibleRecord((ushort)(int)row["x"]!, (ushort)(int)row["y"]!, (sbyte)(int)row["z"]!,
                (byte)(int)row["flags"]!, (short)(int)row["actor"]!));
        }
        foreach (var row in state["effects"]!.AsArray())
        {
            var record = new byte[EffectTable.RecordSize];
            BinaryPrimitives.WriteInt16LittleEndian(record, (short)(int)row!["owner"]!);
            BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(2), (short)(int)row["source"]!);
            BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(4), (short)(int)row["parameter"]!);
            (record[6], record[7], record[8], record[9]) = ((byte)(int)row["kind"]!, (byte)(int)row["serial"]!, (byte)(int)row["countdown"]!, (byte)(int)row["auxiliary"]!);
            World.Effects!.Table.Store((int)row["index"]!, record);
        }
        var combat = state["combat"]!.AsArray();
        var turns = state["turns"]!.AsArray();
        var cs = World.CombatState;
        for (var pool = 0; pool < CombatState.Pool; pool++)
        {
            var record = CombatRecord(pool);
            var c = combat[pool]!;
            foreach (var (field, offset, type) in _combatFields)
            {
                WriteTyped(record[offset..], type, (long)c[field]!);
            }
            var t = turns[pool]!;
            cs.Initiative[pool] = (short)(int)t["priority"]!;
            cs.TieBreak[pool] = (short)(int)t["tie_break"]!;
            cs.ActionWords[pool] = (ushort)(int)t["actions"]!;
            cs.SetMoves(pool, (short)(int)t["movement"]!);
            cs.PlannedTarget[pool] = (short)(int)t["target"]!;
            cs.Waiting[pool] = (byte)(int)t["target_auxiliary"]!;
            cs.FirstAttackDirection[pool] = (byte)(int)t["attack_direction"]!;
            cs.TargetFound[pool] = (byte)(int)t["ai_state"]!;
            cs.Acted[pool] = (byte)(int)t["hit"]!;
            cs.BlowsUsed[pool] = (byte)(int)t["attack_count"]!;
            cs.Swings[pool] = (byte)(int)t["attack_slot"]!;
        }
    }
}
