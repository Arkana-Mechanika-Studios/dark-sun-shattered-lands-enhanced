using System.Text.Json.Nodes;
using DarkSun.Core.Cinematics;
using DarkSun.Core.World;
using DarkSun.Presentation;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the transition-effect differential batch (contracts/differential/cine-v1-2, keys cine2_*): the fourteen effects of the
/// movie script, the two edge builders and the error hook. An effect case loads the surface table, the arena words, both screen pages, the transition
/// words, the script and the tick words into the product's own objects, runs the effect through a movie player whose host is the case's keyboard
/// ring and page flip, and writes everything back. The heap the original's tables come from is the garbage collector's here, so it is not loaded.
/// </summary>
// The cine2_* entries drive the original's effects sub_93D70 exe 0x8CE80 .. sub_95C60 exe 0x8ED70, the edge builders sub_960E6 exe 0x8F1F6 and
// sub_96348 exe 0x8F458, and the error hook sub_9936E exe 0x92A3E; tests: DifferentialCineTests
internal static class DifferentialCineEffects
{
    private const int Pages = 2;
    private const int Width = 320;
    private const int Height = 200;
    private static readonly ushort[] PageSegments = [0xA000, 0xA400];

    public static bool Supports(string key) => key.StartsWith("cine2_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var name = key["cine2_".Length..];
        if (name == "report_error")
        {
            return new Movie(new MovieState(), Reject<IMovieHost>()).ReportError(checked((uint)ReadNumber(a, "code")));
        }
        if (name is "iris_edge" or "slide_edge")
        {
            return Builder(name, a, s);
        }
        return Effect(name, s);
    }

    private static long Builder(string name, JsonObject a, JsonObject s)
    {
        var table = DifferentialCine.ReadTable(s, "edges");
        var state = DifferentialCine.LoadState(s);
        var transition = new Transition(state, Reject<ITransitionVideo>(), new Tracer());
        long returned = name == "iris_edge"
            ? transition.BuildIrisEdge(table)
            : transition.BuildSlideEdge(checked((byte)ReadNumber(a, "direction")), table);
        DifferentialCine.WriteTable(s, "edges", table);
        DifferentialCine.StoreState(state, s);
        return returned;
    }

    private static long Effect(string name, JsonObject s)
    {
        var surfaces = new GraphicsSurfaces(checked((ushort)ReadNumber(s, "arena_next")), checked((ushort)ReadNumber(s, "arena_limit")));
        DifferentialCine.Load(surfaces, s);
        var canvases = new SurfaceCanvases(surfaces);
        // handle 0 and handle 1 show the pages at the segments their base words hold (the flip's toggle decides the order)
        var bases = s["surface_base"]!.AsArray();
        var shown = new IndexedCanvas[Pages];
        for (var h = 0; h < Pages; h++)
        {
            var page = Array.IndexOf(PageSegments, checked((ushort)bases[h]!.GetValue<long>()));
            if (page < 0)
            {
                throw new InvalidDataException("a screen page outside the flip's two segments");
            }
            shown[h] = new IndexedCanvas(Width, Height);
            DifferentialCine.Bytes(s, "page" + page).CopyTo(shown[h].Pixels, 0);
            canvases.Attach((ushort)h, shown[h]);
        }
        var host = new Host(s, shown);
        var movieState = new MovieState
        {
            Script = s["script_words"]!.AsArray().Select(x => checked((ushort)x!.GetValue<long>())).ToArray(),
            ScriptLength = checked((uint)ReadNumber(s, "script_length")),
            ScriptPointer = checked((ushort)ReadNumber(s, "script_position")),
            Ticks = checked((ushort)ReadNumber(s, "ticks")),
            LastTick = checked((ushort)ReadNumber(s, "last_tick")),
            Late = ReadNumber(s, "late") != 0,
            StillLateTicks = checked((ushort)ReadNumber(s, "still_late")),
        };
        var movie = new Movie(movieState, host);
        var state = DifferentialCine.LoadState(s);
        var video = new DifferentialCine.Video(surfaces, canvases, new SurfacePainter(surfaces, canvases));
        var transition = new Transition(state, video, new Tracer(), movie);
        long returned = name switch
        {
            "circle_close" => transition.CircleClose(),
            "circle_open" => transition.CircleOpen(),
            "rectangle_close" => transition.RectangleClose(),
            "rectangle_open" => transition.RectangleOpen(),
            "ellipse_close" => transition.EllipseClose(),
            "ellipse_open" => transition.EllipseOpen(),
            "corner_slide" => transition.CornerSlide(),
            "horizontal_blinds" => transition.HorizontalBlinds(),
            "vertical_blinds" => transition.VerticalBlinds(),
            "corner_rectangle" => transition.CornerRectangle(),
            "row_wipe" => transition.RowWipe(),
            "column_wipe" => transition.ColumnWipe(),
            "rows_meet" => transition.RowsMeet(),
            "columns_meet" => transition.ColumnsMeet(),
            _ => throw new NotSupportedException(name),
        };
        DifferentialCine.StoreState(state, s);
        DifferentialCine.Store(surfaces, s);
        s["arena_next"] = surfaces.ArenaNext;
        s["ticks"] = movieState.Ticks;
        s["last_tick"] = movieState.LastTick;
        s["late"] = movieState.Late ? 1 : 0;
        s["still_late"] = movieState.StillLateTicks;
        host.Store(s);
        return returned;
    }

