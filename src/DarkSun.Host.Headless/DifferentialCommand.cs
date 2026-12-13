using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content.Graphics;
using DarkSun.Core;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Powers;

namespace DarkSun.Host.Headless;

/// <summary>
/// The C# side of the generated-input differential oracle: reads a
/// dsun.differential-request.v1 and writes a dsun.differential-response.v1. Every case calls the product method the original function was
/// reconstructed as and returns its value and the complete named exit state; a rule is never reimplemented here, and the request carries no expected values.
/// </summary>
// orig: the generated-input differential oracle; each case names the original function it exercises (symbolic identity and offset are in the request); tests: DifferentialCommandTests
internal static class DifferentialCommand
{
    public const string RequestSchema = "dsun.differential-request.v1";
    public const string ResponseSchema = "dsun.differential-response.v1";

    /// <summary>Runs the request and writes the response.</summary>
    /// <returns>0 when every case returned, 1 when some did not, 2 when the request itself was rejected (no response is written)</returns>
    public static int Run(string requestPath, string responsePath)
    {
        byte[] inputBytes;
        JsonObject request;
        Dictionary<string, JsonObject> definitions;
        try
        {
            inputBytes = File.ReadAllBytes(requestPath);
            request = JsonNode.Parse(inputBytes)!.AsObject();
            definitions = ReadDefinitions(request);
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException or InvalidOperationException or NullReferenceException or ArgumentException or FormatException)
        {
            Console.Error.WriteLine("differential: request rejected: " + e.Message);
            return 2;
        }
        DifferentialNext.ExpectedExecutableSha256 = request["original_exe_sha256"]!.GetValue<string>();
        var cases = new JsonArray();
        var returned = 0;
        foreach (var input in request["cases"]!.AsArray())
        {
            var output = Answer(definitions, input!.AsObject());
            if ((string?)output["status"] == "returned")
            {
                returned++;
            }
            cases.Add(output);
        }
        var response = new JsonObject
        {
            ["schema"] = ResponseSchema,
            ["request_sha256"] = Convert.ToHexStringLower(SHA256.HashData(inputBytes)),
            ["contracts_sha256"] = request["contracts_sha256"]!.DeepClone(),
            ["host"] = new JsonObject
            {
                ["name"] = "dsun-headless",
                ["adapter_sha256"] = HashAssembly(typeof(DifferentialCommand).Assembly),
                ["core_sha256"] = HashAssembly(typeof(Dice).Assembly),
                ["content_sha256"] = HashAssembly(typeof(Font).Assembly),
            },
            ["cases"] = cases,
        };
        File.WriteAllText(responsePath, response.ToJsonString());
        return returned == cases.Count ? 0 : 1;
    }

    /// <summary>Checks the request's schema, top-level fields, unique function keys and unique case ids; throws when the request is malformed.</summary>
    /// <returns>the function definitions by key</returns>
    private static Dictionary<string, JsonObject> ReadDefinitions(JsonObject request)
    {
        if (request["schema"]?.GetValue<string>() != RequestSchema)
        {
            throw new InvalidDataException("Request schema");
        }
        foreach (var name in new[] { "original_exe_sha256", "contracts_sha256", "seed" })
        {
            if (request[name] is null)
            {
                throw new InvalidDataException("Request lacks " + name);
            }
        }
        var definitions = new Dictionary<string, JsonObject>();
        foreach (var definition in request["functions"]!.AsArray())
        {
            if (!definitions.TryAdd(definition!["key"]!.GetValue<string>(), definition.AsObject()))
            {
                throw new InvalidDataException("Duplicate function definition");
            }
        }
        var ids = new HashSet<string>();
        foreach (var input in request["cases"]!.AsArray())
        {
            if (!ids.Add(input!["id"]!.GetValue<string>()) || input["function"] is null || input["arguments"] is not JsonObject || input["state"] is not JsonObject)
            {
                throw new InvalidDataException("Case shape or duplicate id");
            }
        }
        return definitions;
    }

