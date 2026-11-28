using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// A cinematic player on fake machinery for the tests of the script operations: the host (keyboard, timer, palette, resources), the video (surfaces
/// and pixels) and the line generator, all writing one shared log so the order of their calls can be asserted. Time passes in the host's poll: the
/// tick counter moves by <see cref="TicksPerPoll"/> at every keyboard poll.
/// </summary>
internal sealed class CinemaKit
{
    public MovieState State { get; } = new();

    public TransitionState TransitionState { get; } = new();

    public List<string> Log { get; } = [];

    public KitHost Host { get; }

    public KitVideo Video { get; }

    public KitTracer Tracer { get; } = new();

    public Movie Movie { get; }

    public Transition Transition { get; }

    public MovieTransition MovieTransition { get; }

    public MovieScene Scene { get; }

    public CinemaKit()
    {
        Host = new KitHost(this);
        Video = new KitVideo(this);
        Movie = new Movie(State, Host);
        Transition = new Transition(TransitionState, Video, Tracer, Movie);
        MovieTransition = new MovieTransition(Movie, Video, Host);
        Scene = new MovieScene(Movie, Video, Host);
    }

    /// <summary>Gives the player a script of words and puts the script position at word 0 (the length is the size in bytes).</summary>
    public CinemaKit WithScript(params int[] words)
    {
        State.Script = words.Select(w => (ushort)w).ToArray();
        State.ScriptLength = (uint)(words.Length * 2);
        State.ScriptPointer = 0;
        return this;
    }

    /// <summary>The log lines from a position on, then forgotten (so a test can assert only what one call did).</summary>
    public List<string> Take()
    {
        var lines = Log.ToList();
        Log.Clear();
        return lines;
    }

    public int Count(string prefix) => Log.Count(l => l.StartsWith(prefix, StringComparison.Ordinal));

    internal sealed class KitHost(CinemaKit kit) : IMovieHost
    {
        public Queue<int> Events { get; } = new();
        public int TicksPerPoll { get; set; } = 1;
        public int Polls { get; private set; }
        public int StopAfterPolls { get; set; } = -1;
        public bool InstallResult { get; set; } = true;
        public ushort TimerResult { get; set; } = 3;
        public Dictionary<int, byte[]> Palettes { get; } = [];
        public Dictionary<int, byte[]> Stills { get; } = [];
        public Dictionary<uint, byte[]> Scripts { get; } = [];
        public (byte, byte, byte)[] Dac { get; } = new (byte, byte, byte)[256];
        public List<(int Index, byte R, byte G, byte B)> DacWrites { get; } = [];
        public int Awaited { get; set; }

        public bool InstallInputQueue()
        {
            kit.Log.Add("queue");
            return InstallResult;
        }

        public int NextInputEvent()
        {
            Polls++;
            kit.State.Ticks += (ushort)TicksPerPoll;
            if (StopAfterPolls >= 0 && Polls > StopAfterPolls)
            {
                return 1;
            }
            return Events.Count > 0 ? Events.Dequeue() : 0;
        }

        public ushort RegisterTimer()
        {
            kit.Log.Add("register");
            return TimerResult;
        }

        public void SetTimerFrequency(ushort handle, int hertz) => kit.Log.Add($"frequency {handle} {hertz}");

        public void StartTimer(ushort handle) => kit.Log.Add($"start {handle}");

        public bool ReadStream(uint resource, uint start, Span<byte> destination) => false;

        public byte[]? ReadPalette(int id) => Palettes.GetValueOrDefault(id);

        public void WritePalette(byte[] colours, int first, int count) => kit.Log.Add($"palette {colours.Length} {first} {count}");

        public void DrawBitmap(int surface, int x, int y, int flags, byte[] bitmap, int frame) =>
            kit.Log.Add($"draw {surface} {x},{y} flags {flags} bitmap {bitmap[0]} frame {frame}");

        public void PumpColorCycle() => kit.Log.Add("pump");

        public void FlipPages() => kit.Log.Add("flip");

        public void RemoveInputQueue() => kit.Log.Add("remove queue");

        public void StopTimer(ushort handle) => kit.Log.Add($"stop {handle}");

        public void ReleaseTimer(ushort handle) => kit.Log.Add($"release timer {handle}");

        public byte[]? ReadScript(uint resource) => Scripts.GetValueOrDefault(resource);

        public byte[]? ReadStill(int id)
        {
            kit.Log.Add($"read still {id}");
            return Stills.GetValueOrDefault(id);
        }

