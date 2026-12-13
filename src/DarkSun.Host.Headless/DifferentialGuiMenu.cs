using System.Text;
using System.Text.Json.Nodes;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the GUI menu wave (contracts/differential/gui-menu-v1, keys menu1_*): the chain region, layout, open, entry draw, close of every menu of a
/// window, entry state change, selection, popup close and hotkey search of the drop-down menus, and the caption draw. Each case rebuilds the four listed windows, the
/// menus' window, the four menu records, the drawing context and clip state, the colours, cursor and pointer cells from the typed state, calls the product method with
/// painters that record every primitive (line, filled rectangle, outline, point, bitmap frame, text) in order, rejects a change of state the case does not map, and
/// writes the exit state and the recorded calls back.
/// </summary>
// Checks the menu1_* entries (sub_37059 exe 0x2C459, sub_3711C exe 0x2C51C, sub_37595 exe 0x2C995, sub_37612 exe 0x2CA12, sub_37A5F exe 0x2CE5F, sub_37C5D exe 0x2D05D,
// sub_37FEF exe 0x2D3EF, sub_38186 exe 0x2D586, sub_38303 exe 0x2D703, sub_389FA exe 0x2DDFA); tests: DifferentialGuiMenuTests
internal static class DifferentialGuiMenu
{
    private const uint Segment = 0x8000_0000;
    private const int WindowCount = 4;
    private const uint WindowStride = 0x200;
    private const uint MenuWindow = Segment | 0x800;
    private const int MenuCount = 4;
    private const uint FirstMenu = Segment | 0x1000;
    private const uint MenuStride = 0x100;
    private const int Slots = 3;
    private static readonly uint[] Bitmaps = [Segment | 0x4000, Segment | 0x4100];
    private const int Records = 160;
    private const int Width = 19;
    private const int TextBytes = 24;

    public static bool Supports(string key) => key.StartsWith("menu1_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var world = new World(s);
        var before = world.Untouched();
        long result = key[6..] switch
        {
            "chain_redraw" => world.Manager.ChainRedraw(world.Menu(ReadUInt(a, "menu"))),
            "open" => world.Manager.OpenMenu(world.Menu(ReadUInt(a, "menu"))!),
            "draw_item" => world.Menu(ReadUInt(a, "menu"))!.DrawItem(ReadShort(a, "index"), ReadShort(a, "mode"), world.Interaction.Hover, world.ScreenRight, world.Colors,
                world.Painter, world.Painter),
            "close_all" => world.Manager.CloseAllMenus(world.Window(ReadUInt(a, "window"))!),
            "set_state" => GuiMenu.SetItemState(world.Window(ReadUInt(a, "window"))!, (int)ReadNumber(a, "menu_id"), (int)ReadNumber(a, "command"), ReadShort(a, "operation"),
                world.Interaction.Hover, world.ScreenRight, world.Draw, world.ClipState, world.Errors),
            "select_item" => world.Manager.SelectMenuItem(world.Menu(ReadUInt(a, "menu"))!, ReadShort(a, "index")),
            "close" => world.Manager.CloseMenu(world.Menu(ReadUInt(a, "menu"))!),
            "hotkey" => world.Hotkey(a, s),
            "caption" => world.Caption(s),
            "layout" => world.Menu(ReadUInt(a, "menu"))!.Layout(world.Object(ReadUInt(a, "window")), ReadShort(a, "left"), ReadShort(a, "top"), ReadShort(a, "right"),
                ReadShort(a, "bottom"), world.Fonts, Reject<IGuiResources>(), world.Errors),
            _ => throw new NotSupportedException(key),
        };
        if (before != world.Untouched())
        {
            throw new InvalidDataException("Unmapped menu-state mutation");
        }
        world.Write(s);
        return result;
    }

    // everything a case holds, built from its state, and written back
    private sealed class World
    {
        private readonly GuiOpenWindow[] _listed = new GuiOpenWindow[WindowCount];
        private readonly GuiOpenWindow _menuWindow;
        private readonly GuiMenu[] _menus = new GuiMenu[MenuCount];
        private readonly GuiWindowList _windows = new();
        private readonly DrawContext _context = new(new GraphicsSurfaces(0, 0));
        private readonly GuiPointerState _pointer = new();
        private readonly GuiCursor<object> _cursor;
        private readonly GuiKeyTarget _keyTarget = new();
        private readonly GuiEboxHighlight _highlight = new(Reject<IGuiSurfaceOps>(), Reject<IGuiCursor>());
        private readonly string _initialMessage = "\u0001unchanged";
        private readonly int _menuWindowEntries;

