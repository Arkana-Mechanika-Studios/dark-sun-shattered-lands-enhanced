using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.Text;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the fifth GUI differential batch (contracts/differential/gui-v1-wave5-6): the window hide and the repaint over hidden windows,
/// and the window-relative bitmap draw, and the text box's caret placement and click. Each case rebuilds the owned windows (their order is the chain from the head pointer), the clip regions and the
/// pointer cells from the typed state, calls the product method, rejects any change outside the mapped cells and writes the exit state back; the drawing
/// services reject every call, so a case that would draw fails.
/// </summary>
// orig: gui5_* entries (sub_367C6 exe 0x2BBC6, sub_36B46 exe 0x2BF46, sub_3B8BA exe 0x30CBA, sub_3D012 exe 0x32412, sub_3CFA9 exe 0x323A9); tests: DifferentialGuiWave5Tests
internal static class DifferentialGuiWave5
{
    private const int WindowCount = 4;
    private const uint FirstWindow = 0x80000000;
    private const uint Stride = 0x200;

    public static bool Supports(string key) => key.StartsWith("gui5_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        key = key[5..];
        return key switch
        {
            "repaint_hidden" or "hide_others_hidden" => InvokeWindows(key, a, s),
            "bitmap_null_window" or "bitmap_null_bitmap" => InvokeBitmap(key, a, s),
            "caret_place" or "click_highlighted_hidden" => InvokeBox(key, a, s),
            _ => throw new NotSupportedException(key),
        };
    }

    // the bitmap draw: the painter records its one call as the seven words the original pushes (surface, x, y, flags, bitmap dword, frame)
    private static long InvokeBitmap(string key, JsonObject a, JsonObject s)
    {
        var painter = new RecordingPainter();
        GuiOpenWindow? window = null;
        object? bitmap = null;
        if (key == "bitmap_null_bitmap")
        {
            window = new GuiOpenWindow(new GuiControls([])) { X = ReadShort(s, "origin_x"), Y = ReadShort(s, "origin_y") };
        }
        else
        {
            bitmap = Token(ReadUInt(a, "bitmap"));
        }
        var result = GuiWindowDrawing.DrawBitmap(window, ReadShort(s, "surface"), ReadShort(a, "x"), ReadShort(a, "y"), checked((ushort)ReadNumber(a, "flags")), bitmap,
            checked((ushort)ReadNumber(a, "frame")), painter);
        if (key == "bitmap_null_bitmap")
        {
            if (painter.Calls.Count != 1)
            {
                throw new InvalidDataException("The draw was not made once");
            }
            PutNumbers(s, "draw", painter.Calls[0]);
        }
        else if (painter.Calls.Count != 0)
        {
            throw new InvalidDataException("A null window drew");
        }
        return result;
    }

    private sealed class RecordingPainter : IGuiBitmapPainter<object?>
    {
        public List<int[]> Calls { get; } = [];

        public void DrawBitmap(int surface, int x, int y, int flags, object? bitmap, uint frame)
        {
            var pointer = Pointer(bitmap);
            Calls.Add([(ushort)surface, (ushort)x, (ushort)y, (ushort)flags, (ushort)pointer, (ushort)(pointer >> 16), (ushort)frame]);
        }
    }

    // the caret placement and the click over a whole text box: its gap buffer, its two line lists, the synthetic font (read through the product's UiFont), the
    // highlight cells and the box's window (its clip top and flags)
    private static long InvokeBox(string key, JsonObject a, JsonObject s)
    {
        var font = new byte[0x30a];
        BinaryPrimitives.WriteInt16LittleEndian(font.AsSpan(2), ReadShort(s, "font_height"));
        for (var i = 0; i < 128; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(8 + 2 * i), 0x308);
        }
        var slots = ReadWordsUnsigned(s, "font_slots");
        for (var i = 0; i < 128; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(font.AsSpan(0x108 + 2 * i), slots[i]);
        }
        var widths = ReadWords(s, "font_widths");
        for (var i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(font.AsSpan(0x300 + 2 * i), widths[i]);
        }
        BinaryPrimitives.WriteInt16LittleEndian(font.AsSpan(0x308), ReadShort(s, "font_negative_width"));
        var metrics = new UiFont(font);

