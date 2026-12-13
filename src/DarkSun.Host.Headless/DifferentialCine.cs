using System.Reflection;
using System.Text.Json.Nodes;
using DarkSun.Core.Cinematics;
using DarkSun.Presentation;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the cinematic-transition differential batch (contracts/differential/cine-v1-1, keys cine_*): the transition helpers of the
/// movie player that no shipped scene reaches. Each case loads the whole surface table (256 slots) into the product's <see cref="GraphicsSurfaces"/>,
/// attaches a 320 x 200 canvas to each screen page holding the page's pixels from the original's planar video memory (pixel (x, y) at plane index
/// 320 * y + x), loads the transition words and the edge tables, calls the product method through the same surface routines the SDL player uses, and
/// writes the canvases, the table, the words and the edge tables back.
/// </summary>
// The cine_* entries drive these routines of the original (sub_93BC4 exe 0x8CC64, sub_95E48 exe 0x8EF58, sub_97DF4 exe 0x91414, sub_95E50 exe 0x8EF60, sub_95EF5 exe 0x8F005, sub_97685 exe 0x90795, sub_97756 exe 0x90866, sub_9781C exe 0x9092C,
// sub_985AD exe 0x91BCD, sub_9734F exe 0x9045F, sub_9653B exe 0x8F64B, sub_966AD exe 0x8F7BD, sub_96827 exe 0x8F937, sub_9699F exe 0x8FAAF,
// sub_96B1F exe 0x8FC2F, sub_971C1 exe 0x902D1, sub_96E49 exe 0x8FF59, sub_96C30 exe 0x8FD40, sub_970CB exe 0x901DB, sub_973D5 exe 0x904E5);
// tests: DifferentialCineTests
internal static class DifferentialCine
{
    private const int Pages = 2;
    private const int Width = 320;
    private const int Height = 200;
    private static readonly string[] Columns = ["base", "aux", "left", "top", "right", "bottom", "flags"];
    private static readonly string[] Tables = ["_base", "_size", "_left", "_top", "_right", "_bottom", "_flags"];

    public static bool Supports(string key) => key.StartsWith("cine_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var name = key["cine_".Length..];
        switch (name)
        {
            case "no_operation":
                return Movie.NoOperation();
            case "transition_succeed":
                return Transition.Succeed();
            case "movie_transition_succeed":
                return MovieTransition.Succeed();
        }
        if (name is "circle_edge" or "circle_octants")
        {
            return Edges(name, a, s);
        }
        var surfaces = new GraphicsSurfaces(0, 0);
        Load(surfaces, s);
        var canvases = new SurfaceCanvases(surfaces);
        var pages = new IndexedCanvas[Pages];
        for (var p = 0; p < Pages; p++)
        {
            pages[p] = new IndexedCanvas(Width, Height);
            Bytes(s, "page" + p).CopyTo(pages[p].Pixels, 0);
            canvases.Attach((ushort)p, pages[p]);
        }
        var video = new Video(surfaces, canvases, new SurfacePainter(surfaces, canvases));
        var state = s.ContainsKey("size") ? LoadState(s) : new TransitionState();
        var transition = new Transition(state, video, Reject<ILineTracer>());
        long returned = 0;
        switch (name)
        {
            case "copy_pixels":
                transition.CopyPixels(ReadShort(a, "surface"), ReadShort(a, "left"), ReadShort(a, "top"), ReadShort(a, "right"), ReadShort(a, "bottom"));
                break;
            case "copy_two":
                transition.CopyTwoRectangles(ReadShort(a, "source"), ReadShort(a, "destination"), Rect(a, "a_"), Rect(a, "b_"));
                break;
            case "copy_four":
                transition.CopyFourRectangles(ReadShort(a, "source"), ReadShort(a, "destination"), Rect(a, "a_"), Rect(a, "b_"), Rect(a, "c_"), Rect(a, "d_"));
                break;
            case "copy_area":
                new MovieTransition(new Movie(new MovieState(), Reject<IMovieHost>()), video, Reject<IMovieHost>())
                    .CopyArea(ReadShort(a, "source"), ReadShort(a, "destination"), ReadShort(a, "x"), ReadShort(a, "y"), ReadShort(a, "width"), ReadShort(a, "height"));
                break;
            case "row_band":
                returned = transition.CopyRowBand(Direction(a), ReadShort(a, "source"), ReadShort(a, "destination"), ReadShort(a, "position"), ReadShort(a, "last"));
                break;
            case "step_open_circle":
                transition.StepOpeningCircle();
                break;
            case "step_close_circle":
                transition.StepClosingCircle();
                break;
            case "step_open_ellipse":
                transition.StepOpeningEllipse();
                break;
            case "step_close_ellipse":
                transition.StepClosingEllipse();
                break;
            case "update_wipe":
                transition.UpdateWipeRectangle(Direction(a));
                break;
            case "exposed_corner":
                returned = transition.CopyExposedCorner(Direction(a), ReadShort(a, "source"), ReadShort(a, "destination"), Rect(a, "area_"), Rect(a, "old_"));
                break;
            case "exposed_bands":
                returned = transition.CopyExposedBands(Direction(a), ReadShort(a, "source"), ReadShort(a, "destination"), Rect(a, "area_"), Rect(a, "old_"));
                break;
            case "exposed_rows":
            case "exposed_spans":
            {
                var (edges, old) = (ReadTable(s, "edges"), ReadTable(s, "old"));
                returned = name == "exposed_rows"
                    ? transition.CopyExposedRows(ReadShort(a, "surface"), Direction(a), edges, old)
                    : transition.CopyExposedSpans(ReadShort(a, "surface"), Direction(a), edges, old);
                WriteTable(s, "edges", edges);
                WriteTable(s, "old", old);
                break;
            }
            case "copy_bands":
            {
                var (edges, old) = (ReadTable(s, "edges"), ReadTable(s, "old"));
                transition.CopyBands(Direction(a), ReadShort(a, "source"), ReadShort(a, "destination"), edges, old, checked((ushort)ReadNumber(a, "count")));
                WriteTable(s, "edges", edges);
                WriteTable(s, "old", old);
                break;
            }
            default:
                throw new NotSupportedException(key);
        }
        if (s.ContainsKey("size"))
        {
            StoreState(state, s);
        }
        Store(surfaces, s);
        for (var p = 0; p < Pages; p++)
        {
            PutNumbers(s, "page" + p, pages[p].Pixels.Select(b => (int)b));
        }
        return returned;
    }