    /// <summary>
    /// The movie player's host over the case: the keyboard is the input driver's event ring as the case holds it, and the page flip trades the two
    /// pages and their base words as the graphics driver does (sub_1F014 with -1: the toggle word flips, handle 0 takes segment A000h when it is 0).
    /// </summary>
    // The fixture stands in for the original's event read sub_3FFAC exe 0x353AC (installed word DS:3CE6, capacity DS:3CDA, free count DS:3CDC, head DS:3CDE, ring DS:3CE2; four-byte
    // records of a code word and a length word) and the page flip sub_1F014 exe 0x14414
    private sealed class Host(JsonObject s, IndexedCanvas[] shown) : IMovieHost
    {
        private readonly ushort _installed = checked((ushort)ReadNumber(s, "queue_installed"));
        private readonly ushort _capacity = checked((ushort)ReadNumber(s, "queue_capacity"));
        private readonly byte[] _ring = DifferentialCine.Bytes(s, "ring");
        private ushort _free = checked((ushort)ReadNumber(s, "queue_free"));
        private ushort _head = checked((ushort)ReadNumber(s, "queue_head"));
        private ushort _status = checked((ushort)ReadNumber(s, "queue_status"));
        private ushort _toggle = checked((ushort)ReadNumber(s, "page_toggle"));

        public int NextInputEvent()
        {
            if (_installed != 1)
            {
                _status = 0x0D;
                return -1;
            }
            if (_free == _capacity)
            {
                return 0;
            }
            var code = (ushort)(Byte(0) | Byte(1) << 8);
            var length = (ushort)(Byte(2) | Byte(3) << 8);
            _free += length;
            var head = (ushort)(_head + length);
            if ((short)head >= (short)_capacity)
            {
                head -= _capacity;
            }
            _head = head;
            return (short)code;
        }

        private byte Byte(int offset)
        {
            var at = (ushort)(_head + offset);
            if ((short)at >= (short)_capacity)
            {
                at -= _capacity;
            }
            return _ring[at];
        }

        public void FlipPages()
        {
            _toggle ^= 1;
            var pixels = shown[0].Pixels.ToArray();
            shown[1].Pixels.CopyTo(shown[0].Pixels, 0);
            pixels.CopyTo(shown[1].Pixels, 0);
        }

        public void Store(JsonObject s)
        {
            s["queue_free"] = _free;
            s["queue_head"] = _head;
            s["queue_status"] = _status;
            s["page_toggle"] = _toggle;
            // the toggle decides which segment each handle points at; each page's bytes are what its handle shows
            var segments = _toggle == 0 ? PageSegments : [PageSegments[1], PageSegments[0]];
            var bases = s["surface_base"]!.AsArray();
            for (var h = 0; h < Pages; h++)
            {
                bases[h] = segments[h];
                PutNumbers(s, "page" + Array.IndexOf(PageSegments, segments[h]), shown[h].Pixels.Select(b => (int)b));
            }
        }

        public bool InstallInputQueue() => throw Unused();

        public ushort RegisterTimer() => throw Unused();

        public void SetTimerFrequency(ushort handle, int hertz) => throw Unused();

        public void StartTimer(ushort handle) => throw Unused();

        public bool ReadStream(uint resource, uint start, Span<byte> destination) => throw Unused();

        public byte[]? ReadPalette(int id) => throw Unused();

        public void WritePalette(byte[] colours, int first, int count) => throw Unused();

        public void DrawBitmap(int surface, int x, int y, int flags, byte[] bitmap, int frame) => throw Unused();

        public void PumpColorCycle() => throw Unused();

        public void RemoveInputQueue() => throw Unused();

        public void StopTimer(ushort handle) => throw Unused();

        public void ReleaseTimer(ushort handle) => throw Unused();

        public byte[]? ReadScript(uint resource) => throw Unused();

        public byte[]? ReadStill(int id) => throw Unused();

        public (byte Red, byte Green, byte Blue) ReadPaletteEntry(int index) => throw Unused();

        public void WritePaletteEntry(int index, byte red, byte green, byte blue) => throw Unused();

        public void StartColorCycle(int slot, int first, int count, int rate) => throw Unused();

        public void EnableColorCycle(int slot) => throw Unused();

        public void DisableColorCycle(int slot) => throw Unused();

        public void StopColorCycles() => throw Unused();

        public void FadeSequence(int milliseconds, int mode) => throw Unused();

        public void AwaitTimer() => throw Unused();

        public void FillSurface(int surface, int colour) => throw Unused();

        private static NotSupportedException Unused() => new("the transition effects do not call this host routine");
    }

    /// <summary>The line generator as the SDL player gives it to the effects (SdlLineTracer): the points of a line in a buffer of a given size.</summary>
    // The product's LinePoints, which ports sub_18B92 exe 0xDF92 and sub_18AFE exe 0xDEFE
    private sealed class Tracer : ILineTracer
    {
        private readonly LinePoints _line = new();

        public IReadOnlyList<(short X, short Y)>? Trace(int x1, int y1, int x2, int y2, int capacityBytes)
        {
            var length = (short)capacityBytes;
            var buffer = new ushort[Math.Max(2, (ushort)length / 2 + 2)];
            _line.SetBuffer(buffer, length);
            _line.Generate(x1, y1, x2, y2);
            if (buffer[0] == LinePoints.Sentinel)
            {
                return null;
            }
            var steps = Math.Min(Math.Max(Distance(x2, x1), Distance(y2, y1)), buffer.Length / 2);
            var points = new (short X, short Y)[steps];
            for (var step = 0; step < steps; step++)
            {
                points[step] = ((short)buffer[2 * step], (short)buffer[2 * step + 1]);
            }
            return points;
        }

        private static int Distance(int a, int b)
        {
            var difference = (ushort)(a - b);
            return (difference & 0x8000) == 0 ? difference : (ushort)-difference;
        }
    }
}
