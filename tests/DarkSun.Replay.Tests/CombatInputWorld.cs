using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The C# world a combat case describes: the lockstep party save restored (the character and item records, the region's map, the catalog: what the
/// case does not project), then every cell of the case's projection that the C# models written from a checkpoint's expanded state. After a C# step
/// <see cref="Project"/> reads the same cells back, so a step's result compares cell for cell with a later checkpoint; a cell the C# does not model is
/// never compared here (the replay checks the original left it unchanged, see <see cref="Unmodelled"/>).
/// </summary>
internal sealed class CombatInputWorld
{
    // the top-level state fields the C# models and the overlay writes / the projection reads (clock is a recorded input, not a modelled cell)
    private static readonly string[] Scalars =
        ["mode", "selected", "current_actor", "input_actor", "cursor_mode", "combat_first_round", "combat_saved_selected", "combat_actor_scratch",
         "death_count", "game_time", "random_state"];

    private static readonly string[] Rows = ["combat", "turns", "actors", "catalog"];

    private static readonly string[] Turn =
        ["priority", "tie_break", "actions", "movement", "target", "target_auxiliary", "attack_direction", "ai_state", "hit", "attack_count", "attack_slot"];

    private readonly Dictionary<string, (int Offset, string Type)> _combatFields;
    private readonly Dictionary<string, string> _turnTypes;
    private readonly Dictionary<string, string> _scalarTypes;

