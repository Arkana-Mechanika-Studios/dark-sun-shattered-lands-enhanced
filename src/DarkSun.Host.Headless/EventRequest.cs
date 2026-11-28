using DarkSun.Core.Scripting;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DarkSun.Host.Headless;

/// <summary>A request the host rejects without running anything (exit code 2, no response).</summary>
internal sealed class RequestRejectedException(string message) : Exception(message);

/// <summary>What an event of a lockstep request is; the request's "type" word is the lower-case name.</summary>
internal enum LockstepEventType
{
    /// <summary>A script entry of the GPL scripts.</summary>
    Gpl,

    /// <summary>A script entry of the MAS scripts.</summary>
    Mas,

    /// <summary>One frame of the game loop (a v2 request, and the playthrough's).</summary>
    Frame,

    /// <summary>A controlled original service (the playthrough's only).</summary>
    Service,
}

/// <summary>The request's words for the event types.</summary>
internal static class LockstepEventTypes
{
    /// <summary>The event type a request's "type" word names (the exact lower-case spelling), or null for any other word.</summary>
    public static LockstepEventType? Parse(string word) => word switch
    {
        "gpl" => LockstepEventType.Gpl,
        "mas" => LockstepEventType.Mas,
        "frame" => LockstepEventType.Frame,
        "service" => LockstepEventType.Service,
        _ => null,
    };
}

/// <summary>One event: a script entry to run, and the answers to its questions.</summary>
/// <param name="Type">gpl or mas, in a v2 request also frame</param>
/// <param name="Ticks">a v2 frame event's game-timer callbacks before its frame</param>
internal sealed record LockstepEvent(string Id, LockstepEventType Type, int Chunk, int Entry, EventInputs Inputs, uint Ticks = 0);

/// <summary>The answers to the script's questions, in order, per kind. A v2 request also gives, per answer, the frames to run while
/// its question is open (<see cref="FrameSchedule"/>); a v1 request has none (null) and its questions run no frames.</summary>
/// <param name="Acknowledgements">a v2 event's text acknowledgements (the value is always 1: the key press that dismisses a blocking
/// PrintText page); null when the event does not carry the key, an empty list when it carries it empty (the key's presence adds the
/// fifth answer counter to the event's timing)</param>
/// <param name="StringSlots">per string answer, the local string variable whose text the game itself holds as the answer (a v2 answer
/// <c>{"value": {"local_string": n}}</c>: a question whose answer is game text, such as the manual's word, is answered at run time from
/// the player's copy so no game text enters a plan or packet), or -1 for a literal answer; null when every answer is literal</param>
internal sealed record EventInputs(IReadOnlyList<int> Menu, IReadOnlyList<int> YesNo, IReadOnlyList<string> Strings, IReadOnlyList<int> Numbers,
    FrameSchedule? Schedule = null, IReadOnlyList<int>? Acknowledgements = null, IReadOnlyList<int>? StringSlots = null)
{
    public static readonly EventInputs None = new([], [], [], []);
}

/// <summary>Per kind and answer, the timer callbacks applied before each frame run while that answer's question is open (the answer's
/// <c>before_answer</c> list, one element per frame).</summary>
internal sealed record FrameSchedule(IReadOnlyList<uint[]> Menu, IReadOnlyList<uint[]> YesNo, IReadOnlyList<uint[]> Strings, IReadOnlyList<uint[]> Numbers,
    IReadOnlyList<uint[]>? Acknowledgements = null)
{
    public IReadOnlyList<uint[]> Of(string kind) => kind switch
    {
        "menu" => Menu,
        "yes_no" => YesNo,
        "strings" => Strings,
        "acknowledgements" => Acknowledgements ?? [],
        _ => Numbers,
    };
}

/// <summary>A v2 request's clock: the unsaved timing inputs set once after the load (the saved game time is not touched).</summary>
internal sealed record ClockSeed(uint Tick, bool TickPending, bool PaletteDue)
{
    public const string Mode = "manual-96hz";
}