    /// <summary>Answers one case: returned with the value and exit state, unsupported for an unknown function, error for a bad case or an exception.</summary>
    private static JsonObject Answer(Dictionary<string, JsonObject> definitions, JsonObject input)
    {
        var key = input["function"]!.GetValue<string>();
        var output = new JsonObject { ["id"] = input["id"]!.DeepClone(), ["function"] = key };
        try
        {
            if (!definitions.TryGetValue(key, out var spec))
            {
                throw new NotSupportedException("Unknown function " + key);
            }
            var arguments = input["arguments"]!.AsObject();
            var state = (JsonObject)input["state"]!.DeepClone();
            Validate(spec, arguments, state);
            var value = Invoke(key, arguments, state);
            var type = spec["return_type"]!.GetValue<string>();
            output["status"] = "returned";
            output["returned"] = type == "void" ? null : JsonValue.Create(Narrow(value, type));
            output["state"] = state;
        }
        catch (NotSupportedException e)
        {
            output["status"] = "unsupported";
            output["reason"] = e.Message;
        }
        catch (Exception e)
        {
            output["status"] = "error";
            output["reason"] = (e.InnerException ?? e).Message;
        }
        return output;
    }

    /// <summary>The SHA256 of an assembly's file, binding the response to the product code that answered.</summary>
    private static string HashAssembly(Assembly assembly) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(assembly.Location)));

    /// <summary>A JSON number as a 64-bit integer.</summary>
    private static long Number(JsonNode? node) => node!.GetValue<long>();

    /// <summary>A named field as a 32-bit integer (throws when it does not fit).</summary>
    private static int Int(JsonObject obj, string name) => checked((int)Number(obj[name]));

    /// <summary>A named array field as signed 16-bit words.</summary>
    private static short[] Words(JsonObject obj, string name) => obj[name]!.AsArray().Select(x => checked((short)Number(x))).ToArray();

    /// <summary>A named array field as bytes.</summary>
    private static byte[] Bytes(JsonObject obj, string name) => obj[name]!.AsArray().Select(x => (byte)Number(x)).ToArray();

    /// <summary>A named four-word field as a rectangle (left, top, right, bottom).</summary>
    private static GuiRectangle Rect(JsonObject obj, string name)
    {
        var v = Words(obj, name);
        return new GuiRectangle(v[0], v[1], v[2], v[3]);
    }

    /// <summary>Stores a rectangle in a named four-word field.</summary>
    private static void Store(JsonObject obj, string name, GuiRectangle r) => obj[name] = JsonSerializer.SerializeToNode(new[] { r.Left, r.Top, r.Right, r.Bottom });

    /// <summary>Narrows a returned value to the declared return type, as the original's register would hold it.</summary>
    private static long Narrow(long value, string kind) => kind switch
    {
        "i16" => unchecked((short)value),
        "u16" => unchecked((ushort)value),
        "i8" => unchecked((sbyte)value),
        "u8" => unchecked((byte)value),
        "u32" => unchecked((uint)value),
        "i32" => unchecked((int)value),
        _ => throw new InvalidDataException("Return type"),
    };

    /// <summary>Checks the case's argument and state field sets, counts, minimum/maximum domains and choices against the function definition.</summary>
    private static void Validate(JsonObject spec, JsonObject arguments, JsonObject state)
    {
        foreach (var (section, values) in new[] { ("arguments", arguments), ("state", state) })
        {
            var fields = spec[section]!.AsArray();
            if (!fields.Select(f => f!["name"]!.GetValue<string>()).ToHashSet().SetEquals(values.Select(x => x.Key)))
            {
                throw new InvalidDataException("Field set");
            }
            foreach (var field in fields)
            {
                var f = field!;
                var value = values[f["name"]!.GetValue<string>()];
                var count = Int(f.AsObject(), "count");
                var cells = count == 1 ? new[] { value } : value!.AsArray().ToArray();
                if (cells.Length != count || cells.Any(c => Number(c) < Number(f["minimum"]) || Number(c) > Number(f["maximum"])))
                {
                    throw new InvalidDataException("Field domain");
                }
                if (f["choices"] is JsonArray choices && cells.Any(c => !choices.Any(v => Number(v) == Number(c))))
                {
                    throw new InvalidDataException("Field choices");
                }
            }
        }
    }

    // the adapters that answer a function key, in the order they are asked: the first that supports the key calls the product method
    private static readonly (Func<string, bool> Supports, Func<string, JsonObject, JsonObject, long> Invoke)[] Adapters =
    [
        (DifferentialContent.Supports, DifferentialContent.Invoke),
        (DifferentialScriptInput.Supports, DifferentialScriptInput.Invoke),
        (DifferentialWorldHooks.Supports, DifferentialWorldHooks.Invoke),
        (DifferentialAudio.Supports, DifferentialAudio.Invoke),
        (DifferentialGff.Supports, DifferentialGff.Invoke),
        (DifferentialSound.Supports, DifferentialSound.Invoke),
        (DifferentialObject.Supports, DifferentialObject.Invoke),
        (DifferentialReach.Supports, DifferentialReach.Invoke),
        (DifferentialNext.Supports, DifferentialNext.Invoke),
        (DifferentialParty.Supports, DifferentialParty.Invoke),
        (DifferentialInventory.Supports, DifferentialInventory.Invoke),
        (DifferentialCreation.Supports, DifferentialCreation.Invoke),
        (DifferentialGuiWave3.Supports, DifferentialGuiWave3.Invoke),
        (DifferentialGuiWave4.Supports, DifferentialGuiWave4.Invoke),
        (DifferentialGuiWave5.Supports, DifferentialGuiWave5.Invoke),
        (DifferentialVga1.Supports, DifferentialVga1.Invoke),
        (DifferentialCine.Supports, DifferentialCine.Invoke),
        (DifferentialCineEffects.Supports, DifferentialCineEffects.Invoke),
        (DifferentialCineScenes.Supports, DifferentialCineScenes.Invoke),
        (DifferentialGuiMenu.Supports, DifferentialGuiMenu.Invoke),
        (DifferentialPresent.Supports, DifferentialPresent.Invoke),
        (DifferentialGuiWave2.Supports, DifferentialGuiWave2.Invoke),
        (DifferentialCallbacks.Supports, DifferentialCallbacks.Invoke),
        (DifferentialPortrait.Supports, DifferentialPortrait.Invoke),
        (DifferentialGui.Supports, DifferentialGui.Invoke),
    ];

    /// <summary>Calls the product method for a function key, updating the state object to the exit state, and returns its value (0 for void).</summary>
    private static long Invoke(string key, JsonObject a, JsonObject s)
    {
        foreach (var (supports, invoke) in Adapters)
        {
            if (supports(key))
            {
                return invoke(key, a, s);
            }
        }
        var hasRandom = s.ContainsKey("random_state");
        var random = new BorlandRandom { State = hasRandom ? (uint)Number(s["random_state"]) : 1 };
        long result;
        switch (key)
        {
            case "rand_next":
                result = random.Next();
                break;
            case "rand_seed":
                random.Seed((ushort)Int(a, "seed"));
                result = 0;
                break;
            case "dice_bonus":
                result = Dice.Roll(random.Next, Int(a, "count"), Int(a, "sides"), Int(a, "bonus"));
                break;
            case "dice_plain":
                result = Dice.Roll(random.Next, Int(a, "count"), Int(a, "sides"));
                break;
            case "glyph_width":
            case "text_width":
            case "text_width_twin":
            case "font_maximum":
                result = InvokeFont(key, a, s);
                break;
            case "power_save":
            case "power_adjust_damage":
            case "power_roll":
            case "flags_bit2":
            case "flags_bit3":
            case "flags_mask26":
            case "flags_bit7":
            case "save_category_four":
                result = InvokePower(key, a, s, random);
                break;
            default:
                result = InvokeSimple(key, a, s);
                break;
        }
        if (hasRandom)
        {
            s["random_state"] = random.State;
        }
        return result;
    }

    /// <summary>Calls a stateless product method: rectangles, grid, lists, labels and the combat accessors.</summary>
    private static long InvokeSimple(string key, JsonObject a, JsonObject s)
    {
        switch (key)
        {
            case "rectangle_clear":
                GuiRectangles.Clear(out var empty);
                Store(s, "first", empty);
                return 0;
            case "rectangle_copy":
                GuiRectangles.Copy(Rect(s, "first"), out var copied);
                Store(s, "second", copied);
                return 0;
            case "rectangle_equal":
                return GuiRectangles.AreEqual(Rect(s, "first"), Rect(s, "second")) ? 1 : 0;
            case "rectangle_contains":
                return GuiRectangles.Contains(Rect(s, "first"), Int(a, "x"), Int(a, "y")) ? 1 : 0;
            case "rectangle_zero":
                return GuiRectangles.IsZero(Rect(s, "first")) ? 1 : 0;
            case "rectangle_overlaps":
                return GuiRectangles.Overlaps(Rect(s, "first"), Rect(s, "second")) ? 1 : 0;
            case "rectangle_set":
                Store(s, "output", GuiRectangles.Set(Int(a, "left"), Int(a, "top"), Int(a, "right"), Int(a, "bottom")));
                return 0;
            case "rectangle_offset":
                Store(s, "first", GuiRectangles.Offset(Rect(s, "first"), Int(a, "dx"), Int(a, "dy")));
                return 0;
            case "rectangle_overlap":
                return GuiRectangles.Overlap(Rect(s, "first"), Rect(s, "second")) ? 1 : 0;
            case "rectangle_intersect":
                var output = Rect(s, "output");
                var intersects = GuiRectangles.Intersect(Rect(s, "first"), Rect(s, "second"), ref output);
                Store(s, "output", output);
                return intersects ? 1 : 0;
            case "rectangle_point":
                return GuiGeometry.InRectangle(Int(a, "left"), Int(a, "top"), Int(a, "right"), Int(a, "bottom"), Int(a, "x"), Int(a, "y")) ? 1 : 0;
            case "snap_to_grid":
                var snapped = GuiCoordinates.SnapToGrid(Int(a, "x"), Int(a, "y"), out var x, out var y);
                s["output_x"] = x;
                s["output_y"] = y;
                return snapped;
            case "word_list_set":
                return InvokeWordList(a, s);
            case "pair_list_set":
                return InvokePairList(a, s);
            case "condition_rank":
                return ConditionRank.Of(Int(a, "condition_id"));
            case "class_colour":
                return ClassColours.Of(Int(a, "class_id"), Int(s, "text_color"));
            case "strength_damage":
            case "strength_hit":
            case "dexterity_reaction":
            case "dexterity_defence":
            case "constitution":
            case "wisdom":
                return InvokeAbility(key, a, s);
            case "hit_size_modifier":
            case "damage_size_modifier":
                return InvokeSizeModifier(key, a, s);
            default:
                throw new NotSupportedException(key);
        }
    }

    /// <summary>Sets one word of a restored 64-word list and reports the list's exit state.</summary>
    private static long InvokeWordList(JsonObject a, JsonObject s)
    {
        WordList.Create(out var created, 64);
        var list = created!;
        list.RestoreCells(Words(s, "values"));
        list.RestoreCount(Int(s, "count"));
        var result = list.Set((ushort)Int(a, "index"), (short)Int(a, "value"));
        s["capacity"] = list.Capacity;
        s["count"] = list.Count;
        s["values"] = JsonSerializer.SerializeToNode(Enumerable.Range(0, WordList.FixedCapacity).Select(i => (int)list[i]).ToArray());
        return result;
    }

    /// <summary>Sets one pair of a restored 64-pair list and reports the list's exit state.</summary>
    private static long InvokePairList(JsonObject a, JsonObject s)
    {
        GuiLists.CreatePairList(out var created, 64);
        var list = created!;
        list.RestoreCells(Words(s, "values"));
        list.RestoreCount(Int(s, "count"));
        var result = list.Set((ushort)Int(a, "index"), (short)Int(a, "value"));
        s["capacity"] = list.Capacity;
        s["count"] = list.Count;
        s["values"] = JsonSerializer.SerializeToNode(Enumerable.Range(0, PairList.FixedCapacity).SelectMany(i => new[] { (int)list[i].X, (int)list[i].Y }).ToArray());
        return result;
    }

    /// <summary>An object store with one combat record, one item record and one template record, for the combat accessors.</summary>
    private static ObjectStore StoreFor(byte[] combat, byte[] item, byte[] template)
    {
        var layout = new ObjectLayout(new short[ObjectLayout.Kinds * ObjectLayout.FieldCount], new byte[ObjectLayout.FieldCount], [21, 58, 25, 71, 20]);
        return new ObjectStore(layout, [2, 0, 0], new byte[]?[] { item, combat, new byte[25], new byte[71], template });
    }

    /// <summary>Calls one of the six ability-table accessors over a combat record holding the six scores.</summary>
    private static long InvokeAbility(string key, JsonObject a, JsonObject s)
    {
        var data = new byte[58];
        Bytes(s, "ability_scores").CopyTo(data, 34);
        var store = StoreFor(data, new byte[21], new byte[20]);
        var actor = Int(a, "actor");
        // Absent sentinel handles are rejected by the product accessor before the catalogue lookup.
        var result = key switch
        {
            "strength_damage" => CombatStats.StrengthDamage(store, actor),
            "strength_hit" => CombatStats.StrengthHit(store, actor),
            "dexterity_reaction" => CombatStats.DexterityReaction(store, actor),
            "dexterity_defence" => CombatStats.DexterityDefence(store, actor),
            "constitution" => CombatStats.Constitution(store, actor),
            _ => CombatStats.Wisdom(store, actor),
        };
        s["ability_scores"] = JsonSerializer.SerializeToNode(data.AsSpan(34, 6).ToArray().Select(b => (int)b).ToArray());
        return result;
    }

    /// <summary>Calls a size-modifier function over an item record (enchantment byte) and a template record (class byte).</summary>
    private static long InvokeSizeModifier(string key, JsonObject a, JsonObject s)
    {
        var item = new byte[21];
        item[20] = unchecked((byte)Int(s, "item_enchantment"));
        var template = new byte[20];
        template[8] = unchecked((byte)Int(s, "template_class"));
        var store = StoreFor(new byte[58], item, template);
        var result = key == "hit_size_modifier"
            ? CombatStats.HitSizeModifier(store, Int(a, "item"), Int(a, "template"))
            : CombatStats.DamageSizeModifier(store, Int(a, "item"), Int(a, "template"));
        s["item_enchantment"] = (int)(sbyte)item[20];
        s["template_class"] = (int)(sbyte)template[8];
        return result;
    }

    /// <summary>
    /// Calls a font function over a font built from the case's glyph widths and count (zero height). The colour map is zero except the font-tail profile's
    /// <c>font_tail_offset</c> (the word at font+8) and <c>font_tail_words</c> (sixteen words from font+0x308, the first bytes past the record) which seed the
    /// font's explicit neighbourhood, so the unchecked glyph lookup reads past the record as the original does.
    /// </summary>
    private static long InvokeFont(string key, JsonObject a, JsonObject s)
    {
        var glyphs = s["glyph_widths"]!.AsArray().Select(n => new Glyph((int)Number(n), [])).Take(Int(s, "glyph_count")).ToArray();
        var colorMap = new byte[Font.ColorMapSize];
        if (s["font_tail_offset"] is { } tailOffset)
        {
            colorMap[0] = (byte)Number(tailOffset);
            colorMap[1] = (byte)(Number(tailOffset) >> 8);
        }
        var font = new Font(0, 0, 0, colorMap, glyphs);
        if (s["font_tail_words"] is { } tail)
        {
            font = font with { Neighbourhood = font.Neighbourhood.WithWords(font.Resource().Length, tail.AsArray().Select(n => (ushort)Number(n))) };
        }
        if (key == "glyph_width")
        {
            return font.Width((byte)Int(a, "character"));
        }
        if (key == "font_maximum")
        {
            var error = 0;
            var widest = font.MaxGlyphWidth((short)glyphs.Length, ref error);
            if (error != 0)
            {
                s["error_code"] = error;
            }
            return widest;
        }
        return font.TextWidth(Bytes(s, "text"));
    }

    /// <summary>Calls a power function: the descriptor predicates, the damage roll, and the save and damage adjustment over two owned combatants.</summary>
    private static long InvokePower(string key, JsonObject a, JsonObject s, BorlandRandom random)
    {
        var layout = new ObjectLayout(new short[ObjectLayout.Kinds * ObjectLayout.FieldCount], new byte[ObjectLayout.FieldCount], [21, 58, 25, 71, 20]);
        var records = key is "power_save" or "power_adjust_damage";
        var combat = new byte[116];
        var characters = new byte[142];
        if (records)
        {
            Bytes(s, "ability_scores").CopyTo(combat, 34);
            combat[28] = (byte)Int(s, "target_status");
            BinaryPrimitives.WriteInt16LittleEndian(combat, (short)Int(s, "target_hit_points"));
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(62), 1);
            characters[24] = (byte)Int(s, "target_race");
            characters[33] = 9;
            characters[36] = (byte)Int(s, "target_level");
            characters[71 + 24] = 1;
            characters[71 + 33] = 9;
            characters[71 + 26] = (byte)Int(s, "source_alignment");
            if (key == "power_save")
            {
                Bytes(s, "save_thresholds").CopyTo(characters, 55);
            }
        }
        var objects = new ObjectStore(layout, records ? new byte[] { 2, 0, 0, 2, 1, 0 } : new byte[3], new byte[]?[] { new byte[21], combat, new byte[25], characters, new byte[20] });
        var world = new GameWorld(objects, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { }));
        var data = new byte[196 * 32];
        var descriptor = s.ContainsKey("descriptor_bytes") ? Bytes(s, "descriptor_bytes") : new byte[32];
        descriptor.CopyTo(data, 0);
        var table = ExecutablePowerTable.FromRecords(data);
        world.PowerTable = table;
        world.Random.State = random.State;
        var engine = new PowerEngine(world);
        if (records)
        {
            var combatBefore = (byte[])combat.Clone();
            var charactersBefore = (byte[])characters.Clone();
            long result;
            if (key == "power_save")
            {
                result = engine.Save(0, 1, 0, (byte)Int(a, "level")) ? 1 : 0;
            }
            else
            {
                result = engine.AdjustDamage((ushort)Int(a, "damage"), (ushort)Int(a, "auxiliary"), 0, 1, ActorConditions.FromBytes(Bytes(s, "target_conditions")),
                    (ushort)Int(a, "mask"), (short)Int(a, "descriptor"), (short)Int(a, "saved"));
            }
            if (!combat.SequenceEqual(combatBefore) || !characters.SequenceEqual(charactersBefore))
            {
                throw new InvalidDataException("Unexpected C# record write in no-effects power profile");
            }
            random.State = world.Random.State;
            return result;
        }
        var id = (short)Int(a, "descriptor");
        switch (key)
        {
            case "flags_bit2":
                return engine.FlagsBit2(id) ? 1 : 0;
            case "flags_bit3":
                return engine.FlagsBit3(id) ? 1 : 0;
            case "flags_mask26":
                return engine.FlagsMask26(id) ? 1 : 0;
            case "flags_bit7":
                return engine.FlagsBit7(id) ? 1 : 0;
            case "save_category_four":
                return engine.SaveCategoryFour(id) ? 1 : 0;
        }
        var auxiliary = (ushort)Int(s, "auxiliary");
        var rolled = engine.RollDamageKeeping(id, (byte)Int(a, "level"), ref auxiliary);
        s["auxiliary"] = auxiliary;
        s["descriptor_bytes"] = JsonSerializer.SerializeToNode(table.Record(0).ToArray().Select(b => (int)b).ToArray());
        random.State = world.Random.State;
        return rolled;
    }
}
