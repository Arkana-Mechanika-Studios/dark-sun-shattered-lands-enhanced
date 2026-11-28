using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Host.Headless;

/// <summary>
/// The product-method adapter for the second differential wave: GUI layout and windows, character
/// creation and progression, inventory and trade rules, and the remaining pure powers. Each case rebuilds the typed state the original function reads,
/// calls the product method, and writes the exit state back; no rule is implemented here. Callback values are opaque tokens that are never invoked.
/// </summary>
// orig: the generated-input differential oracle, next-pure-41 and next-edges-5 entries; tests: DifferentialCommandTests
internal static class DifferentialNext
{
    private static readonly HashSet<string> Keys =
    [
        "rectangle_normalize", "window_message_callback", "window_after_callback", "window_before_callback", "window_state", "region_clear", "region_set",
        "region_copy", "region_add", "region_bounds", "region_empty", "region_copy_wrapper", "region_touches", "region_intersect_rectangle", "region_intersect",
        "ebox_sum_heights", "ebox_visible_range", "character_sum_three", "character_class_count", "character_constitution_bonus", "character_hit_points",
        "character_hit_dice", "character_to_hit", "character_maximum_hp", "character_saves", "character_legal_classes", "character_group_levels",
        "character_roll_hp", "inventory_has_held", "inventory_resolve_template", "inventory_item_menu", "inventory_equipment_filter", "power_range",
        "power_reach", "power_race_one_seven", "power_race_one_seven_twelve", "power_ogre_high", "power_race_fourteen", "power_race_nine",
        "power_resistance_percent", "power_resistance_roll",
    ];

    private static readonly (string Name, int At, int Count)[] CharacterFields =
    [
        ("character_prefix", 0, 24), ("race", 24, 1), ("character_25_28", 25, 4), ("constitution", 29, 1), ("character_30_32", 30, 3), ("classes", 33, 3),
        ("levels", 36, 3), ("character_39_62", 39, 24), ("highest_levels", 63, 3), ("character_tail", 66, 5),
    ];

    private static readonly (string Name, int At, int Count)[] CombatFields = [("combat_prefix", 0, 36), ("combat_constitution", 36, 1), ("combat_tail", 37, 21)];

    private static readonly object ExecutableLock = new();
    private static byte[]? _executable;
    private static string? _executableSha256;

    [ThreadStatic]
    private static string? _expectedExecutableSha256;

    /// <summary>The request's original_exe_sha256; the creation tables are read only from an executable with this hash. Per thread: a request is answered on the thread that reads it, so two requests in one process (parallel tests) never see each other's.</summary>
    public static string? ExpectedExecutableSha256 { get => _expectedExecutableSha256; set => _expectedExecutableSha256 = value; }

    /// <summary>Whether this wave handles a function key.</summary>
    public static bool Supports(string key) => Keys.Contains(key);

    /// <summary>The player's DSUN.EXE from the game folder (the product's resolver), else the file named by DSUN_DIFFERENTIAL_EXE; its hash must match the request's.</summary>
    internal static byte[] PlayerExecutable()
    {
        var expected = ExpectedExecutableSha256?.ToLowerInvariant();
        lock (ExecutableLock)
        {
            // the cache keeps the file's bytes and hash, but every request is still checked against its own hash
            if (_executable is null)
            {
                var folder = GameDirectory.Locate();
                var raw = (folder is null ? GameFiles.TryReadFile(Environment.GetEnvironmentVariable("DSUN_DIFFERENTIAL_EXE") ?? "") : GameFiles.TryReadExecutable(folder))
                    ?? throw new InvalidDataException("The player's DSUN.EXE was not found (DSUN_GAME, dsun.local.json or DSUN_DIFFERENTIAL_EXE)");
                (_executable, _executableSha256) = (raw, Convert.ToHexStringLower(SHA256.HashData(raw)));
            }
            if (expected is null || _executableSha256 != expected)
            {
                throw new InvalidDataException("The player's DSUN.EXE hash differs from the request's original_exe_sha256");
            }
            return _executable;
        }
    }

    internal static int N(JsonObject o, string k) => checked((int)o[k]!.GetValue<long>());