/// <summary>A dsun.lockstep-events.v1 or v2 request (docs/LOCKSTEP_HOST.md), checked for shape. Hashes are checked against
/// files by <see cref="EventLockstep"/>, which has the files.</summary>
/// <param name="Clock">the v2 clock seed; null for a v1 request</param>
/// <param name="MapNeighbourhood">a v2 request's optional <c>map_neighbourhood</c>: the bytes past the live map's allocation that a native run read
/// (the line of sight from a point outside the grid); null when the request gives none</param>
internal sealed record EventRequest(
    string ExeSha256, string SavePath, string SaveSha256, int Bank, IReadOnlyDictionary<string, string> Archives, uint RandomState,
    IReadOnlyList<LockstepEvent> Events, ClockSeed? Clock = null, Core.World.MapNeighbourhood? MapNeighbourhood = null)
{
    public const string Schema = "dsun.lockstep-events.v1";
    public const string SchemaV2 = "dsun.lockstep-events.v2";

    private static readonly string[] InputKinds = ["menu", "yes_no", "strings", "numbers"];

    /// <summary>The v2 text acknowledgement input.</summary>
    public const string AcknowledgementKind = "acknowledgements";

    /// <summary>Whether this is a frame-scheduled (v2) request.</summary>
    public bool IsV2 => Clock is not null;

    public static EventRequest Parse(JsonObject request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var version2 = Text(request, "schema") == SchemaV2;
        if (!version2 && Text(request, "schema") != Schema)
        {
            throw new RequestRejectedException($"Expected a {Schema} or {SchemaV2} request.");
        }
        if (Text(request, "projection") != WorldStateProjection.Name)
        {
            throw new RequestRejectedException($"Only the projection {WorldStateProjection.Name} is supported.");
        }
        var save = request["save"] as JsonObject ?? throw new RequestRejectedException("The request has no save object.");
        var archives = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, hash) in request["archives"] as JsonObject ?? throw new RequestRejectedException("The request has no archives object."))
        {
            archives[name] = hash is JsonValue v && v.TryGetValue<string>(out var s) && s.Length == 64
                ? s.ToLowerInvariant() : throw new RequestRejectedException($"Archive {name} needs a sha256.");
        }
        var seen = new HashSet<string>();
        var events = new List<LockstepEvent>();
        foreach (var node in request["events"] as JsonArray ?? throw new RequestRejectedException("The request has no events array."))
        {
            var e = node as JsonObject ?? throw new RequestRejectedException("An event is not an object.");
            var id = Text(e, "id");
            if (id.Length == 0 || !seen.Add(id))
            {
                throw new RequestRejectedException($"Event id \"{id}\" is empty or repeated.");
            }
            var typeWord = Text(e, "type").ToLowerInvariant();
            var type = LockstepEventTypes.Parse(typeWord);
            if (version2 && type == LockstepEventType.Frame)
            {
                if (e["inputs"] is not null)
                {
                    throw new RequestRejectedException($"Event {id}: a frame event takes no inputs.");
                }
                // a frame event carries no inputs, but a script a frame fires may still ask: that is a v2 question with no answer
                events.Add(new LockstepEvent(id, LockstepEventType.Frame, 0, 0, new EventInputs([], [], [], [], new FrameSchedule([], [], [], [])), Ticks(e, "ticks", id)));
                continue;
            }
            if (type is not (LockstepEventType.Gpl or LockstepEventType.Mas))
            {
                throw new RequestRejectedException($"Event {id}: type \"{typeWord}\" is not gpl or mas{(version2 ? " or frame" : "")}.");
            }
            events.Add(new LockstepEvent(id, type.Value, Int(e, "chunk", id), Int(e, "entry", id),
                version2 ? ParseScheduledInputs(e["inputs"], id) : ParseInputs(e["inputs"], id)));
        }
        var state = Number(request, "random_state");
        if (state is < 0 or > uint.MaxValue)
        {
            throw new RequestRejectedException("random_state is not a 32-bit unsigned number.");
        }
        return new EventRequest(Text(request, "exe_sha256").ToLowerInvariant(), Text(save, "path"), Text(save, "sha256").ToLowerInvariant(),
            save["bank"] is null ? 0 : Int(save, "bank", "save"), archives, (uint)state, events, version2 ? ParseClock(request["clock"]) : null,
            request["map_neighbourhood"] is { } neighbourhood ? version2 ? ParseNeighbourhood(neighbourhood)
                : throw new RequestRejectedException("map_neighbourhood needs a v2 request.") : null);
    }

    /// <summary><c>{"pointer_offset": u16, "bytes": [{"offset": u16, "value": u8}, ...]}</c>: the map pointer's segment offset and known bytes by
    /// segment offset (docs/LOCKSTEP_HOST.md, "The map's neighbourhood").</summary>
    private static Core.World.MapNeighbourhood ParseNeighbourhood(JsonNode node)
    {
        var o = node as JsonObject ?? throw new RequestRejectedException("map_neighbourhood is not an object.");
        foreach (var key in o.Select(p => p.Key).Where(k => k is not ("pointer_offset" or "bytes")))
        {
            throw new RequestRejectedException($"Unknown map_neighbourhood field \"{key}\".");
        }
        var pointer = Number(o, "pointer_offset");
        var bytes = new Dictionary<ushort, byte>();
        foreach (var item in o["bytes"] as JsonArray ?? throw new RequestRejectedException("map_neighbourhood needs a bytes array."))
        {
            var b = item as JsonObject ?? throw new RequestRejectedException("A map_neighbourhood byte is not an object.");
            var (offset, value) = (Number(b, "offset"), Number(b, "value"));
            if (offset is < 0 or > ushort.MaxValue || value is < 0 or > byte.MaxValue || !bytes.TryAdd((ushort)offset, (byte)value))
            {
                throw new RequestRejectedException("A map_neighbourhood byte needs a new 16-bit offset and an 8-bit value.");
            }
        }
        return pointer is < 0 or > ushort.MaxValue ? throw new RequestRejectedException("map_neighbourhood pointer_offset is not a 16-bit offset.")
            : new Core.World.MapNeighbourhood((ushort)pointer, bytes);
    }

    private static ClockSeed ParseClock(JsonNode? node)
    {
        var clock = node as JsonObject ?? throw new RequestRejectedException("A v2 request needs a clock object.");
        if (Text(clock, "mode") != ClockSeed.Mode)
        {
            throw new RequestRejectedException($"Only the clock mode {ClockSeed.Mode} is supported.");
        }
        foreach (var key in clock.Select(p => p.Key).Where(k => k is not ("mode" or "initial_tick" or "initial_tick_pending" or "initial_palette_due")))
        {
            throw new RequestRejectedException($"Unknown clock field \"{key}\".");
        }
        return new ClockSeed(Ticks(clock, "initial_tick", "clock"), Flag(clock, "initial_tick_pending"), Flag(clock, "initial_palette_due"));
    }

    private static bool Flag(JsonObject o, string name) =>
        o[name] is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? v.GetValue<bool>()
            : throw new RequestRejectedException($"The request needs a boolean \"{name}\".");

    /// <summary>A whole number that fits an unsigned 32-bit tick count.</summary>
    internal static uint Ticks(JsonObject o, string name, string where) =>
        Whole(o[name]) is { } n && n is >= 0 and <= uint.MaxValue ? (uint)n
            : throw new RequestRejectedException($"{where}: \"{name}\" is not an unsigned 32-bit integer.");

    /// <summary>A v2 event's inputs: every answer an object <c>{"value": ..., "before_answer": [{"ticks": n}, ...]}</c> (the list
    /// explicit, empty for an immediate answer).</summary>
    internal static EventInputs ParseScheduledInputs(JsonNode? node, string id)
    {
        if (node is null)
        {
            return new EventInputs([], [], [], [], new FrameSchedule([], [], [], []));
        }
        var inputs = node as JsonObject ?? throw new RequestRejectedException($"Event {id}: inputs is not an object.");
        foreach (var kind in inputs.Select(p => p.Key).Where(k => !InputKinds.Contains(k) && k != AcknowledgementKind))
        {
            throw new RequestRejectedException($"Event {id}: unknown input kind \"{kind}\".");
        }

        List<(JsonNode Value, uint[] Ticks)> Answers(string kind)
        {
            var list = new List<(JsonNode, uint[])>();
            foreach (var item in Array(inputs, kind, id))
            {
                var answer = item as JsonObject ?? throw new RequestRejectedException($"Event {id}: a {kind} answer is not an object with a value and before_answer.");
                foreach (var key in answer.Select(p => p.Key).Where(k => k is not ("value" or "before_answer")))
                {
                    throw new RequestRejectedException($"Event {id}: a {kind} answer has the unknown field \"{key}\".");
                }
                var frames = answer["before_answer"] as JsonArray ?? throw new RequestRejectedException($"Event {id}: a {kind} answer needs an explicit before_answer array.");
                var ticks = frames.Select(f => f is JsonObject o && o.Count == 1 ? Ticks(o, "ticks", id)
                    : throw new RequestRejectedException($"Event {id}: a before_answer element is not {{\"ticks\": n}}.")).ToArray();
                list.Add((answer["value"] ?? throw new RequestRejectedException($"Event {id}: a {kind} answer needs a value."), ticks));
            }
            return list;
        }

        int Value(JsonNode v, string kind) => Whole(v) is { } n && n is >= int.MinValue and <= int.MaxValue ? (int)n
            : throw new RequestRejectedException($"Event {id}: {kind} holds a non-integer.");
        var (menu, yesNo, strings, numbers) = (Answers("menu"), Answers("yes_no"), Answers("strings"), Answers("numbers"));
        // the key's presence (even empty) is what adds the fifth counter; only the value 1 is a valid acknowledgement
        var acknowledgements = inputs.ContainsKey(AcknowledgementKind) ? Answers(AcknowledgementKind) : null;
        if (acknowledgements?.Any(a => Whole(a.Value) != 1) == true)
        {
            throw new RequestRejectedException($"Event {id}: an acknowledgement's value must be the integer 1.");
        }
        return new EventInputs([.. menu.Select(a => Value(a.Value, "menu"))], [.. yesNo.Select(a => Value(a.Value, "yes_no"))],
            [.. strings.Select(a => a.Value is JsonValue v && v.TryGetValue<string>(out var s) ? s : StringSlot(a.Value, id) >= 0 ? "" : throw new RequestRejectedException($"Event {id}: strings holds a non-string."))],
            [.. numbers.Select(a => Value(a.Value, "numbers"))],
            new FrameSchedule([.. menu.Select(a => a.Ticks)], [.. yesNo.Select(a => a.Ticks)], [.. strings.Select(a => a.Ticks)], [.. numbers.Select(a => a.Ticks)],
                acknowledgements?.Select(a => a.Ticks).ToArray()),
            acknowledgements?.Select(_ => 1).ToArray(), strings.Any(a => a.Value is JsonObject) ? [.. strings.Select(a => StringSlot(a.Value, id))] : null);
    }

    /// <summary>The local string variable a v2 string answer names (<c>{"local_string": n}</c>, n in 0..9), or -1 for a literal answer.</summary>
    private static int StringSlot(JsonNode value, string id)
    {
        if (value is not JsonObject o)
        {
            return -1;
        }
        return o.Count == 1 && Whole(o["local_string"]) is { } n and >= 0 and < ScriptVariables.StringCount ? (int)n
            : throw new RequestRejectedException($"Event {id}: a string answer object must be {{\"local_string\": n}} with n in 0..{ScriptVariables.StringCount - 1}.");
    }

    private static EventInputs ParseInputs(JsonNode? node, string id)
    {
        if (node is null)
        {
            return EventInputs.None;
        }
        var inputs = node as JsonObject ?? throw new RequestRejectedException($"Event {id}: inputs is not an object.");
        foreach (var kind in inputs.Select(p => p.Key).Where(k => !InputKinds.Contains(k)))
        {
            throw new RequestRejectedException($"Event {id}: unknown input kind \"{kind}\".");
        }
        return new EventInputs(Ints(inputs, "menu", id), Ints(inputs, "yes_no", id), Strings(inputs, id), Ints(inputs, "numbers", id));
    }

    private static List<int> Ints(JsonObject inputs, string kind, string id)
    {
        var list = new List<int>();
        foreach (var item in Array(inputs, kind, id))
        {
            list.Add(Whole(item) is { } n && n is >= int.MinValue and <= int.MaxValue ? (int)n : throw new RequestRejectedException($"Event {id}: {kind} holds a non-integer."));
        }
        return list;
    }

    private static List<string> Strings(JsonObject inputs, string id)
    {
        var list = new List<string>();
        foreach (var item in Array(inputs, "strings", id))
        {
            list.Add(item is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new RequestRejectedException($"Event {id}: strings holds a non-string."));
        }
        return list;
    }

    private static JsonArray Array(JsonObject inputs, string kind, string id) => inputs[kind] switch
    {
        null => [],
        JsonArray a => a,
        _ => throw new RequestRejectedException($"Event {id}: {kind} is not an array."),
    };

    internal static string Text(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new RequestRejectedException($"The request needs a text \"{name}\".");

    private static long Number(JsonObject o, string name) =>
        Whole(o[name]) ?? throw new RequestRejectedException($"The request needs a number \"{name}\".");

    internal static int Int(JsonObject o, string name, string where) =>
        Whole(o[name]) is { } n && n is >= int.MinValue and <= int.MaxValue ? (int)n
            : throw new RequestRejectedException($"{where}: \"{name}\" is not an integer.");

    /// <summary>A JSON number that is a whole number, however the node holds it.</summary>
    internal static long? Whole(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number
        && decimal.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)
        && d == decimal.Truncate(d) && d is >= long.MinValue and <= long.MaxValue ? (long)d : null;
}
