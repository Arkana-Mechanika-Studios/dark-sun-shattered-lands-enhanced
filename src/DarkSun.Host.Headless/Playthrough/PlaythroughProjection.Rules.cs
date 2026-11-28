using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Time;
using DarkSun.Persistence;

namespace DarkSun.Host.Headless.Playthrough;

// The rules part of the playthrough projection (part "prules"): the families the original reads in the recorder (not published)
// project() (record offsets and widths: oracle/contracts/{combat,step6,powers}/types.json), read here from the typed C# world.
internal static partial class PlaythroughProjection
{
    private static readonly string[] RuleFamilies =
    [
        "characters", "combat", "combat_actor_scratch", "combat_defeat", "combat_first_round", "combat_saved_selected", "death_count", "death_queue",
        "effect_count", "effects", "inventory", "item_templates", "items", "party_power_flags", "pool_counts", "power_descriptors", "power_queue",
        "power_queue_depth", "power_repeat_counter", "queued_effect_count", "queued_effects", "timed_clocks", "timed_queues", "turns",
    ];

    // (offset, name, type) as the oracle's layouts list them; a type is i/u and the width in bits
    private static readonly (int Offset, string Name, string Type)[] CombatRecord =
    [
        (0, "hit_points", "i16"), (2, "psionic_points", "i16"), (4, "character_index", "i16"), (6, "external_id", "i16"), (8, "ready_item", "i16"),
        (10, "weapon", "i16"), (12, "pack", "i16"), (22, "special_attack", "u8"), (23, "special_defense", "u8"), (24, "icon", "i16"),
        (26, "armor_class", "i8"), (27, "movement", "i8"), (28, "status", "i8"), (29, "allegiance", "u8"), (31, "thac0", "i8"), (32, "priority", "u8"),
        (33, "flags", "u8"), (34, "strength", "u8"), (35, "dexterity", "u8"), (36, "constitution", "u8"), (37, "intelligence", "u8"),
        (38, "wisdom", "u8"), (39, "charisma", "u8"), (56, "last_direction", "i16"),
    ];

    private static readonly (int Offset, string Name, string Type)[] ItemRecord =
    [
        (0, "external_id", "i16"), (2, "quantity_or_counter", "i16"), (4, "next_item", "i16"), (6, "value", "i16"), (8, "pack", "i16"),
        (10, "template_index", "i16"), (12, "icon", "i16"), (14, "counter", "i8"), (15, "context", "u8"), (16, "priority", "u8"), (17, "position", "i8"),
        (18, "name_link", "i16"), (20, "tail", "i8"),
    ];

    private static readonly (int Offset, string Name, string Type)[] TemplateRecord =
    [
        (0, "equipment_class", "u16"), (2, "damage_type", "u16"), (4, "weight", "i16"), (6, "word_06", "i16"), (8, "material", "u8"),
        (9, "slot_class", "u8"), (10, "range", "u8"), (11, "attacks", "u8"), (12, "damage_sides", "u8"), (13, "damage_count", "u8"),
        (14, "damage_bonus", "i8"), (15, "flags", "u8"), (16, "legal_classes", "u16"), (18, "byte_12", "i8"), (19, "byte_13", "i8"),
    ];

    private static readonly (int Offset, string Name, string Type)[] CharacterRecord =
    [
        (8, "base_hit_points", "i16"), (12, "base_psionic_points", "i16"), (18, "legal_classes", "u16"), (24, "field_18", "i8"),
        (41, "magic_resistance", "i8"), (60, "allegiance", "u8"), (62, "spell_group", "u8"), (70, "psionic_group", "u8"),
        .. Enumerable.Range(27, 12).Concat(Enumerable.Range(54, 6)).Select(i => (i, $"byte_{i:x2}", "i8")),
        (10, "maximum_hit_points", "i16"), (14, "load_word", "i16"), (16, "external_id", "i16"),
    ];

    private static readonly (int Offset, string Name, string Type)[] DescriptorRecord =
    [
        (1, "range_base", "i16"), (3, "range_step", "u8"), (7, "field_07", "i16"), (9, "reach_base", "i16"), (11, "reach_step", "u8"),
        (12, "target_kind", "u8"), (13, "field_0d", "i16"), (16, "field_10", "i8"), (17, "flags_11", "u16"), (20, "field_14", "i16"),
        (22, "field_16", "i8"), (23, "reach_condition", "u8"), (25, "field_19", "i8"), (26, "damage_mask", "u16"), (31, "saving_throw", "u8"),
    ];

