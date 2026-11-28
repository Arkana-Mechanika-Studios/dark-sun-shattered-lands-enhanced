using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Presentation;

namespace DarkSun.Host.Headless;

/// <summary>
/// The product-method adapter for the second GUI differential batch (the maintainers' notes (not published), contracts/differential/gui-v1-wave2-20): the
/// drawing-context copies and origin, the stored-rectangle query, three menu queries, the two shortcut lookups, the active-font functions and the palette-cycle
/// table. Each case rebuilds the owned records the original function reads from the case's typed state, calls the product method, checks that nothing outside the
/// mapped cells changed, and writes the exit state back; no rule is implemented here and no expected value is read.
/// </summary>
// orig: the generated-input differential oracle, gui-v1-wave2-20 entries (the drawing context sub_3E8C5, sub_3E8E7, sub_3E94B, sub_3E983, sub_3E909 and sub_3E927; the
// stored-rectangle query sub_39E62; the menu queries sub_37B4F, sub_37ACB and the menu hit test; the shortcut lookups sub_3ADC8 and sub_3BC4E; the font functions
// sub_3C1CA, sub_3F0A4 and the text width; the palette-cycle routines at 0x2875E, 0x28782, 0x28707, 0x2873F and the stop-all); tests: DifferentialGuiTests
internal static class DifferentialGuiWave2
{
    private static readonly HashSet<string> Keys =
    [
        "gui_context_load_clip", "gui_context_store_clip", "gui_context_save", "gui_context_restore", "gui_context_set_origin", "gui_context_get_origin",
        "gui_lookup_control_rectangle", "gui_menu_find_command", "gui_menu_find_id", "gui_menu_hit_test", "gui_shortcut_button", "gui_shortcut_accelerator",
        "gui_palette_start", "gui_palette_stop", "gui_palette_enable", "gui_palette_disable", "gui_palette_stop_all",
        "gui_draw_font_height", "gui_draw_font_color", "gui_draw_text_width",
    ];

    private const long EboxTag = 0x584f4245;
    private const long ApfmTag = 0x4d465041;
    private const long ButnTag = 0x4e545542;
    private const long AcclTag = 0x4c434341;

    /// <summary>Whether this batch handles a function key.</summary>
    public static bool Supports(string key) => Keys.Contains(key);

    private static int N(JsonObject o, string k) => DifferentialNext.N(o, k);

    private static long L(JsonObject o, string k) => o[k]!.GetValue<long>();

    private static byte[] B(JsonObject o, string k) => DifferentialNext.B(o, k);

    private static GuiRectangle R(JsonObject o, string k) => DifferentialNext.R(DifferentialNext.V(o, k));

    private static void Put(JsonObject o, string k, GuiRectangle r) => DifferentialNext.Put(o, k, DifferentialNext.W(r));

    private static void StoreBytes(JsonObject o, string k, IEnumerable<byte> v) => o[k] = JsonSerializer.SerializeToNode(v.Select(x => (int)x).ToArray());