    // the two edge builders work on the table alone (and, for the circle, the size and octant words)
    private static long Edges(string name, JsonObject a, JsonObject s)
    {
        var table = ReadTable(s, "edges");
        long returned;
        if (name == "circle_edge")
        {
            var state = new TransitionState { Size = ReadShort(s, "size"), OctantX = ReadShort(s, "octant_x"), OctantY = ReadShort(s, "octant_y") };
            returned = new Transition(state, Reject<ITransitionVideo>(), Reject<ILineTracer>()).BuildCircleEdge(table);
            s["octant_x"] = state.OctantX;
            s["octant_y"] = state.OctantY;
        }
        else
        {
            returned = new Transition(new TransitionState(), Reject<ITransitionVideo>(), Reject<ILineTracer>())
                .PlotCircleOctants(table, ReadShort(a, "x"), ReadShort(a, "y"));
        }
        WriteTable(s, "edges", table);
        return returned;
    }

    private static byte Direction(JsonObject a) => checked((byte)ReadNumber(a, "direction"));

    private static ScreenRect Rect(JsonObject a, string prefix) =>
        new(ReadShort(a, prefix + "left"), ReadShort(a, prefix + "top"), ReadShort(a, prefix + "right"), ReadShort(a, prefix + "bottom"));

    private static ScreenRect Rect(short[] words) => new(words[0], words[1], words[2], words[3]);

    private static int[] Words(ScreenRect r) => [r.Left, r.Top, r.Right, r.Bottom];

    internal static TransitionState LoadState(JsonObject s) => new()
    {
        Current = Rect(ReadWords(s, "current")),
        Previous = Rect(ReadWords(s, "previous")),
        OctantY = ReadShort(s, "octant_y"),
        OctantX = ReadShort(s, "octant_x"),
        ExtentY = ReadShort(s, "extent_y"),
        ExtentX = ReadShort(s, "extent_x"),
        Size = ReadShort(s, "size"),
        OpeningCircleSize = ReadShort(s, "open_circle_size"),
        OpeningCircleBox = Rect(ReadWords(s, "open_circle_box")),
        ClosingCircleSize = ReadShort(s, "close_circle_size"),
        ClosingCircleBox = Rect(ReadWords(s, "close_circle_box")),
        OpeningEllipseExtent = ReadShort(s, "open_ellipse_extent"),
        OpeningEllipseBox = Rect(ReadWords(s, "open_ellipse_box")),
        ClosingEllipseExtent = ReadShort(s, "close_ellipse_extent"),
        ClosingEllipseBox = Rect(ReadWords(s, "close_ellipse_box")),
    };