    private static readonly (int Offset, string Name, string Type)[] QueuedPowerRecord =
    [
        (0, "word_00", "i16"), (2, "word_02", "i16"), (4, "word_04", "i16"), (6, "word_06", "i16"), (8, "word_08", "i16"), (10, "word_0a", "i16"),
        (12, "byte_0c", "u8"), (13, "byte_0d", "u8"),
    ];

    private static readonly (int Offset, string Name, string Type)[] NodeRecord =
    [
        (0, "operation", "i8"), (1, "parent_or_count", "i8"), (2, "kind", "u16"), (4, "pool_index", "i16"), (6, "attachment_field", "i16"),
        (8, "payload", "u16"),
    ];

    private const int GraphNodes = 80, GraphNodeSize = 10;

    private static void ProjectRules(PlayedGame game, JsonObject state, List<string> unmodelled, bool experience)
    {
        var world = game.World;
        var objects = world.Objects;
        var combat = world.CombatState;

        // ---- combat records and the turn machine
        var pool = objects.Pool(ObjectKind.Combatant);
        var combatStride = objects.Layout.Stride(ObjectKind.Combatant);
        state["combat"] = Rows(CombatState.Pool, i => Record(pool, i * combatStride, CombatRecord));
        state["turns"] = Rows(CombatState.Pool, i => Turn(combat, i));
        state["death_count"] = combat.DeathCount;
        state["death_queue"] = Ints(combat.DeathQueue.Select(v => (int)v));
        state["combat_first_round"] = combat.FirstRound ? 1 : 0;
        state["combat_saved_selected"] = combat.SavedActor;
        state["combat_defeat"] = world.GameOver ? 1 : 0;
        state["combat_actor_scratch"] = (short)combat.CycleCursor;

        // ---- the effect list and the queued effects
        if (world.Effects is { } effects)
        {
            var table = effects.Table;
            state["effect_count"] = table.Count;
            state["effects"] = Rows(EffectTable.Capacity, i => new JsonObject
            {
                ["auxiliary"] = table.Auxiliary(i), ["countdown"] = table.Countdown(i), ["kind"] = table.Kind(i), ["owner"] = table.Owner(i),
                ["parameter"] = table.Parameter(i), ["serial"] = table.Serial(i), ["source"] = table.Source(i),
            });
        }
        else
        {
            unmodelled.AddRange(["effect_count", "effects"]);
        }
        var queued = world.Time.Pool;
        state["queued_effect_count"] = queued.Count;
        state["queued_effects"] = Rows(QueuedEffectPool.Capacity, i => new JsonObject { ["kind"] = queued.Kind(i), ["owner"] = queued.Owner(i) });

        // ---- characters, items, templates (the pools; the templates are the ones the items refer to)
        var characters = objects.Pool(ObjectKind.Character);
        var characterStride = objects.Layout.Stride(ObjectKind.Character);
        var items = objects.Pool(ObjectKind.Item);
        var itemStride = objects.Layout.Stride(ObjectKind.Item);
        var templates = objects.Pool(ObjectKind.ItemTemplate);
        var templateStride = objects.Layout.Stride(ObjectKind.ItemTemplate);
        var characterCount = (characters?.Length ?? 0) / characterStride;
        var itemCount = (items?.Length ?? 0) / itemStride;
        var templateCount = (templates?.Length ?? 0) / templateStride;
        state["characters"] = Rows(characterCount, i =>
        {
            var row = Record(characters, i * characterStride, CharacterRecord);
            if (experience)
            {
                // party-character-experience.v1: GPLX fields 41 and 42, i32 at the record's offsets 0 (experience) and 4 (the high-water value)
                row["experience"] = WorldFieldTables.Read(characters!.AsSpan(i * characterStride), 4, true);
                row["highest_experience"] = WorldFieldTables.Read(characters!.AsSpan(i * characterStride + 4), 4, true);
            }
            return row;
        });
        state["items"] = Rows(itemCount, i => Record(items, i * itemStride, ItemRecord));
        var referenced = Enumerable.Range(0, itemCount).Select(i => (int)BinaryPrimitives.ReadInt16LittleEndian(items!.AsSpan(i * itemStride + 10)))
            .Where(t => t >= 0 && t < templateCount).Distinct().Order().ToList();
        state["item_templates"] = new JsonArray([.. referenced.Select(i => (JsonNode)Row(i, Record(templates, i * templateStride, TemplateRecord)))]);
        state["pool_counts"] = new JsonObject { ["characters"] = characterCount, ["items"] = itemCount, ["templates"] = templateCount };

        // ---- the power engine: the executable's descriptors, the party's prepared flags, the deferred queue
        if (world.PowerTable is { } powers)
        {
            state["power_descriptors"] = Rows(196, i => Record(powers.Record(i).ToArray(), 0, DescriptorRecord));
        }
        else
        {
            unmodelled.Add("power_descriptors");
        }
        state["party_power_flags"] = new JsonArray([.. Enumerable.Range(0, 4)
            .Select(member => (JsonNode)Ints(Enumerable.Range(0, 34).Select(p => (int)combat.PowerFlags[member * 0x22 + p])))]);
        state["power_queue_depth"] = world.Powers.DeferredTop;
        state["power_repeat_counter"] = world.Targeting.State.Scratch;
        state["power_queue"] = Rows(6, i =>
        {
            var row = Record(world.Powers.DeferredRecord(i).ToArray(), 0, QueuedPowerRecord);
            row["tag"] = (short)world.Powers.DeferredTag(i);
            return row;
        });

        // ---- the timed events: the two clocks (game time, the engine clock) and the two queues
        state["timed_clocks"] = Rows(2, i => new JsonObject
        {
            // the pointers address the game-time register (3781:035B) and the engine clock (DS:11D6): their offsets are the executable's
            ["divisor"] = world.Time.DivisorOf(i), ["pointer"] = PresentPointer(i == 0 ? 0x35B : 0x11D6), ["value"] = world.Time.RawClock(i),
        });
        state["timed_queues"] = Rows(2, q =>
        {
            var queue = world.Time.Queue;
            var rows = new JsonArray();
            for (var i = 0; i < queue.Count(q); i++)
            {
                var payload = queue.Payload(q, i).ToArray();
                var kind = queue.Kind(q, i);
                var row = new JsonObject
                {
                    ["due"] = queue.Due(q, i), ["index"] = i, ["kind"] = kind,
                    ["payload_words"] = Ints(Enumerable.Range(0, 6).Select(w => (int)BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(2 * w)))),
                };
                if (kind is 6 or 7)
                {
                    row["owner"] = BinaryPrimitives.ReadInt16LittleEndian(payload);
                    row["selector"] = payload[2];
                }
                rows.Add(row);
            }
            return new JsonObject { ["capacity"] = queue.Capacity(q), ["count"] = queue.Count(q), ["pointer"] = PresentPointer(), ["records"] = rows };
        });