    internal static byte[] B(JsonObject o, string k) => o[k]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();

    internal static int[] V(JsonObject o, string k) => o[k]!.AsArray().Select(x => checked((int)x!.GetValue<long>())).ToArray();

    internal static void Put(JsonObject o, string k, IEnumerable<int> v) => o[k] = JsonSerializer.SerializeToNode(v.ToArray());

    internal static GuiRectangle R(int[] v, int at = 0) => new(v[at], v[at + 1], v[at + 2], v[at + 3]);

    internal static int[] W(GuiRectangle r) => [r.Left, r.Top, r.Right, r.Bottom];

    /// <summary>A region restored from the case's count, bounds and sixteen rectangles (all slots, used or not).</summary>
    internal static GuiRegion Region(JsonObject s, string prefix)
    {
        var region = new GuiRegion();
        var values = V(s, prefix + "_rectangles");
        region.Restore((ushort)N(s, prefix + "_count"), Enumerable.Range(0, GuiRegion.Capacity).Select(i => R(values, i * 4)).ToArray());
        region.Bounds = R(V(s, prefix + "_bounds"));
        return region;
    }

    internal static void ReadRegion(JsonObject s, string prefix, GuiRegion region)
    {
        s[prefix + "_count"] = region.Count;
        Put(s, prefix + "_bounds", W(region.Bounds));
        Put(s, prefix + "_rectangles", Enumerable.Range(0, GuiRegion.Capacity).SelectMany(i => W(region[i])));
    }

    private static byte[] Record(JsonObject s, int size, (string Name, int At, int Count)[] fields)
    {
        var record = new byte[size];
        foreach (var f in fields.Where(f => s.ContainsKey(f.Name)))
        {
            if (f.Count == 1)
            {
                record[f.At] = (byte)N(s, f.Name);
            }
            else
            {
                B(s, f.Name).CopyTo(record, f.At);
            }
        }
        return record;
    }

    private static void ReadRecord(JsonObject s, byte[] record, (string Name, int At, int Count)[] fields)
    {
        foreach (var f in fields.Where(f => s.ContainsKey(f.Name)))
        {
            if (f.Count == 1)
            {
                s[f.Name] = record[f.At];
            }
            else
            {
                Put(s, f.Name, record.AsSpan(f.At, f.Count).ToArray().Select(x => (int)x));
            }
        }
    }

