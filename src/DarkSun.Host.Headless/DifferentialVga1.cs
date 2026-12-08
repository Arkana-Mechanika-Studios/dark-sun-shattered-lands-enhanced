using System.Reflection;
using System.Text.Json.Nodes;
using DarkSun.Core.Frontend;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the video-card differential batches: wave 1 (contracts/differential/vga-v1-1-2, keys vga1_*), the graphics driver's exclusive-or
/// pixel and line and the GUI's rubber-band outline drawn with them, and wave 2 (vga-v1-2-1, keys vga2_*), the driver's plain pixel, pixel read, filled
/// rectangle, line and outline and the whole-page copy, and wave 3 (vga-v1-3-1, keys vga3_*), the drawing context's clipped line, fill, outline and pixel. Each case loads the surface table (handles 0..3) into the product's <see cref="GraphicsSurfaces"/>,
/// attaches a canvas to each of the two roots holding the root's pixels from its window of the original's planar video memory (pixel (x, y) at plane index
/// 4 * (row * pitch) + column for a root whose left corner is a multiple of four), calls the product method and writes the canvases and the table back.
/// </summary>
// orig: vga1_* entries (sub_21758 exe 0x16B58, sub_212B5 exe 0x166B5, sub_394E4 exe 0x2E8E4) and vga2_* entries (sub_1C2F4 exe 0x116F4, sub_1C418 exe 0x11818,
// sub_1CC8C exe 0x1208C, sub_1C544 exe 0x11944, sub_1CB7C exe 0x11F7C, sub_24A90 exe 0x19E90, sub_3F5F8 exe 0x349F8) and vga3_* entries
// (sub_3E9B4 exe 0x33DB4, sub_3EAFD exe 0x33EFD, sub_3EC46 exe 0x34046, sub_3F28C exe 0x3468C); tests: DifferentialVga1Tests
internal static class DifferentialVga1
{
    private const int Handles = 4;
    private const int Roots = 2;
    private static readonly string[] Columns = ["base", "aux", "left", "top", "right", "bottom", "flags"];
    private static readonly string[] Tables = ["_base", "_size", "_left", "_top", "_right", "_bottom", "_flags"];

    public static bool Supports(string key) => key.StartsWith("vga1_", StringComparison.Ordinal) || key.StartsWith("vga2_", StringComparison.Ordinal)
        || key.StartsWith("vga3_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var surfaces = new GraphicsSurfaces(0, 0);
        Load(surfaces, s);
        var canvases = new SurfaceCanvases(surfaces);
        var roots = new IndexedCanvas[Roots];
        for (var r = 0; r < Roots; r++)
        {
            roots[r] = ReadWindow(surfaces, (ushort)r, Bytes(s, "root" + r + "_pixels"));
            canvases.Attach((ushort)r, roots[r]);
        }
        var painter = new SurfacePainter(surfaces, canvases);
        long returned = 0;
        switch (key)
        {
            case "vga1_xor_pixel":
                painter.XorPixel(ReadShort(a, "surface"), ReadShort(a, "x"), ReadShort(a, "y"), checked((ushort)ReadNumber(a, "value")));
                break;
            case "vga1_xor_line":
                painter.XorLine(ReadShort(a, "surface"), ReadShort(a, "x1"), ReadShort(a, "y1"), ReadShort(a, "x2"), ReadShort(a, "y2"),
                    checked((ushort)ReadNumber(a, "value")));
                break;
            case "vga1_outline":
                var colors = new GuiColors();
                colors.Set(1, unchecked((short)ReadNumber(s, "colour1")));
                colors.Set(8, unchecked((short)ReadNumber(s, "colour8")));
                GuiOutline.Draw(new GuiSurfaceDrawing(surfaces, canvases, painter), ReadShort(s, "page"), colors,
                    ReadShort(a, "left"), ReadShort(a, "top"), ReadShort(a, "right"), ReadShort(a, "bottom"));
                break;
            case "vga2_put_pixel":
                painter.PutPixel(ReadShort(a, "surface"), ReadShort(a, "x"), ReadShort(a, "y"), Colour(a));
                break;
            case "vga2_get_pixel":
                returned = painter.GetPixel(ReadShort(a, "surface"), ReadShort(a, "x"), ReadShort(a, "y"));
                break;
            case "vga2_fill_rect":
                painter.FillRect(ReadShort(a, "surface"), ReadShort(a, "left"), ReadShort(a, "top"), ReadShort(a, "right"), ReadShort(a, "bottom"), Colour(a));
                break;
            case "vga2_line":
                painter.Line(ReadShort(a, "surface"), ReadShort(a, "x1"), ReadShort(a, "y1"), ReadShort(a, "x2"), ReadShort(a, "y2"), Colour(a));
                break;
            case "vga2_outline":
                painter.Outline(ReadShort(a, "surface"), ReadShort(a, "left"), ReadShort(a, "top"), ReadShort(a, "right"), ReadShort(a, "bottom"), Colour(a));
                break;
            case "vga2_page_copy":
            case "vga2_page_copy_2":
                new SurfacePageCopy(surfaces, canvases).Copy(ReadShort(a, "source"), ReadShort(a, "destination"));
                break;
            case "vga3_line":
            case "vga3_fill_rect":
            case "vga3_outline":
            case "vga3_plot":
                returned = Clipped(key, a, s, surfaces, painter);
                break;
            default:
                throw new NotSupportedException(key);
        }
        Store(surfaces, s);
        for (var r = 0; r < Roots; r++)
        {
            var window = Bytes(s, "root" + r + "_pixels");
            WriteWindow(surfaces, (ushort)r, roots[r], window);
            PutNumbers(s, "root" + r + "_pixels", window.Select(b => (int)b));
        }
        return returned;
    }