        state["inventory"] = Inventory(world);
    }

    // the inventory screens' UI state: the cells the C# keeps in InventoryState and the character screens
    private static JsonObject Inventory(GameWorld world)
    {
        var s = world.Inventory.State;
        var open = world.Screens.Open == CharacterScreen.Inventory;
        var graphs = new JsonArray();
        for (var i = 0; i < 5; i++)
        {
            // the graph buffers are held by far pointer in the original, present while a screen has allocated them
            var buffer = i < 4 ? s.CharacterGraphs[i] : s.SixCellGraph;
            // the six-cell graph exists only while a container counterpart's six cells are open (sub_8AE3A)
            var present = i < 4 ? open : world.Containers.IsOpen;
            graphs.Add(new JsonObject
            {
                ["graph"] = present ? Graph(buffer) : null,
                ["name"] = i < 4 ? $"party_{i}" : "six_cell",
                ["pointer"] = present ? PresentPointer() : AbsentPointer(),
            });
        }
        var pointers = new JsonObject();
        foreach (var name in new[] { "active_character", "active_combat", "active_window", "details_window", "inventory_window", "six_cell_window", "statistics_window" })
        {
            // the active actor's records (DS:119C / 11A0) stay set once an inventory opened; the windows exist while it is open
            var present = name switch
            {
                "active_character" or "active_combat" => s.ActiveRecordsSet,
                // the automap's window is the active window while it is open (DS:11A4: the window the GUI manager last made current)
                "active_window" => open || world.Automap.IsOpen,
                "inventory_window" => open,
                // The recorded sessions (stage 3): the statistics screen's window (40DE:0000) and the item details' (40DF:0000)
                "statistics_window" => world.Screens.Open == CharacterScreen.Statistics,
                "details_window" => world.Screens.DetailsOpen || world.ItemUse.DetailsWindowHeld,
                "six_cell_window" => world.Containers.IsOpen,
                _ => false,
            };
            pointers[name] = present ? PresentPointer() : AbsentPointer();
        }
        return new JsonObject
        {
            ["active_actor"] = s.ActiveActor, ["active_index"] = s.ActiveIndex, ["active_mode"] = s.ActiveMode, ["active_prompt"] = s.ActivePrompt,
            ["cell_map"] = Ints((s.CellMapPresent ? s.CellMap : []).Select(v => (int)v)),
            ["cell_map_pointer"] = s.CellMapPresent ? PresentPointer() : AbsentPointer(),
            ["character_dialog"] = s.CharacterDialog, ["currency"] = s.Currency, ["details_item"] = s.DetailsItem, ["details_toggle"] = s.DetailsToggle,
            ["details_use"] = s.DetailsUse, ["graphs"] = graphs, ["held_graph"] = Graph(s.HeldGraph), ["held_node"] = s.HeldNode,
            ["held_owner"] = s.HeldOwner, ["passive_wear"] = world.Powers.PassivePower ? 1 : 0, ["pending_descriptor"] = s.PendingDescriptor,
            ["pointers"] = pointers, ["portrait_target"] = s.PortraitTarget, ["region_mode"] = world.SceneMode, ["secondary_owner"] = s.SecondaryOwner,
            ["selected_actor"] = s.SelectedActor, ["selection_words"] = Ints(s.SelectionWords.Select(v => (int)v)),
            ["six_cell_nodes"] = Ints(s.SixCellNodes.Select(v => (int)v)), ["six_cell_owner"] = s.SixCellOwner, ["six_cell_state"] = s.SixCellState,
        };
    }

    // all 80 nodes, the count and the first terminator (step6.graph)
    private static JsonObject Graph(byte[] buffer)
    {
        var nodes = Rows(GraphNodes, i => Record(buffer, i * GraphNodeSize, NodeRecord));
        var terminator = Enumerable.Range(0, GraphNodes).Where(i => (sbyte)buffer[i * GraphNodeSize] == -1).Select(i => (int?)i).FirstOrDefault();
        return new JsonObject
        {
            ["count"] = (sbyte)buffer[1], ["nodes"] = nodes, ["terminator"] = terminator is { } t ? JsonValue.Create(t) : null,
        };
    }

    private static JsonObject Turn(CombatState s, int pool) => new()
    {
        ["actions"] = (int)s.ActionWords[pool], ["ai_state"] = (sbyte)s.TargetFound[pool], ["attack_count"] = s.BlowsUsed[pool],
        ["attack_direction"] = (sbyte)s.FirstAttackDirection[pool], ["attack_slot"] = s.Swings[pool], ["hit"] = s.Acted[pool], ["movement"] = s.Moves(pool),
        ["priority"] = s.Initiative[pool], ["target"] = s.PlannedTarget[pool], ["target_auxiliary"] = s.Waiting[pool], ["tie_break"] = s.TieBreak[pool],
    };

    // a DOS far pointer the C# has no memory for: present, its values not derivable
    private static JsonObject PresentPointer(int offset = 0) => new() { ["linear"] = 0, ["offset"] = offset, ["present"] = true, ["segment"] = 0 };

    private static JsonArray Ints(IEnumerable<int> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v))]);

    private static JsonArray Rows(int count, Func<int, JsonObject> row) => new([.. Enumerable.Range(0, count).Select(i => (JsonNode)Row(i, row(i)))]);

    private static JsonObject Row(int index, JsonObject cells)
    {
        cells["index"] = index;
        return cells;
    }

    private static JsonObject Record(byte[]? bytes, int at, (int Offset, string Name, string Type)[] layout)
    {
        var row = new JsonObject();
        foreach (var (offset, name, type) in layout)
        {
            var width = type[1..] switch { "8" => 1, "16" => 2, _ => 4 };
            row[name] = WorldFieldTables.Read(bytes.AsSpan(at + offset), width, type[0] == 'i');
        }
        return row;
    }
}