        public (byte Red, byte Green, byte Blue) ReadPaletteEntry(int index) => Dac[index];

        public void WritePaletteEntry(int index, byte red, byte green, byte blue)
        {
            DacWrites.Add((index, red, green, blue));
            Dac[index] = (red, green, blue);
        }

        public void StartColorCycle(int slot, int first, int count, int rate) => kit.Log.Add($"cycle {slot} {first} {count} {rate}");

        public void EnableColorCycle(int slot) => kit.Log.Add($"enable cycle {slot}");

        public void DisableColorCycle(int slot) => kit.Log.Add($"disable cycle {slot}");

        public void StopColorCycles() => kit.Log.Add("stop cycles");

        public void FadeSequence(int milliseconds, int mode) => kit.Log.Add($"fade {milliseconds} {mode}");

        public void AwaitTimer()
        {
            Awaited++;
            kit.State.Ticks += (ushort)TicksPerPoll;
        }

        public void FillSurface(int surface, int colour) => kit.Log.Add($"fill {surface} {colour}");
    }

    internal sealed class KitVideo(CinemaKit kit) : ITransitionVideo
    {
        private int _next = 2;
        public Dictionary<int, string> Surfaces { get; } = [];
        public Func<int, bool> FailCreate { get; set; } = _ => false;
        public Func<int, bool> FailSub { get; set; } = _ => false;
        public int Creates { get; private set; }
        public int Subs { get; private set; }
        public Dictionary<(int Surface, int X, int Y), int> Pixels { get; } = [];
        public List<(int Surface, int X, int Y, int Colour)> Puts { get; } = [];
        public bool RecordPuts { get; set; }
        public int PutCount { get; private set; }
        public int MinPutX { get; private set; } = int.MaxValue;

        public int CreateSurface(ScreenRect area)
        {
            Creates++;
            if (FailCreate(Creates))
            {
                kit.Log.Add($"create {Text(area)} -> -1");
                return -1;
            }
            var handle = _next++;
            Surfaces[handle] = "own";
            kit.Log.Add($"create {Text(area)} -> {handle}");
            return handle;
        }

        public int CreateSubSurface(int parent, ScreenRect area)
        {
            Subs++;
            if (FailSub(Subs))
            {
                kit.Log.Add($"sub {parent} {Text(area)} -> -1");
                return -1;
            }
            var handle = _next++;
            Surfaces[handle] = "sub";
            kit.Log.Add($"sub {parent} {Text(area)} -> {handle}");
            return handle;
        }

        public void CopySurface(int source, int destination) => kit.Log.Add($"copy {source} {destination}");

        public void ReleaseSurface(int surface) => kit.Log.Add($"release {surface}");

        public int GetPixel(int surface, int x, int y) => Pixels.GetValueOrDefault((surface, x, y), x * 1000 + y);

        public void PutPixel(int surface, int x, int y, int colour)
        {
            PutCount++;
            MinPutX = Math.Min(MinPutX, x);
            if (RecordPuts)
            {
                Puts.Add((surface, x, y, colour));
            }
        }

        public void SetSurfaceLeft(int surface, short value) => kit.Log.Add($"left {surface} {value}");

        public void SetSurfaceRight(int surface, short value) => kit.Log.Add($"right {surface} {value}");

        public void SetSurfaceTop(int surface, short value) => kit.Log.Add($"top {surface} {value}");

        public void SetSurfaceBottom(int surface, short value) => kit.Log.Add($"bottom {surface} {value}");

        internal static string Text(ScreenRect r) => $"{r.Left},{r.Top},{r.Right},{r.Bottom}";
    }

    /// <summary>A line generator that walks the integer line between two points (both ends included).</summary>
    internal sealed class KitTracer : ILineTracer
    {
        public List<(int X1, int Y1, int X2, int Y2, int Capacity)> Requests { get; } = [];

        public IReadOnlyList<(short X, short Y)>? Trace(int x1, int y1, int x2, int y2, int capacityBytes)
        {
            Requests.Add((x1, y1, x2, y2, capacityBytes));
            var points = new List<(short, short)>();
            var steps = Math.Max(Math.Abs(x2 - x1), Math.Abs(y2 - y1));
            for (var i = 0; i <= steps; i++)
            {
                var x = steps == 0 ? x1 : x1 + (int)Math.Round((x2 - x1) * (double)i / steps);
                var y = steps == 0 ? y1 : y1 + (int)Math.Round((y2 - y1) * (double)i / steps);
                points.Add(((short)x, (short)y));
            }
            return points;
        }
    }
}