        public World(JsonObject s)
        {
            Colors = new GuiColors();
            var colours = ReadWords(s, "colours");
            for (var i = 0; i < colours.Length; i++)
            {
                Colors.Set(i, colours[i]);
            }
            Fonts = new GuiFontSet(Bytes(s, "font"));
            Painter = new RecordingPainter(this);
            Load(s, "context", _context.ClipRegion);
            _context.SetOrigin(ReadShort(s, "origin_x"), ReadShort(s, "origin_y"));
            ClipState = new GuiClipState(_context) { SavedOriginX = ReadShort(s, "saved_x"), SavedOriginY = ReadShort(s, "saved_y") };
            Load(s, "saved", ClipState.SavedClip);
            Load(s, "menu", ClipState.MenuClip);
            Load(s, "desktop", ClipState.Desktop);
            _pointer.PressState = ReadShort(s, "press_state");
            _pointer.HoverId = ReadShort(s, "hover_id");
            _cursor = new GuiCursor<object>(Reject<IGuiCursorSurfaces<object>>(), Reject<IGuiCursorHandlers>(), _pointer, Colors)
            {
                PageFlipping = ReadShort(s, "flipping"),
                ShownPage = ReadShort(s, "page_shown"),
                WorkPage = ReadShort(s, "page_work"),
            };
            Draw = new GuiDrawServices(_context, _cursor, Colors, Painter, Painter);
            Errors = new GuiErrorState { Code = ReadShort(s, "error_code"), Message = _initialMessage };
            ScreenRight = ReadShort(s, "screen_right");

            for (var i = 0; i < WindowCount; i++)
            {
                _listed[i] = new GuiOpenWindow(new GuiControls([]))
                {
                    Flags = checked((ushort)ReadNumber(s, $"w{i}_flags")),
                    X = ReadShort(s, $"w{i}_x"),
                    Y = ReadShort(s, $"w{i}_y"),
                };
                Load(s, $"w{i}_clip", _listed[i].Clip);
            }
            _menuWindow = new GuiOpenWindow(new GuiControls([]))
            {
                Flags = checked((ushort)ReadNumber(s, "mw_flags")),
                X = ReadShort(s, "mw_x"),
                Y = ReadShort(s, "mw_y"),
            };
            for (var m = 0; m < MenuCount; m++)
            {
                _menus[m] = new GuiMenu();
            }
            for (var m = 0; m < MenuCount; m++)
            {
                var p = $"m{m}_";
                var menu = _menus[m];
                menu.Id = ReadUInt(s, p + "id");
                menu.Bounds = Rectangle(s, p + "bounds");
                menu.Flags = checked((ushort)ReadNumber(s, p + "flags"));
                menu.Selected = ReadShort(s, p + "selected");
                menu.EntryWidthChars = checked((byte)ReadNumber(s, p + "width_chars"));
                menu.Owner = Object(ReadUInt(s, p + "owner"));
                menu.Root = (GuiMenu?)Object(ReadUInt(s, p + "root"));
                for (var j = 0; j < ReadNumber(s, p + "count"); j++)
                {
                    var q = $"{p}i{j}_";
                    var name = Bytes(s, q + "name").AsSpan(0, (int)ReadNumber(s, q + "name_length")).ToArray();
                    menu.Add(new GuiMenuItem(Encoding.Latin1.GetString(name), Rectangle(s, q + "bounds"), checked((ushort)ReadNumber(s, q + "flags")),
                        ReadUInt(s, q + "link"), (GuiMenu?)Object(ReadUInt(s, q + "submenu")), checked((ushort)ReadNumber(s, q + "command")),
                        checked((byte)ReadNumber(s, q + "hotkey")), ReadUInt(s, q + "bitmap"), Object(ReadUInt(s, q + "bitmap_pointer"))));
                }
            }
            _menuWindowEntries = (int)ReadNumber(s, "mw_count");
            for (var k = 0; k < _menuWindowEntries; k++)
            {
                var p = $"mw_e{k}_";
                _menuWindow.Entries.Add(new GuiWindowEntry(Tag(ReadUInt(s, p + "tag")), ReadUInt(s, p + "id")) { Resource = Object(ReadUInt(s, p + "pointer")) });
            }

            // the window list: the chain from the head, its length the count
            var links = Enumerable.Range(0, WindowCount).Select(i => ReadUInt(s, $"w{i}_link")).ToArray();
            for (var window = (GuiOpenWindow?)Object(ReadUInt(s, "head")); window is not null; window = (GuiOpenWindow?)Object(links[Array.IndexOf(_listed, window)]))
            {
                if (_windows.Windows.Contains(window))
                {
                    throw new InvalidDataException("The chain is a cycle");
                }
                _windows.Windows.Add(window);
            }
            if (_windows.Windows.Count != ReadNumber(s, "count"))
            {
                throw new InvalidDataException("The count is not the chain's length");
            }
            _windows.Active = (GuiOpenWindow?)Object(ReadUInt(s, "active"));

            Interaction = new GuiInteraction
            {
                Flags = checked((ushort)ReadNumber(s, "gui_flags")),
                Target = Object(ReadUInt(s, "pointer_target")),
                TargetTag = TagOrNull(ReadUInt(s, "pointer_tag")),
                Index = ReadShort(s, "pointer_entry"),
                HoverFlag = ReadShort(s, "hover_flag"),
                MenuOpen = ReadShort(s, "menu_open"),
                OpenRoot = (GuiMenu?)Object(ReadUInt(s, "open_root")),
            };
            _keyTarget.Window = (GuiOpenWindow?)Object(ReadUInt(s, "key_target"));
            Manager = new GuiManager(new GuiManagerServices(_windows, _keyTarget, Interaction, ClipState, new GuiWindowClips(_windows, ClipState, _context), Draw, _cursor, _pointer,
                _highlight, Reject<IGuiSurfaceOps>(), Fonts, Errors, Reject<IGuiDisplay>(), ScreenRight));
            FrameCounts = Enumerable.Range(0, Bitmaps.Length).Select(k => (int)ReadNumber(s, $"b{k}_frames")).ToArray();
        }

