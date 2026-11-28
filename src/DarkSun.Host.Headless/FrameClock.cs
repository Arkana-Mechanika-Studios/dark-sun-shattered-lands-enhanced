using System.Text.Json.Nodes;
using DarkSun.Core.World;

namespace DarkSun.Host.Headless;

/// <summary>
/// The v2 manual clock (docs/LOCKSTEP_HOST.md, "Frame-scheduled v2"): nothing ticks by itself. A frame is the given number
/// of timer callbacks (<see cref="WorldUpdate.Tick"/>, the original's exe 0x25D18) followed by one execution of the idle callback
/// (<see cref="WorldUpdate.Frame"/>, exe 0x1CA61); the clock stays fixed while the frame runs. The frames of one event are traced.
/// </summary>
internal sealed class FrameClock(WorldUpdate update, GameWorld world)
{
    private readonly JsonArray _trace = [];
    private readonly Dictionary<string, int> _ordinals = [];

    public WorldUpdate Update => update;

    /// <summary>The idle callback a frame runs after its ticks; none: the world's own (<see cref="WorldUpdate.Frame"/>). A host with a main loop of its own gives that loop's
    /// iteration (the SDL window's: the colour-cycle step, the frame, the interface's idle pass).</summary>
    public Action? Frame { get; set; }

    /// <summary>The engine clock (the uint32 at DGROUP:11D6).</summary>
    public uint Tick => world.Engine.Animations.Clock;

    public int Scheduled { get; private set; }
    public int Completed { get; private set; }

    /// <summary>The frames this event has started (the one running included): a wait's frame number.</summary>
    public int Started { get; private set; }

    /// <summary>The frame being run: the question kind (or "event"), its index among that kind's questions, the frame's ordinal there.</summary>
    public (string Kind, int Index, int Ordinal)? Current { get; private set; }

    public JsonArray Trace => _trace;

    /// <summary>Starts an event: no frames scheduled or run, an empty trace.</summary>
    public void Begin()
    {
        (Scheduled, Completed, Started, Current) = (0, 0, 0, null);
        _trace.Clear();
        _ordinals.Clear();
    }

    /// <summary>Counts frames a question has scheduled when it opens.</summary>
    public void Schedule(int frames) => Scheduled += frames;

    /// <summary>Applies the ticks, runs one frame and traces it.</summary>
    public void Run(string kind, int index, uint ticks)
    {
        var key = $"{kind} {index}";
        _ordinals[key] = _ordinals.GetValueOrDefault(key) + 1;
        Current = (kind, index, _ordinals[key]);
        Started++;
        var before = Tick;
        for (uint i = 0; i < ticks; i++)
        {
            update.Tick();
        }
        var completed = false;
        try
        {
            (Frame ?? update.Frame)();
            completed = true;
            Completed++;
        }
        finally
        {
            // a frame that stops (a script it fired is unsupported) is traced too, as not completed
            _trace.Add(new JsonObject
            {
                ["kind"] = kind,
                ["index"] = index,
                ["ordinal"] = _ordinals[key],
                ["ticks"] = ticks,
                ["before_tick"] = before,
                ["after_tick"] = Tick,
                ["completed"] = completed ? 1 : 0,
            });
            Current = null;
        }
    }

    /// <summary>The timing the response reports for an event that began with these values.</summary>
    public JsonObject Timing(uint startTick, bool startPending, bool startPalette, IReadOnlyDictionary<string, int> consumed) => new()
    {
        ["start_tick"] = startTick,
        ["end_tick"] = Tick,
        ["start_tick_pending"] = startPending ? 1 : 0,
        ["end_tick_pending"] = update.TickPending ? 1 : 0,
        ["start_palette_due"] = startPalette ? 1 : 0,
        ["end_palette_due"] = update.PaletteDue ? 1 : 0,
        ["scheduled_frames"] = Scheduled,
        ["completed_frames"] = Completed,
        ["answers"] = Answers(consumed),
        ["frames"] = _trace.DeepClone(),
    };

    /// <summary>The answer counts: the four kinds, and the acknowledgements count only when the event supplied that input key.</summary>
    public static JsonObject Answers(IReadOnlyDictionary<string, int> consumed)
    {
        var counts = new JsonObject
        {
            ["menu"] = consumed["menu"],
            ["yes_no"] = consumed["yes_no"],
            ["strings"] = consumed["strings"],
            ["numbers"] = consumed["numbers"],
        };
        if (consumed.TryGetValue(EventRequest.AcknowledgementKind, out var acknowledgements))
        {
            counts[EventRequest.AcknowledgementKind] = acknowledgements;
        }
        return counts;
    }
}
