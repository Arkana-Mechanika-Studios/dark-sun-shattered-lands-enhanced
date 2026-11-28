using System.Buffers.Binary;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Core.Frontend;
using DarkSun.Core.Text;
using DarkSun.Presentation;

namespace DarkSun.Host.Headless;

/// <summary>
/// The product-method adapter for the first GUI differential batch (the maintainers' notes (not published), contracts/differential/gui-v1-20): region algebra, clip
/// save and restore, popup placement, control toggle, caption copy, text-box copy-out, the input queue and pointer selection. Each case rebuilds the owned
/// record the original function reads from the case's typed state, calls the product method, checks that nothing outside the mapped cells changed, and writes
/// the exit state back; no rule is implemented here and no expected value is read.
/// </summary>
// orig: the generated-input differential oracle, gui-v1-20 entries (the region algebra sub_3DADB, sub_3E69A, sub_3E766 and sub_3E7D7; the clip routines sub_36F72,
// sub_36F9E, sub_382CD and sub_382EE; the popup placements sub_6C296 and sub_6C2B7; sub_3A851; sub_3C7A4; the queue sub_3FCAD, sub_29325, sub_3FE5A, sub_3FF0E and
// sub_3FFAC; the captions sub_389AE and sub_38B11; sub_39340); tests: DifferentialGuiTests
internal static class DifferentialGui
{
    private static readonly HashSet<string> Keys =
    [
        "gui_region_subtract_rectangle", "gui_region_subtract_region", "gui_region_translate", "gui_region_union_rectangle", "gui_clip_save", "gui_clip_restore",
        "gui_clip_suspend", "gui_clip_resume", "gui_popup_horizontal", "gui_popup_vertical", "gui_control_toggle_without_redraw", "gui_ebox_get_text",
        "gui_queue_flush", "gui_queue_flush_input", "gui_queue_append", "gui_queue_append_staged", "gui_queue_dequeue", "gui_caption_set_full",
        "gui_caption_get_terminated", "gui_pointer_select",
    ];

    /// <summary>Whether this batch handles a function key.</summary>
    public static bool Supports(string key) => Keys.Contains(key);

    private static int N(JsonObject o, string k) => DifferentialNext.N(o, k);

    private static long L(JsonObject o, string k) => o[k]!.GetValue<long>();

    private static byte[] B(JsonObject o, string k) => DifferentialNext.B(o, k);

    private static void StoreBytes(JsonObject o, string k, ReadOnlySpan<byte> v) => o[k] = JsonSerializer.SerializeToNode(v.ToArray().Select(x => (int)x).ToArray());