        public GuiColors Colors { get; }

        public GuiFontSet Fonts { get; }

        public RecordingPainter Painter { get; }

        public GuiClipState ClipState { get; }

        public GuiDrawServices Draw { get; }

        public GuiErrorState Errors { get; }

        public GuiInteraction Interaction { get; }

        public GuiManager Manager { get; }

        public int ScreenRight { get; }

        public int[] FrameCounts { get; }

        // the address of every record of the case, and an opaque token for any other value
        public object? Object(uint address)
        {
            if (address == 0)
            {
                return null;
            }
            for (var i = 0; i < WindowCount; i++)
            {
                if (address == (Segment | (uint)i * WindowStride))
                {
                    return _listed[i];
                }
            }
            if (address == MenuWindow)
            {
                return _menuWindow;
            }
            for (var m = 0; m < MenuCount; m++)
            {
                if (address == FirstMenu + (uint)m * MenuStride)
                {
                    return _menus[m];
                }
            }
            return Token(address);
        }

        public uint Address(object? value) => value switch
        {
            null => 0,
            GuiOpenWindow window when ReferenceEquals(window, _menuWindow) => MenuWindow,
            GuiOpenWindow window => Array.IndexOf(_listed, window) is var i and >= 0 ? Segment | (uint)i * WindowStride : throw new InvalidDataException("Unknown window"),
            GuiMenu menu => Array.IndexOf(_menus, menu) is var m and >= 0 ? FirstMenu + (uint)m * MenuStride : throw new InvalidDataException("Unknown menu"),
            _ => Pointer(value),
        };

        public GuiOpenWindow? Window(uint address) => (GuiOpenWindow?)Object(address);

        public GuiMenu? Menu(uint address) => (GuiMenu?)Object(address);

        public long Hotkey(JsonObject a, JsonObject s)
        {
            var words = s["message"]!.AsArray().Select(x => checked((ushort)x!.GetValue<long>())).ToArray();
            var found = Manager.FindMenuHotkey(Window(ReadUInt(a, "window"))!, Menu(ReadUInt(a, "menu"))!, new GuiMessage(words), out var answer);
            PutNumbers(s, "message", Enumerable.Range(0, 12).Select(i => (int)answer[i]));
            return found ? 1 : 0;
        }