        WordList.Create(out var starts, 0);
        starts!.RestoreCells(ReadWords(s, "starts"));
        starts.RestoreCount((int)ReadNumber(s, "starts_count"));
        GuiLists.CreatePairList(out var heights, 0);
        heights!.RestoreCells(ReadWords(s, "heights"));
        heights.RestoreCount((int)ReadNumber(s, "heights_count"));
        var window = new GuiOpenWindow(new GuiControls([])) { Flags = checked((ushort)ReadNumber(s, "window_flags")) };
        var clipBounds = window.Clip.Bounds;
        window.Clip.Bounds = clipBounds with { Top = ReadShort(s, "window_clip_top") };
        var text = s["text"]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();
        var bounds = ReadWords(s, "bounds");
        var area = ReadWords(s, "text_area");
        var box = new GuiEbox(starts, heights)
        {
            Window = window,
            Text = new GapBuffer(text)
            {
                Capacity = checked((ushort)ReadNumber(s, "capacity")),
                First = ReadShort(s, "gap_first"),
                Last = ReadShort(s, "gap_last"),
                Word10 = ReadShort(s, "word10"),
                Word12 = ReadShort(s, "word12"),
                Flags = checked((ushort)ReadNumber(s, "editor_flags")),
            },
            Bounds = new GuiRectangle(bounds[0], bounds[1], bounds[2], bounds[3]),
            TextArea = new GuiRectangle(area[0], area[1], area[2], area[3]),
            SelectedLine = ReadShort(s, "selected_line"),
            CaretLineStart = ReadShort(s, "caret_line_start"),
            CaretPosition = ReadShort(s, "caret_position"),
        };
        box.ScrollCache.FirstLine = ReadShort(s, "first_line");
        var highlight = new GuiEboxHighlight(Reject<IGuiSurfaceOps>(), Reject<IGuiCursor>())
        {
            Mode = ReadShort(s, "mode"),
            Box = ReadUInt(s, "highlight_box") == 0 ? null : box,
            Target = window,
            CaretHeight = ReadShort(s, "caret_height"),
            CaretX = ReadShort(s, "caret_x"),
            CaretY = ReadShort(s, "caret_y"),
        };
        var draw = new GuiDrawServices(Reject<IGuiDrawContext>(), Reject<IGuiCursor>(), new GuiColors(), Reject<IGuiWidgetPainter>(), Reject<IGuiTextPainter>());
        var errors = new GuiErrorState();
        string Untouched() => string.Join("|", Snapshot(highlight, "<CaretX>k__BackingField", "<CaretY>k__BackingField", "<Box>k__BackingField", "<Target>k__BackingField"),
            highlight.Box is null ? "none" : ReferenceEquals(highlight.Box, box) ? "box" : "other", ReferenceEquals(highlight.Target, window) ? "" : "target", DifferentialOwnedState.Snapshot(window),
            DifferentialOwnedState.Snapshot(errors), DifferentialOwnedState.Snapshot(box.ScrollCache, "<FirstLine>k__BackingField"),
            box.Window == window ? "" : "window", box.Bounds.ToString(), box.TextArea.ToString(), Snapshot(box.Text, "<Data>k__BackingField", "<First>k__BackingField", "<Last>k__BackingField"));
        var before = Untouched();
        long result;
        if (key == "caret_place")
        {
            result = box.PlaceCaretAt(ReadShort(a, "x"), ReadShort(a, "y"), metrics, draw, highlight, 0, errors, out var line, out var lineStart, out var position);
            s["out_line"] = (short)line;
            s["out_line_start"] = (short)lineStart;
            s["out_position"] = (short)position;
        }
        else
        {
            result = box.Click(ReadShort(a, "x"), ReadShort(a, "y"), metrics, draw, highlight, 0, errors);
        }
        if (before != Untouched() || !ReferenceEquals(box.LineStarts, starts) || !ReferenceEquals(box.LineHeights, heights) || box.Text.Data.Length != 64)
        {
            var changed = before.Split('|').Zip(Untouched().Split('|')).Select((p, i) => p.First == p.Second ? -1 : i).Where(i => i >= 0);
            throw new InvalidDataException("Unmapped text-box mutation " + string.Join(",", changed));
        }
        s["gap_first"] = box.Text.First;
        s["gap_last"] = box.Text.Last;
        s["text"] = new JsonArray(box.Text.Data.Select(x => (JsonNode?)JsonValue.Create((int)x)).ToArray());
        s["selected_line"] = (short)box.SelectedLine;
        s["caret_line_start"] = (short)box.CaretLineStart;
        s["caret_position"] = (short)box.CaretPosition;
        s["first_line"] = box.ScrollCache.FirstLine;
        s["starts_count"] = starts.Count;
        PutNumbers(s, "starts", Enumerable.Range(0, WordList.FixedCapacity).Select(i => (int)starts[i]));
        s["heights_count"] = heights.Count;
        PutNumbers(s, "heights", Enumerable.Range(0, PairList.FixedCapacity).SelectMany(i => new[] { (int)heights[i].X, heights[i].Y }));
        s["caret_x"] = highlight.CaretX;
        s["caret_y"] = highlight.CaretY;
        return result;
    }

    private static ushort[] ReadWordsUnsigned(JsonObject state, string name) => state[name]!.AsArray().Select(x => checked((ushort)x!.GetValue<long>())).ToArray();

    // the hide and the repaint over the owned window list
    private static long InvokeWindows(string key, JsonObject a, JsonObject s)
    {
        var draw = new GuiDrawServices(Reject<IGuiDrawContext>(), Reject<IGuiCursor>(), new GuiColors(), Reject<IGuiWidgetPainter>(), Reject<IGuiTextPainter>());
        var windows = new GuiWindowList();
        var target = new GuiKeyTarget();
        var interaction = new GuiInteraction();
        var clips = new GuiClipState(draw.Context);
        var pointer = new GuiPointerState();
        var highlight = new GuiEboxHighlight(Reject<IGuiSurfaceOps>(), Reject<IGuiCursor>());
        var errors = new GuiErrorState();
        var cursor = new GuiCursor<object>(Reject<IGuiCursorSurfaces<object>>(), Reject<IGuiCursorHandlers>(), pointer, draw.Colors);
        var manager = new GuiManager(new(windows, target, interaction, clips, new GuiWindowClips(windows, clips, draw.Context), draw, cursor, pointer, highlight,
            Reject<IGuiSurfaceOps>(), Reject<IGuiFontMetrics>(), errors, Reject<IGuiDisplay>(), 319));

        var all = new GuiOpenWindow[WindowCount];
        for (var i = 0; i < WindowCount; i++)
        {
            all[i] = new GuiOpenWindow(new GuiControls([])) { Flags = checked((ushort)ReadNumber(s, $"w{i}_flags")) };
            Load(s, $"w{i}_clip", all[i].Clip);
        }
        GuiOpenWindow? At(uint address)
        {
            if (address == 0)
            {
                return null;
            }
            var index = (address - FirstWindow) / Stride;
            return address >= FirstWindow && (address - FirstWindow) % Stride == 0 && index < WindowCount ? all[index] : throw new InvalidDataException("Not a window record");
        }
        uint Address(GuiOpenWindow? window) => window is null ? 0 : FirstWindow + (uint)Array.IndexOf(all, window) * Stride;

        // the chain from the head; the count must match it
        var links = Enumerable.Range(0, WindowCount).Select(i => ReadUInt(s, $"w{i}_link")).ToArray();
        for (var window = At(ReadUInt(s, "head")); window is not null; window = At(links[Array.IndexOf(all, window)]))
        {
            if (windows.Windows.Contains(window))
            {
                throw new InvalidDataException("The chain is a cycle");
            }
            windows.Windows.Add(window);
        }
        if (windows.Windows.Count != ReadNumber(s, "count"))
        {
            throw new InvalidDataException("The count is not the chain's length");
        }
        Load(s, "desktop", clips.Desktop);
        Load(s, "menu", clips.MenuClip);
        interaction.Flags = checked((ushort)ReadNumber(s, "gui_flags"));
        var hide = key == "hide_others_hidden";
        if (hide)
        {
            windows.Active = At(ReadUInt(s, "active"));
            interaction.HitWindow = At(ReadUInt(s, "hit_window"));
            interaction.Target = Token(ReadUInt(s, "pointer_target"));
            interaction.TargetTag = Tag(ReadUInt(s, "pointer_tag"));
        }
        string Untouched() => string.Join("|", Snapshot(interaction, "<Flags>k__BackingField", "<Target>k__BackingField", "<TargetTag>k__BackingField", "<HitWindow>k__BackingField"),
            DifferentialOwnedState.Snapshot(target), DifferentialOwnedState.Snapshot(pointer), Snapshot(highlight), Snapshot(cursor), DifferentialOwnedState.Snapshot(errors),
            DifferentialOwnedState.Snapshot(draw.Colors));
        var before = Untouched();
        var activeBefore = windows.Active;

        long result;
        GuiRegion? argument = null;
        if (hide)
        {
            result = manager.HideWindow(At(ReadUInt(a, "window")));
        }
        else
        {
            argument = DifferentialNext.Region(s, "region");
            result = manager.RepaintRegion(argument);
        }
        if (before != Untouched() || (!hide && !ReferenceEquals(activeBefore, windows.Active)))
        {
            throw new InvalidDataException("Unmapped window-manager mutation");
        }

        var list = windows.Windows;
        for (var i = 0; i < WindowCount; i++)
        {
            s[$"w{i}_flags"] = all[i].Flags;
            DifferentialNext.ReadRegion(s, $"w{i}_clip", all[i].Clip);
            var at = list.IndexOf(all[i]);
            if (at >= 0)
            {
                s[$"w{i}_link"] = at + 1 < list.Count ? Address(list[at + 1]) : 0;
            }
        }
        s["head"] = list.Count > 0 ? Address(list[0]) : 0;
        s["count"] = list.Count;
        DifferentialNext.ReadRegion(s, "desktop", clips.Desktop);
        DifferentialNext.ReadRegion(s, "menu", clips.MenuClip);
        s["gui_flags"] = interaction.Flags;
        if (hide)
        {
            s["active"] = Address(windows.Active);
            s["hit_window"] = Address(interaction.HitWindow);
            s["pointer_target"] = Pointer(interaction.Target);
            s["pointer_tag"] = Tag(interaction.TargetTag);
        }
        else
        {
            DifferentialNext.ReadRegion(s, "region", argument!);
        }
        return result;
    }

    // a region's count, bounds and all sixteen slots restored in place (the records are owned by their windows and the clip state)
    private static void Load(JsonObject s, string prefix, GuiRegion region)
    {
        var source = DifferentialNext.Region(s, prefix);
        region.Restore((ushort)source.Count, Enumerable.Range(0, GuiRegion.Capacity).Select(i => source[i]).ToArray());
        region.Bounds = source.Bounds;
    }

    // a resource tag dword as the product's four-character tag (null for 0) and back
    private static string? Tag(uint value) => value == 0 ? null : Encoding.Latin1.GetString(BitConverter.GetBytes(value));

    private static uint Tag(string? value) => value is null ? 0 : BitConverter.ToUInt32(Encoding.Latin1.GetBytes(value));
}