    internal static void StoreState(TransitionState state, JsonObject s)
    {
        PutNumbers(s, "current", Words(state.Current));
        PutNumbers(s, "previous", Words(state.Previous));
        s["octant_y"] = state.OctantY;
        s["octant_x"] = state.OctantX;
        s["extent_y"] = state.ExtentY;
        s["extent_x"] = state.ExtentX;
        s["size"] = state.Size;
        s["open_circle_size"] = state.OpeningCircleSize;
        PutNumbers(s, "open_circle_box", Words(state.OpeningCircleBox));
        s["close_circle_size"] = state.ClosingCircleSize;
        PutNumbers(s, "close_circle_box", Words(state.ClosingCircleBox));
        s["open_ellipse_extent"] = state.OpeningEllipseExtent;
        PutNumbers(s, "open_ellipse_box", Words(state.OpeningEllipseBox));
        s["close_ellipse_extent"] = state.ClosingEllipseExtent;
        PutNumbers(s, "close_ellipse_box", Words(state.ClosingEllipseBox));
    }

    // an edge table of the original: rows of two words, the left edge and then the right one
    internal static EdgeTable ReadTable(JsonObject s, string name)
    {
        var words = ReadWords(s, name);
        var table = new EdgeTable();
        for (var row = 0; row < words.Length / 2; row++)
        {
            table.SetLeft(row, words[2 * row]);
            table.SetRight(row, words[2 * row + 1]);
        }
        return table;
    }

    internal static void WriteTable(JsonObject s, string name, EdgeTable table)
    {
        var rows = s[name]!.AsArray().Count / 2;
        PutNumbers(s, name, Enumerable.Range(0, rows).SelectMany(row => new int[] { table.Left(row), table.Right(row) }));
    }

    // the seven columns of the table for every slot, through the product's own arrays (the table has no setter for the link, size and flag words)
    internal static void Load(GraphicsSurfaces surfaces, JsonObject s)
    {
        for (var c = 0; c < Columns.Length; c++)
        {
            var values = s["surface_" + Columns[c]]!.AsArray().Select(x => x!.GetValue<long>()).ToArray();
            var table = Table(surfaces, c);
            for (var h = 0; h < values.Length; h++)
            {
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

    internal static void Store(GraphicsSurfaces surfaces, JsonObject s)
    {
        for (var c = 0; c < Columns.Length; c++)
        {
            var table = Table(surfaces, c);
            var count = s["surface_" + Columns[c]]!.AsArray().Count;
            PutNumbers(s, "surface_" + Columns[c], Enumerable.Range(0, count).Select(h => Convert.ToInt32(table.GetValue(h))));
        }
    }

    private static Array Table(GraphicsSurfaces surfaces, int column) =>
        (Array)typeof(GraphicsSurfaces).GetField(Tables[column], BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(surfaces)!;

    internal static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();

    /// <summary>The surface routines the transitions call, as the SDL player gives them (SdlMovieVideo), over a stand-alone table and its canvases.</summary>
    internal sealed class Video(GraphicsSurfaces surfaces, SurfaceCanvases canvases, SurfacePainter painter) : ITransitionVideo
    {
        private const ushort NoSurface = 0xFFFF;

        public int CreateSurface(ScreenRect area)
        {
            var handle = surfaces.Create(area.Left, area.Top, area.Right, area.Bottom);
            return handle == NoSurface ? -1 : handle;
        }

        public int CreateSubSurface(int parent, ScreenRect area)
        {
            var handle = surfaces.CreateSub((ushort)parent, area.Left, area.Top, area.Right, area.Bottom);
            return handle == NoSurface ? -1 : handle;
        }

        public void SetSurfaceLeft(int surface, short value) => surfaces.SetLeft((ushort)surface, value);

        public void SetSurfaceRight(int surface, short value) => surfaces.SetRight((ushort)surface, value);

        public void SetSurfaceTop(int surface, short value) => surfaces.SetTop((ushort)surface, value);

        public void SetSurfaceBottom(int surface, short value) => surfaces.SetBottom((ushort)surface, value);

        public void CopySurface(int source, int destination) => canvases.Copy((short)source, (short)destination);

        public void ReleaseSurface(int surface) => surfaces.Release((short)surface);

        public int GetPixel(int surface, int x, int y) => painter.GetPixel((short)surface, (short)x, (short)y);

        public void PutPixel(int surface, int x, int y, int colour) => painter.PutPixel((short)surface, (short)x, (short)y, (ushort)colour);
    }
}
