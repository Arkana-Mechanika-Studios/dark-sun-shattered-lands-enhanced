using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Presentation;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the presentation differential batch (contracts/differential/present-v1-1, keys present1_*): the name plate restore, the combat background
/// release, the display hold, the region flag overlay, the surface scroll and the text line clear. A case loads the surface table and the arena words into the product's
/// <see cref="GraphicsSurfaces"/>, attaches a 320 x 200 canvas to each screen page holding the page's pixels from the original's planar video memory, runs the product
/// method and writes the table, the arena word, the pages and the method's own cells back.
/// </summary>
// The present1_* entries drive sub_29BBA exe 0x1EFBA, sub_8A106 exe 0x82666, sub_284FD exe 0x1D8FD, sub_24716 exe 0x19B16, gfx_scroll_surface sub_1EBB4 exe 0x13FB4 and
// sub_1F646 exe 0x14A46; tests: DifferentialPresentTests
internal static class DifferentialPresent
{
    private const int Pages = 2;
    private const int Width = 320;
    private const int Height = 200;
    private const int Records = 8;

    public static bool Supports(string key) => key.StartsWith("present1_", StringComparison.Ordinal) || key.StartsWith("present2_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var name = key["present1_".Length..];
        if (name == "display_hold")
        {
            return Hold(a, s);
        }
        var surfaces = new GraphicsSurfaces(checked((ushort)ReadNumber(s, "arena_next")), checked((ushort)ReadNumber(s, "arena_limit")));
        DifferentialCine.Load(surfaces, s);
        var canvases = new SurfaceCanvases(surfaces);
        var pages = s.ContainsKey("page0") ? new IndexedCanvas[Pages] : [];
        for (var p = 0; p < pages.Length; p++)
        {
            pages[p] = new IndexedCanvas(Width, Height);
            DifferentialCine.Bytes(s, "page" + p).CopyTo(pages[p].Pixels, 0);
            canvases.Attach((ushort)p, pages[p]);
        }
        switch (name)
        {
            case "plate":
            {
                var panels = new InterfacePanels(surfaces, canvases) { PlateBackground = ReadShort(s, "plate_background"), PlateDrawn = ReadShort(s, "plate_drawn") };
                panels.RestorePlate();
                s["plate_drawn"] = panels.PlateDrawn;
                break;
            }
            case "combat_release":
            {
                var background = new CombatBackground(surfaces, canvases);
                SetProperty(background, nameof(CombatBackground.Scratch), ReadShort(s, "scratch_surface"));
                // the cached digits stand for the far block DS:2EC6 points at; the free answers 0
                background.Numbers = ReadNumber(s, "numbers") == 0 ? null : (Bitmap)RuntimeHelpers.GetUninitializedObject(typeof(Bitmap));
                background.Release();
                s["numbers"] = background.Numbers is null ? 0 : ReadNumber(s, "numbers");
                s["scratch_surface"] = background.Scratch;
                break;
            }
            case "region_flags":
            {
                var grid = ReadNumber(s, "grid_pointer") == 0 ? null : new RegionGrid(DifferentialCine.Bytes(s, "grid"));
                new RegionFlagOverlay(new SurfacePainter(surfaces, canvases)).Draw(grid, ReadShort(s, "view_x"), ReadShort(s, "view_y"));
                break;
            }
            case "scroll":
                new SurfaceScroll(surfaces, canvases).Scroll(checked((ushort)ReadNumber(a, "surface")), ReadShort(a, "dx"), ReadShort(a, "dy"),
                    ReadNumber(a, "wrap") != 0, checked((ushort)ReadNumber(a, "colour")));
                break;
            case "clear_line":
            {
                var engine = new TextEngine(surfaces, canvases);
                var context = new TextContext
                {
                    Surface = checked((ushort)ReadNumber(s, "context_surface")),
                    X = ReadShort(s, "context_x"),
                    Y = ReadShort(s, "context_y"),
                    Font = Font.Read(DifferentialCine.Bytes(s, "font")),
                };
                engine.SetContext(context);
                engine.ClearLine();
                s["context_x"] = context.X;
                s["context_y"] = context.Y;
                break;
            }
            case "wrapped":
            {
                var engine = new TextEngine(surfaces, canvases);
                engine.Glyphs = new DarkSun.Presentation.Gui.GuiGlyphSink(engine, surfaces, canvases);
                var context = new TextContext
                {
                    Surface = checked((ushort)ReadNumber(s, "context_surface")),
                    X = ReadShort(s, "context_x"),
                    Y = ReadShort(s, "context_y"),
                    Font = Font.Read(DifferentialCine.Bytes(s, "font")),
                    Source = new TextPointer(DifferentialCine.Bytes(s, "text"), 0),
                    Alignment = checked((ushort)ReadNumber(s, "context_alignment")),
                };
                engine.SetContext(context);
                engine.FormatWrappedText();
                s["context_x"] = context.X;
                s["context_y"] = context.Y;
                break;
            }
            case "fade_to_colour":
            case "fade_in":
            {
                var palette = new Palette(DifferentialCine.Bytes(s, "palette"));
                var fades = new ScreenFades(surfaces, canvases, new SurfacePainter(surfaces, canvases), palette);
                if (name == "fade_in")
                {
                    fades.FadeIn(ReadShort(a, "source"), ReadShort(a, "destination"));
                }
                else
                {
                    fades.FadeToColour(ReadShort(a, "surface"), checked((ushort)ReadNumber(a, "colour")));
                }
                palette.Store(s);
                break;
            }
            default:
                throw new NotSupportedException(key);
        }
        DifferentialCine.Store(surfaces, s);
        s["arena_next"] = surfaces.ArenaNext;
        for (var p = 0; p < pages.Length; p++)
        {
            PutNumbers(s, "page" + p, pages[p].Pixels.Select(b => (int)b));
        }
        return 0;
    }