        // the caption record: flags, draw flags, left, top, right (inclusive) and the 24 caption bytes
        public long Caption(JsonObject s)
        {
            var left = ReadShort(s, "caption_left");
            var text = Bytes(s, "caption_text");
            var record = new GuiControlRecord(GuiControlTag.Button, 0, left, ReadShort(s, "caption_top"), (short)(ReadShort(s, "caption_right") - left + 1), 0,
                checked((ushort)ReadNumber(s, "caption_flags")), DrawFlags: checked((ushort)ReadNumber(s, "caption_draw_flags")), Caption: Encoding.Latin1.GetString(text));
            var controls = new GuiControls([record]);
            return controls.DrawCaption(record, Colors, Painter);
        }

        // the state the case does not map: a change of it is a mutation the native side would not show
        public string Untouched() => string.Join("|", Snapshot(Interaction, "<Flags>k__BackingField", "<Target>k__BackingField", "<Index>k__BackingField",
                "<MenuOpen>k__BackingField", "<OpenRoot>k__BackingField"), Snapshot(_cursor, "<pointer>P", "<colors>P"), Snapshot(_pointer, "<PressState>k__BackingField", "<HoverId>k__BackingField"),
            Snapshot(_highlight), DifferentialOwnedState.Snapshot(Colors), _menuWindowEntries == _menuWindow.Entries.Count ? "" : "entries",
            string.Join(",", _menuWindow.Entries.Select(e => e.Tag + e.Id + Address(e.Resource))), _menuWindow.Flags + "," + _menuWindow.X + "," + _menuWindow.Y,
            string.Join(",", _listed.Select(w => w.X + "," + w.Y)), _context.DrawSurface);

        public void Write(JsonObject s)
        {
            for (var i = 0; i < WindowCount; i++)
            {
                s[$"w{i}_flags"] = _listed[i].Flags;
                DifferentialNext.ReadRegion(s, $"w{i}_clip", _listed[i].Clip);
                var at = _windows.Windows.IndexOf(_listed[i]);
                if (at >= 0)
                {
                    s[$"w{i}_link"] = at + 1 < _windows.Windows.Count ? Address(_windows.Windows[at + 1]) : 0;
                }
            }
            s["head"] = _windows.Windows.Count > 0 ? Address(_windows.Windows[0]) : 0;
            s["count"] = _windows.Windows.Count;
            s["active"] = Address(_windows.Active);
            for (var m = 0; m < MenuCount; m++)
            {
                var p = $"m{m}_";
                var menu = _menus[m];
                s[p + "id"] = menu.Id;
                PutNumbers(s, p + "bounds", Words(menu.Bounds));
                s[p + "flags"] = menu.Flags;
                s[p + "selected"] = (short)menu.Selected;
                s[p + "width_chars"] = menu.EntryWidthChars;
                s[p + "owner"] = Address(menu.Owner);
                s[p + "root"] = Address(menu.Root);
                if (menu.Items.Count != ReadNumber(s, p + "count"))
                {
                    throw new InvalidDataException("An entry count changed");
                }
                for (var j = 0; j < menu.Items.Count; j++)
                {
                    var q = $"{p}i{j}_";
                    var item = menu.Items[j];
                    PutNumbers(s, q + "bounds", Words(item.Bounds));
                    s[q + "flags"] = item.Flags;
                    s[q + "link"] = item.SubmenuLink;
                    s[q + "submenu"] = Address(item.Submenu);
                    s[q + "command"] = item.CommandId;
                    s[q + "hotkey"] = item.Hotkey;
                    s[q + "bitmap"] = item.BitmapId;
                    s[q + "bitmap_pointer"] = Address(item.Bitmap);
                }
            }
            DifferentialNext.ReadRegion(s, "context", _context.ClipRegion);
            DifferentialNext.ReadRegion(s, "saved", ClipState.SavedClip);
            DifferentialNext.ReadRegion(s, "menu", ClipState.MenuClip);
            DifferentialNext.ReadRegion(s, "desktop", ClipState.Desktop);
            var (x, y) = _context.GetOrigin();
            s["origin_x"] = x;
            s["origin_y"] = y;
            s["saved_x"] = ClipState.SavedOriginX;
            s["saved_y"] = ClipState.SavedOriginY;
            s["gui_flags"] = Interaction.Flags;
            s["pointer_target"] = Address(Interaction.Target);
            s["pointer_entry"] = Interaction.Index;
            s["menu_open"] = Interaction.MenuOpen;
            s["open_root"] = Address(Interaction.OpenRoot);
            s["key_target"] = Address(_keyTarget.Window);
            s["press_state"] = (short)_pointer.PressState;
            s["hover_id"] = (short)_pointer.HoverId;
            s["error_code"] = (short)Errors.Code;
            if (Errors.Message != _initialMessage)
            {
                var text = Bytes(s, "error_text");
                var message = Encoding.Latin1.GetBytes(Errors.Message);
                if (message.Length >= text.Length)
                {
                    throw new InvalidDataException("The error message does not fit the observed buffer");
                }
                message.CopyTo(text, 0);
                text[message.Length] = 0;
                PutNumbers(s, "error_text", text.Select(b => (int)b));
            }
            var records = Painter.Records;
            if (records.Count > Records)
            {
                throw new InvalidDataException("More drawing calls than the trace holds");
            }
            var draws = new int[1 + Records * Width];
            draws[0] = records.Count;
            for (var r = 0; r < records.Count; r++)
            {
                records[r].CopyTo(draws, 1 + r * Width);
            }
            PutNumbers(s, "draws", draws);
        }