    // wave 3: the drawing context (origin, draw surface, clip list) and the display exchange (bracket, shown and work pages, redraw word) around the clipped
    // shapes; the exchange's copy path is outside the campaign's domain, so its surfaces refuse every call
    private static long Clipped(string key, JsonObject a, JsonObject s, GraphicsSurfaces surfaces, SurfacePainter painter)
    {
        var context = new DrawContext(surfaces) { DrawSurface = ReadShort(s, "draw_surface") };
        context.SetOrigin(ReadShort(s, "origin_x"), ReadShort(s, "origin_y"));
        GuiRegion.Copy(DifferentialNext.Region(s, "context"), context.ClipRegion);
        var cursor = new GuiCursor<object>(Reject<IGuiCursorSurfaces<object>>(), Reject<IGuiCursorHandlers>(), new GuiPointerState(), new GuiColors())
        {
            ShownPage = ReadShort(s, "shown_page"),
            WorkPage = ReadShort(s, "work_page"),
            RedrawPending = ReadShort(s, "redraw"),
        };
        var display = new DisplayDirtyRegion<object>(cursor, Reject<IGuiCursorSurfaces<object>>()) { Bracket = ReadShort(s, "bracket") };
        var shapes = new ClippedShapeDraw<object>(context, surfaces, painter, display);
        var returned = key switch
        {
            "vga3_line" => shapes.Line(ReadShort(a, "x0"), ReadShort(a, "y0"), ReadShort(a, "x1"), ReadShort(a, "y1"), Colour(a)),
            "vga3_fill_rect" => shapes.FillRect(ReadShort(a, "x0"), ReadShort(a, "y0"), ReadShort(a, "x1"), ReadShort(a, "y1"), Colour(a)),
            "vga3_outline" => shapes.Outline(ReadShort(a, "x0"), ReadShort(a, "y0"), ReadShort(a, "x1"), ReadShort(a, "y1"), Colour(a)),
            _ => shapes.Plot(ReadShort(a, "x"), ReadShort(a, "y"), Colour(a)),
        };
        s["redraw"] = cursor.RedrawPending;
        return returned;
    }

    private static ushort Colour(JsonObject a) => checked((ushort)ReadNumber(a, "colour"));

    // the seven columns of the table for handles 0..3, through the product's own arrays (the table has no setter for the link, size and flag words)
    private static void Load(GraphicsSurfaces surfaces, JsonObject s)
    {
        for (var c = 0; c < Columns.Length; c++)
        {
            var values = s["surface_" + Columns[c]]!.AsArray().Select(x => x!.GetValue<long>()).ToArray();
            var table = Table(surfaces, c);
            for (var h = 0; h < Handles; h++)
            {
                // the element type decides (the runtime lets a short[] pass a ushort[] type test and the reverse)
                if (table.GetType().GetElementType() == typeof(short))
                {
                    table.SetValue(checked((short)values[h]), h);
                }
                else
                {
                    table.SetValue(checked((ushort)values[h]), h);
                }
            }
        }
    }

    private static void Store(GraphicsSurfaces surfaces, JsonObject s)
    {
        for (var c = 0; c < Columns.Length; c++)
        {
            var table = Table(surfaces, c);
            PutNumbers(s, "surface_" + Columns[c], Enumerable.Range(0, Handles).Select(h => Convert.ToInt32(table.GetValue(h))));
        }
    }

    private static Array Table(GraphicsSurfaces surfaces, int column) =>
        (Array)typeof(GraphicsSurfaces).GetField(Tables[column], BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(surfaces)!;

    private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();

    // the root's rows in its window: (right >> 2) - (left >> 2) + 1 groups of four plane bytes per row
    private static int Pitch(GraphicsSurfaces surfaces, ushort root) =>
        (((ushort)surfaces.Right(root) >> 2) - ((ushort)surfaces.Left(root) >> 2) + 1) & 0xFFFF;

    private static IndexedCanvas ReadWindow(GraphicsSurfaces surfaces, ushort root, byte[] window)
    {
        var canvas = new IndexedCanvas(surfaces.Right(root) - surfaces.Left(root) + 1, surfaces.Bottom(root) - surfaces.Top(root) + 1);
        var pitch = Pitch(surfaces, root);
        for (var row = 0; row < canvas.Height; row++)
        {
            for (var column = 0; column < canvas.Width; column++)
            {
                canvas.Pixels[row * canvas.Width + column] = window[4 * row * pitch + column];
            }
        }
        return canvas;
    }

    private static void WriteWindow(GraphicsSurfaces surfaces, ushort root, IndexedCanvas canvas, byte[] window)
    {
        var pitch = Pitch(surfaces, root);
        for (var row = 0; row < canvas.Height; row++)
        {
            for (var column = 0; column < canvas.Width; column++)
            {
                window[4 * row * pitch + column] = canvas.Pixels[row * canvas.Width + column];
            }
        }
    }
}