    /// <summary>Calls the product method for a key over the case's typed state, updating the state to the exit state, and returns the value (0 for void).</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        if (key.StartsWith("gui_region_", StringComparison.Ordinal))
        {
            return InvokeRegion(key, a, s);
        }
        if (key.StartsWith("gui_clip_", StringComparison.Ordinal))
        {
            return InvokeClip(key, s);
        }
        if (key.StartsWith("gui_queue_", StringComparison.Ordinal))
        {
            return InvokeQueue(key, s);
        }
        if (key.StartsWith("gui_caption_", StringComparison.Ordinal))
        {
            return InvokeCaption(key, s);
        }
        return key switch
        {
            "gui_popup_horizontal" => PopupPlacement.Horizontal(N(a, "x"), N(a, "offset"), N(a, "width")),
            "gui_popup_vertical" => PopupPlacement.Vertical(N(a, "anchor"), N(a, "span"), N(a, "popup")),
            "gui_control_toggle_without_redraw" => InvokeToggle(a, s),
            "gui_ebox_get_text" => InvokeEboxText(a, s),
            "gui_pointer_select" => InvokePointer(s),
            _ => throw new NotSupportedException(key),
        };
    }

    /// <summary>The region operations over the case's region, output, optional other region and optional rectangle; the output is a distinct record or an alias of an input.</summary>
    private static long InvokeRegion(string key, JsonObject a, JsonObject s)
    {
        var input = DifferentialNext.Region(s, "region");
        var output = DifferentialNext.Region(s, "output");
        var other = s.ContainsKey("other_count") ? DifferentialNext.Region(s, "other") : null;
        var destination = N(a, "output_alias") switch
        {
            0 => output,
            1 => input,
            2 when other is not null => other,
            _ => throw new InvalidDataException("Output alias"),
        };
        var rectangle = s.ContainsKey("rectangle") ? DifferentialNext.R(DifferentialNext.V(s, "rectangle")) : default;
        var result = key switch
        {
            "gui_region_subtract_rectangle" => GuiRegion.SubtractRectangle(input, rectangle, destination),
            "gui_region_subtract_region" => GuiRegion.SubtractRegion(input, other!, destination),
            "gui_region_translate" => GuiRegion.Translate(input, N(a, "dx"), N(a, "dy"), destination),
            "gui_region_union_rectangle" => GuiRegion.UnionRectangle(input, rectangle, destination),
            _ => throw new NotSupportedException(key),
        };
        DifferentialNext.ReadRegion(s, "region", input);
        DifferentialNext.ReadRegion(s, "output", output);
        if (other is not null)
        {
            DifferentialNext.ReadRegion(s, "other", other);
        }
        return result;
    }

    /// <summary>The four clip operations over a drawing context's clip region, its origin and the clip state's saved and menu regions and saved origin.</summary>
    private static long InvokeClip(string key, JsonObject s)
    {
        var context = new DrawContext(new GraphicsSurfaces(0, 0));
        Load(s, "context", context.ClipRegion);
        context.SetOrigin(N(s, "origin_x"), N(s, "origin_y"));
        var clips = new GuiClipState(context) { SavedOriginX = (short)N(s, "saved_x"), SavedOriginY = (short)N(s, "saved_y") };
        Load(s, "saved", clips.SavedClip);
        Load(s, "menu", clips.MenuClip);
        switch (key)
        {
            case "gui_clip_save":
                clips.Save();
                break;
            case "gui_clip_restore":
                clips.Restore();
                break;
            case "gui_clip_suspend":
                clips.Suspend();
                break;
            case "gui_clip_resume":
                clips.Resume();
                break;
            default:
                throw new NotSupportedException(key);
        }
        DifferentialNext.ReadRegion(s, "context", context.ClipRegion);
        DifferentialNext.ReadRegion(s, "saved", clips.SavedClip);
        DifferentialNext.ReadRegion(s, "menu", clips.MenuClip);
        (var x, var y) = context.GetOrigin();
        s["origin_x"] = x;
        s["origin_y"] = y;
        s["saved_x"] = clips.SavedOriginX;
        s["saved_y"] = clips.SavedOriginY;
        return 0;
    }

    /// <summary>Restores a region's count, bounds and all sixteen slots in place (the context's clip region is owned by the context, so it is not replaced).</summary>
    private static void Load(JsonObject s, string prefix, GuiRegion region)
    {
        var values = DifferentialNext.V(s, prefix + "_rectangles");
        region.Restore((ushort)N(s, prefix + "_count"), Enumerable.Range(0, GuiRegion.Capacity).Select(i => DifferentialNext.R(values, i * 4)).ToArray());
        region.Bounds = DifferentialNext.R(DifferentialNext.V(s, prefix + "_bounds"));
    }

    /// <summary>The release toggle over a control with the case's flag, status and draw words; any request to draw rejects the case.</summary>
    private static long InvokeToggle(JsonObject a, JsonObject s)
    {
        var control = new GuiControlRecord(GuiControlTag.Apfm, 0, 0, 0, 0, 0, Flags: (ushort)N(s, "flags"), Status: (ushort)N(s, "status"), DrawFlags: (ushort)N(s, "draw_flags"));
        var controls = new GuiControls([control]);
        var services = new NoDrawing();
        var result = controls.ToggleOnRelease(control, N(a, "argument"), services, services);
        if (controls.All.Count != 1 || controls.StateChanged is not null
            || controls.All[0] with { Flags = control.Flags, Status = control.Status, DrawFlags = control.DrawFlags } != control)
        {
            throw new InvalidDataException("Unmapped toggle control change");
        }
        s["flags"] = controls.All[0].Flags;
        s["status"] = controls.All[0].Status;
        s["draw_flags"] = controls.All[0].DrawFlags;
        return result;
    }

    /// <summary>Text-box copy-out over an owned gap buffer and a distinct or aliased destination; the text box's other fields and the buffer's identity must not change.</summary>
    private static long InvokeEboxText(JsonObject a, JsonObject s)
    {
        var text = B(s, "text_bytes");
        var output = B(s, "output_bytes");
        var editor = new GapBuffer(text)
        {
            Capacity = (ushort)N(s, "capacity"),
            First = (short)N(s, "gap_first"),
            Last = (short)N(s, "gap_last"),
            Word10 = (short)N(s, "word10"),
            Word12 = (short)N(s, "word12"),
            Flags = (ushort)N(s, "editor_flags"),
        };
        var destination = N(a, "output_alias") switch { 0 => output, 1 => text, _ => throw new InvalidDataException("Output alias") };
        var box = new GuiEbox { Text = editor };
        var untouched = OwnedSnapshot(box, "<Text>k__BackingField");
        var result = box.GetText(destination, N(a, "length"));
        if (untouched != OwnedSnapshot(box, "<Text>k__BackingField") || !ReferenceEquals(box.Text, editor) || !ReferenceEquals(editor.Data, text))
        {
            throw new InvalidDataException("Unmapped text-box change or data identity change");
        }
        s["capacity"] = box.Text.Capacity;
        s["gap_first"] = box.Text.First;
        s["gap_last"] = box.Text.Last;
        s["word10"] = box.Text.Word10;
        s["word12"] = box.Text.Word12;
        s["editor_flags"] = box.Text.Flags;
        StoreBytes(s, "text_bytes", box.Text.Data);
        StoreBytes(s, "output_bytes", output);
        return result;
    }

    /// <summary>Caption copy-in (full source) and copy-out (terminated) over one control; the control's other fields must not change.</summary>
    private static long InvokeCaption(string key, JsonObject s)
    {
        var caption = B(s, "caption");
        var control = new GuiControlRecord(GuiControlTag.Apfm, 0, 0, 0, 0, 0, Caption: Encoding.Latin1.GetString(caption));
        var controls = new GuiControls([control]);
        if (key == "gui_caption_set_full")
        {
            var result = controls.SetCaption(control, Encoding.Latin1.GetString(B(s, "source_text")));
            if (controls.All.Count != 1 || controls.StateChanged is not null || controls.All[0] with { Caption = control.Caption } != control)
            {
                throw new InvalidDataException("Unmapped caption control change");
            }
            s["caption"] = JsonSerializer.SerializeToNode(Encoding.Latin1.GetBytes(controls.All[0].Caption).Select(x => (int)x).ToArray());
            return result;
        }
        var answer = controls.GetCaption(control, out var text);
        if (controls.All.Count != 1 || controls.StateChanged is not null || !ReferenceEquals(controls.All[0], control))
        {
            throw new InvalidDataException("Caption read changed its control");
        }
        var output = B(s, "output");
        var encoded = Encoding.Latin1.GetBytes(text);
        encoded.CopyTo(output, 0);
        output[encoded.Length] = 0;
        StoreBytes(s, "output", output);
        return answer;
    }

    private static void WritePacket(JsonObject s, string prefix, Span<byte> data)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(data, (ushort)N(s, prefix + "_kind"));
        BinaryPrimitives.WriteInt16LittleEndian(data[2..], (short)N(s, prefix + "_length"));
        B(s, prefix + "_payload").CopyTo(data[4..]);
    }

    private static void ReadPacket(JsonObject s, string prefix, ReadOnlySpan<byte> data)
    {
        s[prefix + "_kind"] = BinaryPrimitives.ReadUInt16LittleEndian(data);
        s[prefix + "_length"] = BinaryPrimitives.ReadInt16LittleEndian(data[2..]);
        StoreBytes(s, prefix + "_payload", data[4..]);
    }

    /// <summary>The queue operations over a ring, its cells and the staged packet; dequeue maps the wrapped header and payload at the ring's end (head 62).</summary>
    internal static long InvokeQueue(string key, JsonObject s)
    {
        var queue = new InputQueue((short)N(s, "capacity")) { Installed = N(s, "installed") == 1 };
        queue.Restore((short)N(s, "free"), (short)N(s, "head"), (short)N(s, "tail"), (ushort)N(s, "error"));
        var ring = queue.Ring;
        if (key == "gui_queue_dequeue")
        {
            BinaryPrimitives.WriteInt16LittleEndian(ring, (short)N(s, "ring_length"));
            B(s, "ring_payload").CopyTo(ring, 2);
            BinaryPrimitives.WriteUInt16LittleEndian(ring.AsSpan(62), (ushort)N(s, "ring_kind"));
        }
        else
        {
            B(s, "ring").CopyTo(ring, 0);
        }
        WritePacket(s, "staged", queue.Staged);
        byte[]? record = null;
        byte[]? destination = null;
        long result;
        switch (key)
        {
            case "gui_queue_flush":
                queue.Flush();
                result = 0;
                break;
            case "gui_queue_flush_input":
                queue.FlushInput();
                result = 0;
                break;
            case "gui_queue_append":
                record = new byte[64];
                WritePacket(s, "record", record);
                result = queue.Append(record);
                break;
            case "gui_queue_append_staged":
                result = queue.AppendStaged();
                break;
            case "gui_queue_dequeue":
                destination = B(s, "destination");
                result = queue.Dequeue(destination);
                break;
            default:
                throw new NotSupportedException(key);
        }
        s["capacity"] = queue.Capacity;
        s["free"] = queue.Free;
        s["head"] = queue.Head;
        s["tail"] = queue.Tail;
        s["installed"] = queue.Installed ? 1 : 0;
        s["error"] = queue.Error;
        if (key == "gui_queue_dequeue")
        {
            s["ring_length"] = BinaryPrimitives.ReadInt16LittleEndian(queue.Ring);
            StoreBytes(s, "ring_payload", queue.Ring.AsSpan(2, 60));
            s["ring_kind"] = BinaryPrimitives.ReadUInt16LittleEndian(queue.Ring.AsSpan(62));
        }
        else
        {
            StoreBytes(s, "ring", queue.Ring);
        }
        ReadPacket(s, "staged", queue.Staged);
        if (record is not null)
        {
            ReadPacket(s, "record", record);
        }
        if (destination is not null)
        {
            StoreBytes(s, "destination", destination);
        }
        return result;
    }

    /// <summary>
    /// Pointer selection over a focus control and the pointer state. The original's cached tag and remembered far pointers map to the control's kind and to
    /// object identities (0x80000000 the focus control, 0x80000100 another); handlers are opaque and never invoked.
    /// </summary>
    private static long InvokePointer(JsonObject s)
    {
        var r = s["inner"]!.AsArray().Select(x => checked((short)x!.GetValue<long>())).ToArray();
        var control = new GuiControlRecord(L(s, "focus_tag") == 0x4d465041 ? GuiControlTag.Apfm : GuiControlTag.Button, 0, 0, 0, 0, 0,
            Inner: new GuiRectangle(r[0], r[1], r[2], r[3]), HoverId: (ushort)N(s, "control_hover"),
            HasHandlerPair: L(s, "handler_first") != 0 && L(s, "handler_second") != 0);
        var other = new GuiControlRecord(GuiControlTag.Apfm, 0, 0, 0, 0, 0);
        var pointer = new GuiPointerState
        {
            HoverId = N(s, "hover_id"),
            PressState = N(s, "press_state"),
            RepeatWord = N(s, "repeat_word"),
            Remembered = L(s, "remembered") switch { 0 => null, 0x80000000 => control, 0x80000100 => other, _ => throw new InvalidDataException("Pointer identity") },
        };
        pointer.SelectFocus(control, N(s, "mouse_x"), N(s, "mouse_y"));
        s["hover_id"] = pointer.HoverId;
        s["press_state"] = pointer.PressState;
        s["repeat_word"] = pointer.RepeatWord;
        s["remembered"] = pointer.Remembered is null ? 0L : ReferenceEquals(pointer.Remembered, control) ? 0x80000000L : 0x80000100L;
        return 0;
    }

    /// <summary>Any request to draw or erase a cursor or a control fails the case: these profiles run without redraw.</summary>
    private sealed class NoDrawing : IGuiCursor, IGuiControlPainter
    {
        private static InvalidDataException Unexpected() => new("Drawing requested by a GUI profile without redraw");

        public void Draw() => throw Unexpected();

        public void Erase() => throw Unexpected();

        public void DrawIfPagesAgree() => throw Unexpected();

        public void EraseIfPagesAgree() => throw Unexpected();

        public bool Initialize(GuiControlRecord control) => throw Unexpected();

        public bool Draw(GuiControlRecord control, int mode) => throw Unexpected();
    }

    /// <summary>
    /// A text form of an owned object graph (every field of every object, arrays included, to depth 32) except the named root fields, so a change outside the mapped
    /// cells fails the case; private storage is included.
    /// </summary>
    internal static string OwnedSnapshot(object root, params string[] omittedRootFields)
    {
        var result = new StringBuilder();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        void Visit(object? value, int depth)
        {
            if (depth > 32)
            {
                throw new InvalidDataException("Owned-state graph exceeds bound");
            }
            if (value is null)
            {
                result.Append("null;");
                return;
            }
            var type = value.GetType();
            result.Append(type.FullName).Append(':');
            if (type.IsPrimitive || type.IsEnum || value is string || value is decimal)
            {
                result.Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append(';');
                return;
            }
            if (!type.IsValueType)
            {
                result.Append(RuntimeHelpers.GetHashCode(value)).Append(':');
                if (!seen.Add(value))
                {
                    result.Append("seen;");
                    return;
                }
            }
            if (value is Array array)
            {
                result.Append(array.Length).Append('[');
                foreach (var item in array)
                {
                    Visit(item, depth + 1);
                }
                result.Append(']');
                return;
            }
            var fields = new List<FieldInfo>();
            for (var owner = type; owner is not null; owner = owner.BaseType)
            {
                fields.AddRange(owner.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly));
            }
            foreach (var field in fields.OrderBy(f => f.DeclaringType!.FullName + "." + f.Name, StringComparer.Ordinal))
            {
                if (depth == 0 && omittedRootFields.Contains(field.Name, StringComparer.Ordinal))
                {
                    continue;
                }
                result.Append(field.Name).Append('=');
                Visit(field.GetValue(value), depth + 1);
            }
        }

        Visit(root, 0);
        return result.ToString();
    }
}