    /// <summary>Calls the product method for a key over the case's typed state, updating the state to the exit state, and returns the value (0 for void).</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        if (key.StartsWith("gui_context_", StringComparison.Ordinal))
        {
            return InvokeContext(key, a, s);
        }
        if (key.StartsWith("gui_menu_", StringComparison.Ordinal))
        {
            return InvokeMenu(key, a, s);
        }
        if (key.StartsWith("gui_shortcut_", StringComparison.Ordinal))
        {
            return InvokeShortcut(key, s);
        }
        if (key.StartsWith("gui_palette_", StringComparison.Ordinal))
        {
            return InvokePalette(key, a, s);
        }
        if (key == "gui_lookup_control_rectangle")
        {
            return InvokeRectangle(a, s);
        }
        return InvokeFont(key, a, s);
    }

    /// <summary>The drawing context's clip copies, save and restore, and origin; the context's other fields must not change.</summary>
    private static long InvokeContext(string key, JsonObject a, JsonObject s)
    {
        var context = new DrawContext(new GraphicsSurfaces(0, 0));
        context.SetOrigin(N(s, "origin_x"), N(s, "origin_y"));
        var regionProfile = s.ContainsKey("context_count");
        if (regionProfile)
        {
            var values = DifferentialNext.V(s, "context_rectangles");
            context.ClipRegion.Restore((ushort)N(s, "context_count"), Enumerable.Range(0, GuiRegion.Capacity).Select(i => DifferentialNext.R(values, i * 4)).ToArray());
            context.ClipRegion.Bounds = R(s, "context_bounds");
        }
        string[] mapped = ["<ClipRegion>k__BackingField", "<OriginX>k__BackingField", "<OriginY>k__BackingField"];
        var untouched = DifferentialGui.OwnedSnapshot(context, mapped);
        long result = 0;
        switch (key)
        {
            case "gui_context_set_origin":
                context.SetOrigin(N(a, "x"), N(a, "y"));
                break;
            case "gui_context_get_origin":
                var (x, y) = context.GetOrigin();
                s["output_x"] = x;
                if (N(a, "output_alias") != 0)
                {
                    // both output pointers are the same cell; the second write (y) is the one that stays
                    s["output_x"] = y;
                }
                else
                {
                    s["output_y"] = y;
                }
                break;
            case "gui_context_load_clip":
            case "gui_context_store_clip":
                var region = DifferentialNext.Region(s, "record");
                result = key == "gui_context_load_clip" ? context.LoadClip(region) : context.StoreClip(region);
                DifferentialNext.ReadRegion(s, "record", region);
                break;
            case "gui_context_save":
            case "gui_context_restore":
                var saved = new SavedDrawContext { OriginX = (short)N(s, "record_x"), OriginY = (short)N(s, "record_y") };
                var savedValues = DifferentialNext.V(s, "record_rectangles");
                saved.Clip.Restore((ushort)N(s, "record_count"), Enumerable.Range(0, GuiRegion.Capacity).Select(i => DifferentialNext.R(savedValues, i * 4)).ToArray());
                saved.Clip.Bounds = R(s, "record_bounds");
                result = key == "gui_context_save" ? context.Save(saved) : context.Restore(saved);
                DifferentialNext.ReadRegion(s, "record", saved.Clip);
                s["record_x"] = saved.OriginX;
                s["record_y"] = saved.OriginY;
                break;
            default:
                throw new NotSupportedException(key);
        }
        if (untouched != DifferentialGui.OwnedSnapshot(context, mapped))
        {
            throw new InvalidDataException("Unmapped drawing-context change");
        }
        if (regionProfile)
        {
            DifferentialNext.ReadRegion(s, "context", context.ClipRegion);
        }
        else if (context.ClipRegion.Count != 0 || context.ClipRegion.Bounds != default || Enumerable.Range(0, GuiRegion.Capacity).Any(i => context.ClipRegion[i] != default))
        {
            throw new InvalidDataException("Origin operation changed the clip region");
        }
        (var originX, var originY) = context.GetOrigin();
        s["origin_x"] = originX;
        s["origin_y"] = originY;
        return result;
    }

    /// <summary>The rectangle query over a text box (its text area) or a control record (its stored corners); the output is a distinct cell or an alias of an input.</summary>
    private static long InvokeRectangle(JsonObject a, JsonObject s)
    {
        var corners = R(s, "control_rectangle");
        var text = R(s, "text_rectangle");
        var tag = L(s, "tag");
        object control = tag switch
        {
            EboxTag => new GuiEbox { TextArea = text },
            _ => new GuiControlRecord(tag switch { ApfmTag => GuiControlTag.Apfm, ButnTag => GuiControlTag.Button, _ => "OTHR" }, 0, corners.Left, corners.Top, N(s, "width"), N(s, "height"), StoredRectangle: corners),
        };
        var untouched = DifferentialGui.OwnedSnapshot(control);
        var result = GuiManager.ControlRectangle(control, out var rectangle);
        if (untouched != DifferentialGui.OwnedSnapshot(control))
        {
            throw new InvalidDataException("Rectangle query mutated its input");
        }
        var destination = N(a, "output_alias") switch { 0 => "output", 1 => "control_rectangle", 2 => "text_rectangle", _ => throw new InvalidDataException("Output alias") };
        Put(s, destination, rectangle);
        return result;
    }

    // the three menus' identities in the case: 0x80000000 + 0x400 * index, 0 none
    private static uint MenuPointer(GuiMenu? menu, GuiMenu[] menus)
    {
        if (menu is null)
        {
            return 0;
        }
        var i = Array.FindIndex(menus, m => ReferenceEquals(m, menu));
        return i < 0 ? throw new InvalidDataException("Unknown menu identity") : 0x80000000u + (uint)i * 0x400;
    }

    private static GuiMenu? MenuAt(long pointer, GuiMenu[] menus) => pointer switch
    {
        0 => null,
        0x80000000 => menus[0],
        0x80000400 => menus[1],
        0x80000800 => menus[2],
        _ => throw new InvalidDataException("Menu pointer"),
    };

    /// <summary>The menu queries over three menu records and their entries (36 bytes each); a query changes no menu.</summary>
    private static long InvokeMenu(string key, JsonObject a, JsonObject s)
    {
        var menus = Enumerable.Range(0, 3).Select(m => new GuiMenu { Id = checked((uint)L(s, $"m{m}_id")), Bounds = R(s, $"m{m}_bounds"), Selected = N(s, $"m{m}_selected") }).ToArray();
        for (var m = 0; m < 3; m++)
        {
            for (var i = 0; i < N(s, $"m{m}_count"); i++)
            {
                var p = $"m{m}_i{i}_";
                menus[m].Add(new GuiMenuItem("", R(s, p + "bounds"), checked((ushort)L(s, p + "flags")), checked((uint)L(s, p + "link")),
                    MenuAt(L(s, p + "submenu"), menus), checked((ushort)L(s, p + "command"))));
            }
        }
        var before = menus.Select(m => DifferentialGui.OwnedSnapshot(m)).ToArray();
        long result;
        switch (key)
        {
            case "gui_menu_find_command":
                var item = menus[0].FindItemByCommand(checked((ushort)N(a, "query")), out var foundIndex);
                s["output_index"] = foundIndex;
                // the original returns the far pointer to the entry: the first entry of the menu at 0x80000025, 0x24 bytes apart
                result = item is null ? 0 : 0x80000025L + foundIndex * 0x24;
                break;
            case "gui_menu_find_id":
                var found = MenuAt(L(s, "output_menu"), menus);
                result = menus[0].FindById(checked((ushort)N(a, "query")), ref found);
                s["output_menu"] = MenuPointer(found, menus);
                break;
            case "gui_menu_hit_test":
                var hit = MenuAt(L(s, "output_menu"), menus);
                result = menus[0].HitTest(N(s, "mouse_x"), N(s, "mouse_y"), N(s, "window_x"), N(s, "window_y"), ref hit, out var index);
                s["output_menu"] = MenuPointer(hit, menus);
                s["output_index"] = index;
                break;
            default:
                throw new NotSupportedException(key);
        }
        if (menus.Where((m, i) => before[i] != DifferentialGui.OwnedSnapshot(m)).Any())
        {
            throw new InvalidDataException("Lookup mutated a menu tree");
        }
        return result;
    }

    /// <summary>
    /// The two key lookups over a window's controls (the button profile) or accelerator tables, a message and the key-target cell. The button profile feeds the control
    /// record's own word at +0x5A as a separate cell from the entry's id (sub_3ADC8 reads +0x5A of the record).
    /// </summary>
    private static long InvokeShortcut(string key, JsonObject s)
    {
        var controls = new List<GuiControlRecord>();
        if (key == "gui_shortcut_button")
        {
            for (var i = 0; i < N(s, "window_count"); i++)
            {
                var p = $"e{i}_";
                controls.Add(new GuiControlRecord(L(s, p + "tag") == ButnTag ? GuiControlTag.Button : "OTHR", unchecked((int)(uint)L(s, p + "id")), 0, 0, 0, 0,
                    Hotkey: checked((byte)N(s, p + "hotkey")), RecordId: checked((ushort)N(s, p + "control_id"))));
            }
        }
        var window = new GuiOpenWindow(new GuiControls(controls)) { Flags = checked((ushort)N(s, "window_flags")) };
        if (key == "gui_shortcut_accelerator")
        {
            for (var i = 0; i < N(s, "window_count"); i++)
            {
                var p = $"e{i}_";
                if (L(s, p + "tag") != AcclTag)
                {
                    continue;
                }
                var entries = Enumerable.Range(0, N(s, p + "table_count"))
                    .Select(j => new GuiAccelerator(checked((ushort)N(s, p + $"a{j}_key")), checked((short)N(s, p + $"a{j}_command")))).ToArray();
                window.Accelerators.Add(new GuiAcceleratorTable(entries));
            }
        }
        var other = new GuiOpenWindow(new GuiControls([]));
        var target = new GuiKeyTarget
        {
            Window = L(s, "key_target") switch { 0 => null, 0x80000000 => window, 0x80004000 => other, _ => throw new InvalidDataException("Target identity") },
        };
        var message = new GuiMessage(s["message"]!.AsArray().Select(x => checked((ushort)x!.GetValue<long>())).ToArray());
        var before = DifferentialGui.OwnedSnapshot(window);
        var beforeOther = DifferentialGui.OwnedSnapshot(other);
        var beforeMessage = message.ToArray();
        var matched = key == "gui_shortcut_button"
            ? GuiShortcuts.FindButtonHotkey(window, message, target, out var answer)
            : GuiShortcuts.FindAccelerator(window, message, target, out answer);
        if (before != DifferentialGui.OwnedSnapshot(window) || beforeOther != DifferentialGui.OwnedSnapshot(other) || !beforeMessage.SequenceEqual(message.ToArray()))
        {
            throw new InvalidDataException("Shortcut mutated its input records");
        }
        s["message"] = JsonSerializer.SerializeToNode(answer.ToArray().Select(x => (int)x).ToArray());
        s["key_target"] = target.Window is null ? 0L : ReferenceEquals(target.Window, window) ? 0x80000000L : ReferenceEquals(target.Window, other) ? 0x80004000L : throw new InvalidDataException("Unexpected target");
        return matched ? 1 : 0;
    }

    /// <summary>The palette-cycle table: sixteen slots of four words (flags, counter, reload, first colour and the second range byte).</summary>
    private static long InvokePalette(string key, JsonObject a, JsonObject s)
    {
        var table = new PaletteCycles();
        var words = s["slots"]!.AsArray().Select(x => checked((ushort)x!.GetValue<long>())).ToArray();
        for (var i = 0; i < PaletteCycles.SlotCount; i++)
        {
            table[i] = new PaletteCycleSlot { Flags = words[4 * i], Counter = words[4 * i + 1], Reload = words[4 * i + 2], First = (byte)words[4 * i + 3], Count = (byte)(words[4 * i + 3] >> 8) };
        }
        var field = typeof(PaletteCycles).GetField("_slots", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var owned = field.GetValue(table);
        var before = DifferentialGui.OwnedSnapshot(table, "_slots");
        switch (key)
        {
            case "gui_palette_start":
                table.Start(N(a, "slot"), unchecked((byte)N(a, "first")), unchecked((byte)N(a, "last")), checked((ushort)N(a, "rate")));
                break;
            case "gui_palette_stop":
                table.Stop(N(a, "slot"));
                break;
            case "gui_palette_enable":
                table.Enable(N(a, "slot"));
                break;
            case "gui_palette_disable":
                table.Disable(N(a, "slot"));
                break;
            case "gui_palette_stop_all":
                table.StopAll();
                break;
            default:
                throw new NotSupportedException(key);
        }
        if (!ReferenceEquals(owned, field.GetValue(table)) || ((Array)owned!).Length != PaletteCycles.SlotCount || before != DifferentialGui.OwnedSnapshot(table, "_slots"))
        {
            throw new InvalidDataException("Unmapped palette-table change");
        }
        for (var i = 0; i < PaletteCycles.SlotCount; i++)
        {
            ref var slot = ref table[i];
            words[4 * i] = slot.Flags;
            words[4 * i + 1] = slot.Counter;
            words[4 * i + 2] = slot.Reload;
            words[4 * i + 3] = (ushort)(slot.First | (slot.Count << 8));
        }
        s["slots"] = JsonSerializer.SerializeToNode(words.Select(x => (int)x).ToArray());
        return 0;
    }

    /// <summary>The active-font functions over a font image: the height word, the colour-map write and the text width through the glyph table.</summary>
    private static long InvokeFont(string key, JsonObject a, JsonObject s)
    {
        byte[] image;
        if (key == "gui_draw_text_width")
        {
            // 128 glyph slots whose table words all point at one of two width cells (positive for the first 128 characters, negative for the rest)
            image = new byte[0x30a];
            BinaryPrimitives.WriteUInt16LittleEndian(image, 128);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(2), 9);
            for (var i = 0; i < 128; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(8 + 2 * i), 0x308);
                BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x108 + 2 * i), 0x300);
            }
            BinaryPrimitives.WriteInt16LittleEndian(image.AsSpan(0x300), checked((short)N(s, "positive_width")));
            BinaryPrimitives.WriteInt16LittleEndian(image.AsSpan(0x308), checked((short)N(s, "negative_width")));
        }
        else
        {
            image = new byte[264];
            B(s, "font_prefix").CopyTo(image, 0);
            BinaryPrimitives.WriteInt16LittleEndian(image.AsSpan(2), checked((short)N(s, "height")));
            B(s, "font_tail").CopyTo(image, 4);
        }
        var font = new UiFont(image);
        var context = new DrawContext(new GraphicsSurfaces(0, 0)) { ActiveFont = font };
        var untouched = DifferentialGui.OwnedSnapshot(context, "<ActiveFont>k__BackingField");
        var beforeFont = DifferentialGui.OwnedSnapshot(font, "_resource");
        var resourceField = typeof(UiFont).GetField("_resource", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var imageBefore = (byte[])image.Clone();
        long result;
        switch (key)
        {
            case "gui_draw_font_height":
                result = context.FontHeight;
                break;
            case "gui_draw_font_color":
                context.SetFontColor(N(a, "index"), unchecked((byte)N(a, "color")));
                result = 0;
                break;
            case "gui_draw_text_width":
                var text = B(s, "text");
                var beforeText = (byte[])text.Clone();
                result = context.TextWidth(text);
                if (!text.SequenceEqual(beforeText))
                {
                    throw new InvalidDataException("Text measure mutated its input");
                }
                break;
            default:
                throw new NotSupportedException(key);
        }
        if (!ReferenceEquals(context.ActiveFont, font) || !ReferenceEquals(resourceField.GetValue(font), image)
            || untouched != DifferentialGui.OwnedSnapshot(context, "<ActiveFont>k__BackingField") || beforeFont != DifferentialGui.OwnedSnapshot(font, "_resource"))
        {
            throw new InvalidDataException("Unmapped font or context change");
        }
        if (key == "gui_draw_text_width")
        {
            if (!image.SequenceEqual(imageBefore))
            {
                throw new InvalidDataException("Measurement mutated the font");
            }
        }
        else
        {
            StoreBytes(s, "font_prefix", image.Take(2));
            s["height"] = BinaryPrimitives.ReadInt16LittleEndian(image.AsSpan(2));
            StoreBytes(s, "font_tail", image.Skip(4));
        }
        return result;
    }
}