        private static GuiRectangle Rectangle(JsonObject s, string name)
        {
            var w = ReadWords(s, name);
            return new GuiRectangle(w[0], w[1], w[2], w[3]);
        }

        private static IEnumerable<int> Words(GuiRectangle r) => [(short)r.Left, (short)r.Top, (short)r.Right, (short)r.Bottom];

        private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();

        // a region's count, bounds and all sixteen slots restored in place
        private static void Load(JsonObject s, string prefix, GuiRegion region)
        {
            var source = DifferentialNext.Region(s, prefix);
            region.Restore((ushort)source.Count, Enumerable.Range(0, GuiRegion.Capacity).Select(i => source[i]).ToArray());
            region.Bounds = source.Bounds;
        }

        private static string Tag(uint value) => Encoding.Latin1.GetString(BitConverter.GetBytes(value));

        private static string? TagOrNull(uint value) => value == 0 ? null : Tag(value);

        // the bitmap of the case at an address: its frame count is the word at +4
        public int FrameCount(object bitmap)
        {
            var at = Array.IndexOf(Bitmaps, Address(bitmap));
            return at >= 0 ? FrameCounts[at] : throw new InvalidDataException("Not a bitmap of the case");
        }
    }

    // the painters: every primitive is one record of the trace (the primitive's 1-based place in the contract's list, its argument words, the text's bytes)
    private sealed class RecordingPainter(World world) : IGuiWidgetPainter, IGuiTextPainter
    {
        public List<int[]> Records { get; } = [];

        public int CaptionFontHeight => throw new InvalidDataException("The caption font height is not part of the menu wave");

        public void Line(int x0, int y0, int x1, int y1, int color) => Add(1, x0, y0, x1, y1, color);

        public void FillRect(int x0, int y0, int x1, int y1, int color) => Add(2, x0, y0, x1, y1, color);

        public void FrameRect(int x0, int y0, int x1, int y1, int color) => Add(3, x0, y0, x1, y1, color);

        public void Point(int x, int y, int color) => Add(4, x, y, color);

        public int DrawBitmap(int x, int y, int mode, object? bitmap, int frame)
        {
            var pointer = world.Address(bitmap);
            Add(5, x, y, mode, (int)(pointer & 0xFFFF), (int)(pointer >> 16), frame);
            return 0;
        }

        public int FrameCount(object bitmap) => world.FrameCount(bitmap);

        public void SelectUiFont()
        {
        }

        public int TextWidth(ReadOnlySpan<byte> text) => world.Fonts.TextWidth(text);

        public void DrawText(int x, int y, int inkIndex, short ink, ReadOnlySpan<byte> text)
        {
            if (text.Length > TextBytes)
            {
                throw new InvalidDataException("A text longer than the trace holds");
            }
            var bytes = new byte[TextBytes];
            text.CopyTo(bytes);
            Add([6, x, y, 0, 0, inkIndex, ink, .. Enumerable.Range(0, TextBytes / 2).Select(i => bytes[2 * i] | bytes[2 * i + 1] << 8)]);
        }

        private void Add(params int[] values)
        {
            var record = new int[Width];
            for (var i = 0; i < values.Length; i++)
            {
                record[i] = (ushort)values[i];
            }
            Records.Add(record);
        }
    }
}