    private static long Hold(JsonObject a, JsonObject s)
    {
        var display = new Display();
        var hold = new DisplayHold(display) { Count = ReadShort(s, "hold"), RedrawPending = ReadShort(s, "redraw"), ExchangeEnabled = ReadShort(s, "exchange_enabled") };
        hold.Release(checked((ushort)ReadNumber(a, "reset")));
        s["hold"] = hold.Count;
        s["redraw"] = hold.RedrawPending;
        s["exchange_enabled"] = hold.ExchangeEnabled;
        // the traced exchanges: the count, then one record (the callee's place in the list, 1) per call
        var records = new int[1 + Records * 2];
        records[0] = display.Presents;
        for (var k = 0; k < Math.Min(display.Presents, Records); k++)
        {
            records[1 + 2 * k] = 1;
        }
        PutNumbers(s, "exchanges", records);
        return 0;
    }

    /// <summary>
    /// The DAC as the harness fakes it (fequiv_rt.c pure_dac): 256 entries of three six-bit components, and the log of the bytes written to ports 3C8h and 3C9h (the
    /// index, then the three components, for each colour written).
    /// </summary>
    // The fades' palette routines: the entry read sub_1C2CF exe 0x116CF and the entry write sub_1C28C exe 0x1168C run unmodified on the original's side
    private sealed class Palette(byte[] colours) : IFadePalette
    {
        private const int LogWrites = 4096;
        private readonly List<(byte Port, byte Value)> _log = [];

        public (byte Red, byte Green, byte Blue) Read(int index) => (colours[3 * index], colours[3 * index + 1], colours[3 * index + 2]);

        public void Write(int index, byte red, byte green, byte blue)
        {
            _log.Add((0xC8, (byte)index));
            foreach (var component in new[] { red, green, blue })
            {
                _log.Add((0xC9, component));
            }
            (colours[3 * index], colours[3 * index + 1], colours[3 * index + 2]) = ((byte)(red & 0x3F), (byte)(green & 0x3F), (byte)(blue & 0x3F));
        }

        public void WaitRetrace()
        {
        }

        public void Store(JsonObject s)
        {
            PutNumbers(s, "palette", colours.Select(b => (int)b));
            var log = new int[2 + 2 * LogWrites];
            (log[0], log[1]) = (_log.Count & 0xFF, (_log.Count >> 8) & 0xFF);
            for (var k = 0; k < Math.Min(_log.Count, LogWrites); k++)
            {
                (log[2 + 2 * k], log[3 + 2 * k]) = (_log[k].Port, _log[k].Value);
            }
            PutNumbers(s, "dac_log", log);
        }
    }

    private sealed class Display : IGuiDisplay
    {
        public int Presents { get; private set; }

        public void Present() => Presents++;
    }
}