    private CombatInputWorld(GameWorld world, JsonObject types)
    {
        World = world;
        _combatFields = types["records"]!["combat"]!.AsArray().ToDictionary(f => f!["name"]!.GetValue<string>(), f => (f!["offset"]!.GetValue<int>(), f["type"]!.GetValue<string>()));
        _turnTypes = types["turn_fields"]!.AsObject().ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());
        _scalarTypes = types["scalar_types"]!.AsObject().ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());
    }

    public GameWorld World { get; }

    /// <summary>Every top-level field the replay compares; the others must be unchanged by the original between two checkpoints.</summary>
    public static IReadOnlyCollection<string> Modelled { get; } = [.. Scalars, .. Rows, "camera", "death_queue", "targeting"];

    /// <summary>The fields of two states that differ and are not modelled (the clock, a recorded input, is not listed).</summary>
    public static List<string> Unmodelled(JsonObject from, JsonObject to) =>
        [.. to.Select(p => p.Key).Where(k => k != "clock" && !Modelled.Contains(k) && CombatInputCase.Hash(from[k]!) != CombatInputCase.Hash(to[k]!))];

    /// <summary>Restores the party save and writes the state's modelled cells.</summary>
    public static CombatInputWorld Build(string gameFolder, string savePath, JsonObject state, int loadSegment)
    {
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath))).Banks[0];
        var gpl = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(gameFolder, "GPLDATA.GFF")));
        var region = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(gameFolder, "RGN02.GFF")));
        var segobj = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(gameFolder, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(gameFolder, "RESOURCE.GFF")));
        var registers = new WorldRegisters();
        var world = SavedWorld.Restore(bank, gpl, region, registers, new LoggedScriptWorld(_ => { }), new GameResources(segobj, resource));
        var exe = TestInputs.ReadGameFile(Path.Combine(gameFolder, "DSUN.EXE"));
        world.LoadExecutableTables(exe);
        var types = JsonNode.Parse(File.ReadAllText(Path.Combine(CombatInputCase.Directory(), "types.json")))!.AsObject();
        var built = new CombatInputWorld(world, types) { LoadSegment = loadSegment };
        built.Apply(state);
        return built;
    }

    /// <summary>The load segment of the capture (an original runtime address: only the descriptor's image-relative offset is compared).</summary>
    public int LoadSegment { get; init; }

    // ---- the overlay

    /// <summary>Writes the state's modelled cells into the world.</summary>
    public void Apply(JsonObject state)
    {
        var world = World;
        foreach (var name in Scalars.Where(n => state.ContainsKey(n)))
        {
            var value = state[name]!.GetValue<long>();
            switch (name)
            {
                case "mode": world.Registers.Mode = (short)value; break;
                case "selected": world.Registers.SelectedActor = (short)value; break;
                case "current_actor": world.Engine.Input.CursorSource = (short)value; break;
                case "input_actor": world.CombatState.TurnActor = (short)value; break;
                case "cursor_mode": world.Engine.Input.UpdateMode = (short)value; break;
                case "combat_first_round": world.CombatState.FirstRound = value != 0; break;
                case "combat_saved_selected": world.CombatState.SavedActor = (short)value; break;
                case "combat_actor_scratch": world.CombatState.CycleCursor = (ushort)value; break;
                case "death_count": world.CombatState.DeathCount = (short)value; break;
                case "game_time": world.Registers.Time = (int)value; break;
                case "random_state": world.Random.State = (uint)value; break;
            }
        }
        if (state["camera"] is JsonArray camera)
        {
            world.Engine.View.X = camera[0]!.GetValue<short>();
            world.Engine.View.Y = camera[1]!.GetValue<short>();
        }
        if (state["death_queue"] is JsonArray queue)
        {
            for (var i = 0; i < queue.Count; i++)
            {
                world.CombatState.DeathQueue[i] = queue[i]!.GetValue<short>();
            }
        }
        foreach (var row in Rows.Where(r => state[r] is JsonArray).SelectMany(r => state[r]!.AsArray().Select(x => (Row: r, Cells: x!.AsObject()))))
        {
            var index = row.Cells["index"]!.GetValue<int>();
            foreach (var (field, value) in row.Cells.Where(c => c.Key != "index"))
            {
                WriteRow(row.Row, index, field, value!.GetValue<long>());
            }
        }
        if (state["targeting"] is JsonObject targeting)
        {
            ApplyTargeting(targeting);
        }
    }

    private void WriteRow(string list, int index, string field, long value)
    {
        var world = World;
        switch (list)
        {
            case "catalog":
                if (field == "kind")
                {
                    world.Objects.SetEntry(index, (ObjectKind)value, world.Objects.Entry(index).Index);
                }
                else
                {
                    world.Objects.SetEntry(index, world.Objects.Entry(index).Kind, (int)value);
                }
                break;
            case "actors":
                {
                    var (offset, width, _) = WorldFieldTables.ActorFields[field];
                    Put(world.Actors.RecordBytes(index)[offset..], width, value);
                    break;
                }
            case "combat":
                {
                    var (offset, type) = _combatFields[field];
                    var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
                    Put(world.Objects.Pool(ObjectKind.Combatant)!.AsSpan(index * stride + offset), Width(type), value);
                    break;
                }
            case "turns":
                WriteTurn(index, field, value);
                break;
        }
    }

    private void WriteTurn(int pool, string field, long value)
    {
        var s = World.CombatState;
        switch (field)
        {
            case "priority": s.Initiative[pool] = (short)value; break;
            case "tie_break": s.TieBreak[pool] = (short)value; break;
            case "actions": s.ActionWords[pool] = (ushort)value; break;
            case "movement": s.SetMoves(pool, (short)value); break;
            case "target": s.PlannedTarget[pool] = (short)value; break;
            case "target_auxiliary": s.Waiting[pool] = (byte)value; break;
            case "attack_direction": s.FirstAttackDirection[pool] = (byte)value; break;
            case "ai_state": s.TargetFound[pool] = (byte)value; break;
            case "hit": s.Acted[pool] = (byte)value; break;
            case "attack_count": s.BlowsUsed[pool] = (byte)value; break;
            case "attack_slot": s.Swings[pool] = (byte)value; break;
        }
    }

    private long ReadTurn(int pool, string field)
    {
        var s = World.CombatState;
        return field switch
        {
            "priority" => s.Initiative[pool],
            "tie_break" => s.TieBreak[pool],
            "actions" => s.ActionWords[pool],
            "movement" => s.Moves(pool),
            "target" => s.PlannedTarget[pool],
            "target_auxiliary" => s.Waiting[pool],
            "attack_direction" => (sbyte)s.FirstAttackDirection[pool],
            "ai_state" => (sbyte)s.TargetFound[pool],
            "hit" => s.Acted[pool],
            "attack_count" => s.BlowsUsed[pool],
            _ => s.Swings[pool],
        };
    }

    // the ownership rows of the party's powers are the prepared-power flags; the descriptor words are the targeting's state
    private void ApplyTargeting(JsonObject targeting)
    {
        var t = World.Targeting.State;
        var words = targeting["words"]!.AsObject();
        t.Aux2 = words["9418"]!.GetValue<int>();
        t.Aux = words["941a"]!.GetValue<int>();
        t.SecondY = words["941c"]!.GetValue<int>();
        t.SecondX = words["941e"]!.GetValue<int>();
        t.Y = words["9420"]!.GetValue<int>();
        t.X = words["9422"]!.GetValue<int>();
        t.Target = words["9424"]!.GetValue<int>();
        t.Caster = words["9426"]!.GetValue<int>();
        t.Power = words["9428"]!.GetValue<int>();
        t.CursorLegal = words["942d"]!.GetValue<int>() != 0;
        t.RecordOffset = targeting["descriptor_offset"]!.GetValue<int>();
        t.FirstChosen = targeting["bytes"]!["942a"]!.GetValue<int>() != 0;
        t.Level = targeting["bytes"]!["942b"]!.GetValue<byte>();
        var rows = targeting["party_power_bytes"]!.AsArray();
        var flags = World.CombatState.PowerFlags;
        for (var member = 0; member < rows.Count; member++)
        {
            var row = rows[member]!.AsArray();
            for (var power = 0; power < row.Count; power++)
            {
                flags[member * 0x22 + power] = row[power]!.GetValue<byte>();
            }
        }
    }

    // ---- the projection

    /// <summary>Every modelled cell of the world under the names of the case's state, flattened ("combat[3].hit_points", "targeting.9420").</summary>
    public SortedDictionary<string, long> Project(IEnumerable<string> keys)
    {
        var world = World;
        var cells = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            switch (key)
            {
                case "mode": cells[key] = world.Registers.Mode; break;
                case "selected": cells[key] = world.Registers.SelectedActor; break;
                case "current_actor": cells[key] = world.Engine.Input.CursorSource; break;
                case "input_actor": cells[key] = (short)world.CombatState.TurnActor; break;
                case "cursor_mode": cells[key] = world.Engine.Input.UpdateMode; break;
                case "combat_first_round": cells[key] = world.CombatState.FirstRound ? 1 : 0; break;
                case "combat_saved_selected": cells[key] = world.CombatState.SavedActor; break;
                case "combat_actor_scratch": cells[key] = (short)world.CombatState.CycleCursor; break;
                case "death_count": cells[key] = world.CombatState.DeathCount; break;
                case "game_time": cells[key] = world.Registers.Time; break;
                case "random_state": cells[key] = world.Random.State; break;
                case "camera":
                    cells["camera[0]"] = world.Engine.View.X;
                    cells["camera[1]"] = world.Engine.View.Y;
                    break;
                case "death_queue":
                    for (var i = 0; i < CombatState.Pool; i++)
                    {
                        cells[$"death_queue[{i}]"] = world.CombatState.DeathQueue[i];
                    }
                    break;
            }
        }
        return cells;
    }

    /// <summary>The cells a state names under one of the modelled families, flattened as <see cref="Project"/> does, read from the world.</summary>
    public SortedDictionary<string, long> ProjectLike(JsonObject shape)
    {
        var cells = Project(shape.Select(p => p.Key).Where(k => Modelled.Contains(k) && k is not ("targeting" or "combat" or "turns" or "actors" or "catalog")));
        foreach (var list in Rows.Where(r => shape[r] is JsonArray))
        {
            foreach (var row in shape[list]!.AsArray())
            {
                var index = row!["index"]!.GetValue<int>();
                foreach (var field in row.AsObject().Select(p => p.Key).Where(k => k != "index"))
                {
                    cells[$"{list}[{index}].{field}"] = ReadRow(list, index, field);
                }
            }
        }
        if (shape["targeting"] is JsonObject targeting)
        {
            ProjectTargeting(targeting, cells);
        }
        return cells;
    }

    /// <summary>The cells a state holds under the modelled families, flattened the same way (the expected side of a comparison).</summary>
    public static SortedDictionary<string, long> Flatten(JsonObject state, IEnumerable<string>? only = null)
    {
        var cells = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var (key, value) in state.Where(p => Modelled.Contains(p.Key) && (only is null || only.Contains(p.Key))))
        {
            switch (value)
            {
                case JsonValue v when v.TryGetValue<long>(out var n):
                    cells[key] = n;
                    break;
                case JsonArray a when key == "camera":
                    cells["camera[0]"] = a[0]!.GetValue<long>();
                    cells["camera[1]"] = a[1]!.GetValue<long>();
                    break;
                case JsonArray a when key == "death_queue":
                    for (var i = 0; i < a.Count; i++)
                    {
                        cells[$"death_queue[{i}]"] = a[i]!.GetValue<long>();
                    }
                    break;
                case JsonArray rows when Rows.Contains(key):
                    foreach (var row in rows)
                    {
                        var index = row!["index"]!.GetValue<int>();
                        foreach (var (field, cell) in row.AsObject().Where(c => c.Key != "index"))
                        {
                            cells[$"{key}[{index}].{field}"] = cell!.GetValue<long>();
                        }
                    }
                    break;
                case JsonObject t when key == "targeting":
                    FlattenTargeting(t, cells);
                    break;
            }
        }
        return cells;
    }

    private long ReadRow(string list, int index, string field)
    {
        var world = World;
        switch (list)
        {
            case "catalog":
                return field == "kind" ? (byte)world.Objects.Entry(index).Kind : world.Objects.Entry(index).Index;
            case "actors":
                {
                    var (offset, width, signed) = WorldFieldTables.ActorFields[field];
                    return WorldFieldTables.Read(world.Actors.Records[(index * ActorTable.RecordSize + offset)..], width, signed);
                }
            case "combat":
                {
                    var (offset, type) = _combatFields[field];
                    var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
                    return Get(world.Objects.Pool(ObjectKind.Combatant)!.AsSpan(index * stride + offset), type);
                }
            default:
                return ReadTurn(index, field);
        }
    }

    private static void FlattenTargeting(JsonObject targeting, SortedDictionary<string, long> cells)
    {
        foreach (var (name, value) in targeting["words"]!.AsObject())
        {
            cells[$"targeting.{name}"] = value!.GetValue<long>();
        }
        foreach (var name in new[] { "942a", "942b" })
        {
            cells[$"targeting.{name}"] = targeting["bytes"]![name]!.GetValue<long>();
        }
        cells["targeting.descriptor_offset"] = targeting["descriptor_offset"]!.GetValue<long>();
        cells["targeting.candidate_type"] = targeting["candidate_type"]!.GetValue<long>();
        var rows = targeting["party_power_bytes"]!.AsArray();
        for (var member = 0; member < rows.Count; member++)
        {
            for (var power = 0; power < rows[member]!.AsArray().Count; power++)
            {
                cells[$"targeting.power[{member}][{power}]"] = rows[member]![power]!.GetValue<long>();
            }
        }
    }

    private void ProjectTargeting(JsonObject shape, SortedDictionary<string, long> cells)
    {
        var t = World.Targeting.State;
        cells["targeting.9418"] = t.Aux2;
        cells["targeting.941a"] = t.Aux;
        cells["targeting.941c"] = t.SecondY;
        cells["targeting.941e"] = t.SecondX;
        cells["targeting.9420"] = t.Y;
        cells["targeting.9422"] = t.X;
        cells["targeting.9424"] = t.Target;
        cells["targeting.9426"] = t.Caster;
        cells["targeting.9428"] = t.Power;
        cells["targeting.942d"] = t.CursorLegal ? 1 : 0;
        cells["targeting.942a"] = t.FirstChosen ? 1 : 0;
        cells["targeting.942b"] = t.Level;
        // the descriptor pointer is image 3CB4:0030 + 32 * power once a targeting has begun; the static type byte of descriptor 141 is the harness's candidate
        cells["targeting.descriptor_offset"] = t.RecordOffset;
        cells["targeting.candidate_type"] = new PowerRecord(World.Targeting.Powers!.Record(shape["candidate_index"]!.GetValue<int>())).Kind;
        var flags = World.CombatState.PowerFlags;
        var rows = shape["party_power_bytes"]!.AsArray();
        for (var member = 0; member < rows.Count; member++)
        {
            for (var power = 0; power < rows[member]!.AsArray().Count; power++)
            {
                cells[$"targeting.power[{member}][{power}]"] = flags[member * 0x22 + power];
            }
        }
    }

    /// <summary>How many cells the last <see cref="Differences"/> compared.</summary>
    public int Compared { get; private set; }

    /// <summary>The differences between the world's cells and the expected state's, for the cells <paramref name="expected"/> names.</summary>
    public List<string> Differences(JsonObject expected, IEnumerable<string>? only = null, IEnumerable<string>? except = null)
    {
        var want = Flatten(expected, only);
        Compared = want.Count;
        var got = ProjectLike(expected);
        var skip = except?.ToArray() ?? [];
        return [.. want.Where(p => !skip.Any(s => p.Key.StartsWith(s, StringComparison.Ordinal)))
            .Where(p => !got.TryGetValue(p.Key, out var value) || value != p.Value)
            .Select(p => $"{p.Key}: original {p.Value}, C# {(got.TryGetValue(p.Key, out var v) ? v.ToString() : "absent")}")];
    }

    // ---- typed cells

    private static int Width(string type) => type[1..] switch { "8" => 1, "16" => 2, _ => 4 };

    private static long Get(ReadOnlySpan<byte> at, string type) => WorldFieldTables.Read(at, Width(type), type[0] == 'i');

    private static void Put(Span<byte> at, int width, long value)
    {
        switch (width)
        {
            case 1: at[0] = (byte)value; break;
            case 2: BinaryPrimitives.WriteInt16LittleEndian(at, (short)value); break;
            default: BinaryPrimitives.WriteInt32LittleEndian(at, (int)value); break;
        }
    }
}