    /// <summary>A world owning one item, one combat, one character and one template record, all as combatant 0.</summary>
    private static GameWorld World(byte[] character, byte[] combat, byte[]? item = null, byte[]? template = null, byte kind = 2)
    {
        var layout = new ObjectLayout(new short[ObjectLayout.Kinds * ObjectLayout.FieldCount], new byte[ObjectLayout.FieldCount], [21, 58, 25, 71, 20]);
        var store = new ObjectStore(layout, [kind, 0, 0], new byte[]?[] { item ?? new byte[21], combat, new byte[25], character, template ?? new byte[20] });
        return new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { }));
    }

    /// <summary>Calls the product method for a function key, updating the state object to the exit state, and returns its value (0 for void).</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        if (key == "rectangle_normalize")
        {
            var rectangle = R(V(s, "rectangle"));
            var normalized = GuiRectangles.Normalize(ref rectangle);
            Put(s, "rectangle", W(rectangle));
            return normalized;
        }
        if (key == "window_state")
        {
            return new GuiWindowList().State(N(a, "id"));
        }
        if (key.StartsWith("window_"))
        {
            return InvokeWindow(key, a, s);
        }
        if (key.StartsWith("region_"))
        {
            return InvokeRegion(key, s);
        }
        if (key.StartsWith("ebox_"))
        {
            return InvokeEbox(key, a, s);
        }
        if (key == "character_sum_three")
        {
            return CharacterRules.Sum3(B(s, "bytes"));
        }
        var character = Record(s, 71, CharacterFields);
        var combat = Record(s, 58, CombatFields);
        if (key.StartsWith("character_"))
        {
            return InvokeCharacter(key, a, s, character, combat);
        }
        if (key.StartsWith("inventory_"))
        {
            return InvokeInventory(key, a, s, character, combat);
        }
        return InvokePower(key, a, s);
    }

    /// <summary>The three callback setters: tokens map to distinct delegates and back by reference; token 0 is null; no callback is invoked.</summary>
    private static long InvokeWindow(string key, JsonObject a, JsonObject s)
    {
        var tokens = s["callbacks"]!.AsArray().Select(x => (uint)x!.GetValue<long>()).ToArray();
        var identities = new Dictionary<Delegate, uint>();
        Func<GuiMessage, int>? Message(uint token)
        {
            if (token == 0)
            {
                return null;
            }
            Func<GuiMessage, int> d = _ => unchecked((int)token);
            identities.Add(d, token);
            return d;
        }
        Func<GuiOpenWindow, int>? Draw(uint token)
        {
            if (token == 0)
            {
                return null;
            }
            Func<GuiOpenWindow, int> d = _ => unchecked((int)token);
            identities.Add(d, token);
            return d;
        }
        var window = new GuiOpenWindow(new GuiControls([])) { MessageCallback = Message(tokens[0]), AfterControlsCallback = Draw(tokens[1]), BeforeControlsCallback = Draw(tokens[2]) };
        var present = N(a, "present") != 0 ? window : null;
        var token = (uint)a["callback"]!.GetValue<long>();
        var answer = key switch
        {
            "window_message_callback" => GuiWindowCallbacks.SetMessageCallback(present, Message(token)),
            "window_after_callback" => GuiWindowCallbacks.SetAfterControlsCallback(present, Draw(token)),
            _ => GuiWindowCallbacks.SetBeforeControlsCallback(present, Draw(token)),
        };
        uint Identity(Delegate? d) => d is null ? 0 : identities[d];
        s["callbacks"] = JsonSerializer.SerializeToNode(new[] { Identity(window.MessageCallback), Identity(window.AfterControlsCallback), Identity(window.BeforeControlsCallback) });
        return answer;
    }

    /// <summary>The ten region operations over restored 16-slot regions.</summary>
    private static long InvokeRegion(string key, JsonObject s)
    {
        var first = Region(s, "region");
        var other = s.ContainsKey("other_count") ? Region(s, "other") : null;
        var output = s.ContainsKey("output_count") ? Region(s, "output") : null;
        var rectangle = s.ContainsKey("rectangle") ? R(V(s, "rectangle")) : default;
        var value = key switch
        {
            "region_clear" => first.Clear(),
            "region_set" => first.SetToRectangle(rectangle),
            "region_copy" or "region_copy_wrapper" => GuiRegion.Copy(first, other),
            "region_empty" => first.IsEmpty() ? 1 : 0,
            "region_add" => first.Add(rectangle),
            "region_bounds" => GuiRegionBounds.Recompute(first),
            "region_touches" => first.Touches(rectangle) ? 1 : 0,
            "region_intersect_rectangle" => GuiRegion.IntersectRectangle(first, rectangle, output!),
            _ => GuiRegion.Intersect(first, other!, output!),
        };
        ReadRegion(s, "region", first);
        if (other is not null)
        {
            ReadRegion(s, "other", other);
        }
        if (output is not null)
        {
            ReadRegion(s, "output", output);
        }
        return value;
    }

    /// <summary>The editor height sum and visible line range over a restored 64-pair height list.</summary>
    private static long InvokeEbox(string key, JsonObject a, JsonObject s)
    {
        WordList.Create(out var starts, 64);
        GuiLists.CreatePairList(out var heights, 64);
        var values = V(s, "line_heights");
        heights!.RestoreCells(values.Select(v => (short)v).ToArray());
        heights.RestoreCount(N(s, "line_count"));
        var box = new GuiEbox(starts!, heights);
        long answer = 0;
        if (key == "ebox_sum_heights")
        {
            answer = box.SumLineHeights(N(a, "first"), N(a, "last"), out var total);
            s["total"] = (ushort)total;
        }
        else
        {
            box.Padding = N(s, "padding");
            box.Height = N(s, "height");
            box.SelectedLine = N(s, "selected");
            box.VisibleRange(out var first, out var last);
            s["first"] = (short)first;
            s["last"] = (short)last;
            s["padding"] = (short)box.Padding;
            s["height"] = (short)box.Height;
            s["selected"] = (short)box.SelectedLine;
        }
        Put(s, "line_heights", Enumerable.Range(0, PairList.FixedCapacity).SelectMany(i => new[] { (int)heights[i].X, (int)heights[i].Y }));
        s["line_count"] = heights.Count;
        return answer;
    }

    /// <summary>The character creation and progression rules over a 71-byte character record and a 58-byte combat record, with the executable's creation tables.</summary>
    private static long InvokeCharacter(string key, JsonObject a, JsonObject s, byte[] character, byte[] combat)
    {
        var world = World(character, combat);
        var rules = new CharacterRules(world, CreationTables.FromExecutable(PlayerExecutable()));
        if (s.ContainsKey("random_state"))
        {
            world.Random.State = (uint)s["random_state"]!.GetValue<long>();
        }
        long answer = 0;
        switch (key)
        {
            case "character_class_count":
                answer = rules.ClassCount(0);
                break;
            case "character_constitution_bonus":
                answer = rules.ConstitutionBonus(0);
                break;
            case "character_hit_points":
                answer = rules.HitPointsAtLevels(0);
                break;
            case "character_hit_dice":
                rules.SetBlows(0);   // the key keeps its old name: the recordings use it
                break;
            case "character_to_hit":
                answer = rules.ToHitBase(0);
                break;
            case "character_maximum_hp":
                answer = rules.MaximumHitPointsOf(0);
                break;
            case "character_saves":
                rules.SetSavingThrows(0);
                break;
            case "character_legal_classes":
                rules.SetLegalClasses(0);
                break;
            case "character_roll_hp":
                rules.RollLevelHitPoints(0, N(a, "class"), N(a, "level"));
                break;
            case "character_group_levels":
                var groups = new sbyte[8];
                answer = rules.ClassGroupLevels(0, groups, N(a, "count_all") != 0);
                Put(s, "group_levels", groups.Select(x => (int)x));
                break;
            default:
                throw new NotSupportedException(key);
        }
        ReadRecord(s, character, CharacterFields);
        ReadRecord(s, combat, CombatFields);
        if (s.ContainsKey("random_state"))
        {
            s["random_state"] = world.Random.State;
        }
        return answer;
    }

    /// <summary>The held-item predicate, template resolution, item interaction flags and equipment filter over a world owning one item and one template.</summary>
    private static long InvokeInventory(string key, JsonObject a, JsonObject s, byte[] character, byte[] combat)
    {
        var item = new byte[21];
        var template = s.ContainsKey("template") ? B(s, "template") : new byte[20];
        if (s.ContainsKey("item_prefix"))
        {
            B(s, "item_prefix").CopyTo(item, 0);
            B(s, "item_tail").CopyTo(item, 12);
            BinaryPrimitives.WriteUInt16LittleEndian(item.AsSpan(10), (ushort)N(s, "item_template"));
        }
        var world = World(character, combat, item, template, (byte)(a.ContainsKey("kind") ? N(a, "kind") : 2));
        long value;
        if (key == "inventory_has_held")
        {
            world.Inventory.State.HeldNode = (short)N(s, "held_node");
            value = world.ItemTrade.HasHeldItem ? 1 : 0;
            s["held_node"] = world.Inventory.State.HeldNode;
        }
        else
        {
            value = key switch
            {
                "inventory_resolve_template" => world.ItemTrade.ResolveItemTemplate(0),
                "inventory_item_menu" => world.ObjectMenu.ForItem(N(a, "item")),
                _ => world.Inventory.BasicFilter(0, 0, 0),
            };
        }
        if (s.ContainsKey("item_prefix"))
        {
            Put(s, "item_prefix", item[..10].Select(x => (int)x));
            s["item_template"] = BinaryPrimitives.ReadUInt16LittleEndian(item.AsSpan(10));
            Put(s, "item_tail", item[12..].Select(x => (int)x));
            Put(s, "template", template.Select(x => (int)x));
            ReadRecord(s, character, CharacterFields);
        }
        return value;
    }

    /// <summary>The remaining pure powers over an empty effect list and an owned class-9 combatant 0; any write to the records or the visual table is an error.</summary>
    private static long InvokePower(string key, JsonObject a, JsonObject s)
    {
        var combat = new byte[58];
        var character = new byte[71];
        character[33] = 9;
        character[24] = (byte)(s.ContainsKey("race") ? N(s, "race") : 1);
        character[36] = (byte)(s.ContainsKey("level") ? N(s, "level") : 1);
        character[41] = unchecked((byte)(s.ContainsKey("resistance") ? N(s, "resistance") : 0));
        var world = World(character, combat);
        if (s.ContainsKey("random_state"))
        {
            world.Random.State = (uint)s["random_state"]!.GetValue<long>();
        }
        if (s.ContainsKey("descriptor_bytes"))
        {
            var data = new byte[196 * 32];
            B(s, "descriptor_bytes").CopyTo(data, 0);
            world.PowerTable = ExecutablePowerTable.FromRecords(data);
        }
        var engine = world.Powers;
        byte[]? visualData = null;
        byte[]? visualBefore = null;
        if (key == "power_reach")
        {
            var row = new byte[32];
            B(s, "descriptor_prefix").CopyTo(row, 0);
            row[23] = (byte)N(s, "visual_index");
            B(s, "descriptor_tail").CopyTo(row, 24);
            var records = new byte[196 * 32];
            row.CopyTo(records, 0);
            world.PowerTable = ExecutablePowerTable.FromRecords(records);
            visualData = new byte[32 * 18];
            var flags = V(s, "visual_flags");
            for (var i = 0; i < 32; i++)
            {
                visualData[18 * i + 5] = (byte)flags[i];
            }
            visualBefore = (byte[])visualData.Clone();
            engine.GateTables = new PowerGateTables(visualData, new byte[0x400], new byte[0x200]);
        }
        var characterBefore = (byte[])character.Clone();
        var combatBefore = (byte[])combat.Clone();
        long result = key switch
        {
            "power_range" => world.Targeting.RangeAtLevel(N(a, "descriptor"), (byte)N(a, "level")),
            "power_reach" => world.Targeting.ReachOf(N(a, "descriptor"), (byte)N(a, "level")),
            "power_resistance_percent" => engine.ResistancePercent(0, (short)N(a, "descriptor"), (byte)N(a, "level")),
            "power_resistance_roll" => engine.ResistanceRoll(0, (short)N(a, "descriptor"), (byte)N(a, "level")) ? 1 : 0,
            "power_race_one_seven" => engine.RaceOneToSeven(0) ? 1 : 0,
            "power_race_one_seven_twelve" => engine.RaceOneToSevenOrTwelve(0) ? 1 : 0,
            "power_ogre_high" => engine.OgreHigh(0) ? 1 : 0,
            _ => world.Rules.IsRace(0, key == "power_race_fourteen" ? 14 : 9) ? 1 : 0,
        };
        if (!character.SequenceEqual(characterBefore) || !combat.SequenceEqual(combatBefore))
        {
            throw new InvalidDataException("Unexpected power record write");
        }
        if (s.ContainsKey("descriptor_bytes"))
        {
            Put(s, "descriptor_bytes", world.PowerTable!.Record(0).ToArray().Select(x => (int)x));
        }
        if (s.ContainsKey("descriptor_prefix"))
        {
            var row = world.PowerTable!.Record(0).ToArray();
            Put(s, "descriptor_prefix", row[..23].Select(x => (int)x));
            s["visual_index"] = row[23];
            Put(s, "descriptor_tail", row[24..].Select(x => (int)x));
        }
        if (visualData is not null)
        {
            if (!visualData.SequenceEqual(visualBefore!))
            {
                throw new InvalidDataException("Unexpected visual table write");
            }
            Put(s, "visual_flags", Enumerable.Range(0, 32).Select(i => (int)visualData[18 * i + 5]));
        }
        if (s.ContainsKey("random_state"))
        {
            s["random_state"] = world.Random.State;
        }
        return result;
    }
}
