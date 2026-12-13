using System.Text.Json.Nodes;

namespace DarkSun.Host.Headless.Playthrough;

/// <summary>One realized playthrough event: a script entry, a frame or a controlled original service, with the answers its questions take.</summary>
/// <param name="Type">gpl, mas, frame or service</param>
/// <param name="Service">the service name of a service event (<see cref="PlaythroughRequest.ServiceTable"/>)</param>
/// <param name="UiResponses">the native picker answers a recorded-session service takes (dsun.cr12-modal-controls.v1): the picker kind ("spell" or "power") and the control id it clicks, in order</param>
/// <param name="FreeMemory">the free memory the button menu's popup opener asks for during the event (cr16_free_memory: the answer of sub_115E5 exe 0x69E5 that the recorder sets inside
/// sub_5F6F0 exe 0x54DB0, the recorder (not published) FREE_MEMORY), or null for the host's own (plenty)</param>
internal sealed record PlaythroughEvent(string Id, LockstepEventType Type, int Chunk, int Entry, EventInputs Inputs, uint Ticks, string? Service, int[] Arguments,
    IReadOnlyList<(string Picker, int Control)>? UiResponses = null, int? EventTileActor = null, int[]? EventTile = null, uint? FreeMemory = null);

/// <summary>
/// A dsun.lockstep-playthrough-replay.v1 request: the nested empty v2 start (save,
/// archives, random state, manual clock) and the realized event list. The request's per-event wait deliveries are the original's
/// observations: the host produces its own from its own yields and never reads them.
/// </summary>
/// <param name="BootstrapClock">the opt-in bootstrap profile the recording was made with (null for none): the response acknowledges it</param>
/// <param name="ProjectionExtensions">the projection extensions the request requires (the response declares the same list)</param>
/// <param name="ServiceExtension">the regional service vocabulary the request uses (null for none)</param>
internal sealed record PlaythroughRequest(EventRequest Start, string ObservationSha256, string ScriptSha256, IReadOnlyList<PlaythroughEvent> Events,
    string? BootstrapClock = null, IReadOnlyList<string>? ProjectionExtensions = null, string? ServiceExtension = null)
{
    public const string Schema = "dsun.lockstep-playthrough-replay.v1";
    public const string ClockExtension = "source-bound-native-waits.v1";

    /// <summary>The original's timer suspended at the numbered-save wrapper's entry (0x39747), the loader and scene construction then running
    /// normally: the load keeps the save's game time. The host's load has no running
    /// pre-manual timer, so the profile asks nothing more of it; it is acknowledged, not ignored.</summary>
    public const string FrozenLoadClock = "native-timer-suspended-before-numbered-save.v1";

    /// <summary>characters[].experience and highest_experience: the GPLX fields 41 and 42, i32 at offsets 0 and 4.</summary>
    public const string ExperienceExtension = "party-character-experience.v1";

    public const string RegionalServicesExtension = "regional-native-services.v1";

    /// <summary>the recorded sessions' interface services: clicks on controls of the open windows, the options, spell, roster, details and container screens.</summary>
    public const string Cr12ServicesExtension = "cr12-native-interface-services.v1";

    /// <summary>characters' spell, psionic and sphere bytes, the window flags and the picker, options, roster and targeting words (the recorder (not published) project).</summary>
    public const string Cr12InterfacesExtension = "dsun.cr12-party-interfaces.v1";

    /// <summary>The fixed service vocabulary: each service's original file offset and argument count (the maintainers' notes (not published);
    /// the regional services of the maintainers' notes (not published) need <see cref="RegionalServicesExtension"/>). A request that carries service_definitions must
    /// give these offsets and counts exactly: the names are a vocabulary, never DOS addresses.</summary>
    public static readonly IReadOnlyDictionary<string, (int Offset, int Words)> ServiceTable = new Dictionary<string, (int, int)>
    {
        ["rest"] = (0x8066D, 2),
        ["inventory_open"] = (0x6C1AB, 2),
        ["inventory_rebuild"] = (0x6D80B, 1),
        ["inventory_pickup"] = (0x6EADA, 1),
        ["inventory_place"] = (0x6EB9B, 1),
        ["inventory_close"] = (0x6C5C0, 0),
        ["party_tport"] = (0x6AC07, 3),
        ["order"] = (0x1F86A, 4),
        // the regional services (service_extension regional-native-services.v1)
        ["automap_open"] = (0x7E204, 0),
        ["automap_close"] = (0x7E412, 0),
        ["statistics_open"] = (0x8A492, 5),
        ["statistics_close"] = (0x8A75B, 0),
        ["award_experience"] = (0x6B817, 2),
        ["level_check"] = (0x87AF6, 1),
        ["target_begin"] = (0x84471, 5),
        ["cast_power"] = (0x772A5, 10),
        ["save_selector"] = (0x74316, 0),
        ["load_selector"] = (0x74300, 0),
        ["save_dialog_callback"] = (0x748CA, 12),
        ["trade_give_member"] = (0x73C40, 1),
        ["trade_open_inventory"] = (0x73B80, 1),
        ["inventory_exchange"] = (0x6ECFC, 1),
        ["encounter_select"] = (0x80BE4, 2),
        ["secondary_select"] = (0x839A2, 1),
        ["world_request"] = (0x7FF30, 6),
        ["target_cancel"] = (0x844E5, 0),
        ["combat_command_at"] = (0x1DB1F, 2),
        // The recorded sessions' interface services (service_extension cr12-native-interface-services.v1)
        ["ui_click"] = (0x3525A, 1),
        ["ui_right_click"] = (0x3525A, 1),
        ["world_click"] = (0x3525A, 2),
        // Recorded-session playthrough: a right click in the world (the mouse producer's masks 1, 8, 16), the input mode's step (walk, attack, look...)
        ["world_right_click"] = (0x3525A, 2),
        // Recorded-session screen stages (the recorder (not published) SCREENS): a BIOS key word appended to the input queue as the keyboard producer does (exe 0x3525A), then polled and dispatched
        ["ui_key"] = (0x3525A, 1),
        ["options_open"] = (0x7F3D0, 0),
        ["spell_open"] = (0x88015, 1),
        ["target_preview"] = (0x8404B, 3),
        ["statistics_auto"] = (0x8A492, 1),
        ["roster_remove"] = (0x5487C, 1),
        ["roster_open"] = (0x53CB7, 1),
        ["roster_message"] = (0x53F58, 12),
        ["details_open"] = (0x8AEE0, 4),
        ["details_message"] = (0x8B2B0, 12),
        ["details_close"] = (0x8B236, 0),
        ["six_cell_open"] = (0x5AFDC, 1),
        ["six_cell_close"] = (0x5BBBD, 0),
        // The recorded sessions' controlled entries (the recorder (not published) ENTRY / SERVICES; the region entry is party_tport above, the fight entry is the gpl event of the recorded GPL context)
        ["cr15_scene"] = (0x91D10, 2),   // Movie.Run: a 32-bit scene / resource id, low word then high word
        ["cr15_music"] = (0x1FB12, 1),   // the Music opcode service: a signed 16-bit sequence-bank id
        ["cr16_sound"] = (0x37011, 3),   // SoundEngine.Play (sub_41C11): the sound id as a byte in a 16-bit cell, the volume word, the pan word
        ["cr16_regeneration"] = (0x227E5, 0),   // the passive regeneration sub_2D3E5, which _main calls after the idle pump on every pass (PassiveRegeneration.Tick)
        // The recorded sessions' window stages (the recorder (not published) WINDOWS): the routine that opens each window in play
        ["cr16_window_bar"] = (0x61AF7, 0),           // sub_6B757: the command bar (WIND 10500)
        ["cr16_window_action"] = (0x5ECD0, 3),        // sub_68C10: the object action menu (object handle, x, y; WIND 15500 item, 3020 creature)
        ["cr16_window_description"] = (0x8C5F6, 1),   // sub_936D6: the description window (the counter; WIND 15503)
        ["cr16_window_quick_spells"] = (0x5567C, 1),  // sub_5FFBC: the quick-spell window of a party slot (WIND 14002), run until its close control (ui_responses "window")
        ["cr16_window_class"] = (0x866C7, 1),         // sub_8DE77: the class selection window of a party slot (WIND 17502), run until its close control
    };

    private static readonly string[] BaseServices = ["rest", "inventory_open", "inventory_rebuild", "inventory_pickup", "inventory_place", "inventory_close", "party_tport", "order"];

    public static PlaythroughRequest Parse(JsonObject request)
    {
        if (EventRequest.Text(request, "schema") != Schema)
        {
            throw new RequestRejectedException($"Expected a {Schema} request.");
        }
        if (EventRequest.Text(request, "projection") != PlaythroughProjection.Name)
        {
            throw new RequestRejectedException($"Only the projection {PlaythroughProjection.Name} is supported.");
        }
        if (EventRequest.Text(request, "clock_extension") != ClockExtension)
        {
            throw new RequestRejectedException($"Only the clock extension {ClockExtension} is supported.");
        }
        var startNode = request["start"] as JsonObject ?? throw new RequestRejectedException("The request has no start object.");
        var start = EventRequest.Parse(startNode);
        if (!start.IsV2 || start.Events.Count != 0)
        {
            throw new RequestRejectedException("The start must be an empty v2 request.");
        }
        var regional = request["service_extension"] is not null;
        var serviceName = regional ? EventRequest.Text(request, "service_extension") : null;
        if (regional)
        {
            if (serviceName is not (RegionalServicesExtension or Cr12ServicesExtension))
            {
                throw new RequestRejectedException($"Only the service extensions {RegionalServicesExtension} and {Cr12ServicesExtension} are supported.");
            }
            var definitions = request["service_definitions"] as JsonObject ?? throw new RequestRejectedException("The service extension needs its service_definitions.");
            foreach (var (name, definition) in definitions)
            {
                if (!ServiceTable.TryGetValue(name, out var known) || definition is not JsonObject row
                    || EventRequest.Whole(row["file_offset"]) != known.Offset || EventRequest.Whole(row["argument_words"]) != known.Words)
                {
                    throw new RequestRejectedException($"Service definition \"{name}\" is not the host's (file offset and argument words).");
                }
            }
        }
        var seen = new HashSet<string>();
        var events = new List<PlaythroughEvent>();
        foreach (var node in request["events"] as JsonArray ?? throw new RequestRejectedException("The request has no events array."))
        {
            var row = node as JsonObject ?? throw new RequestRejectedException("An event row is not an object.");
            var e = row["event"] as JsonObject ?? throw new RequestRejectedException("An event row has no event object.");
            var id = EventRequest.Text(e, "id");
            if (id.Length == 0 || !seen.Add(id))
            {
                throw new RequestRejectedException($"Event id \"{id}\" is empty or repeated.");
            }
            var typeWord = EventRequest.Text(e, "type");
            var type = LockstepEventTypes.Parse(typeWord);
            // the playthrough's frames carry inputs: a script fired by a scheduled frame may ask (acknowledgements, yes/no)
            var inputs = EventRequest.ParseScheduledInputs(e["inputs"], id);
            switch (type)
            {
                case LockstepEventType.Gpl or LockstepEventType.Mas:
                    // a controlled Fight entry: the native run binds event_tile through BindEventTile (exe 0x1F6F6) with one signed16 actor
                    // selector before the Fight instruction; both fields are needed together, or neither
                    int? tileActor = null;
                    int[]? tile = null;
                    if (e["native_event_tile_actor"] is not null || e["event_tile"] is not null)
                    {
                        tileActor = EventRequest.Whole(e["native_event_tile_actor"]) is { } selector && selector is >= short.MinValue and <= short.MaxValue
                            ? (int)selector : throw new RequestRejectedException($"Event {id}: native_event_tile_actor is missing or not a signed 16-bit integer.");
                        tile = e["event_tile"] is JsonArray pair && pair.Count == 2 && EventRequest.Whole(pair[0]) is { } tx && EventRequest.Whole(pair[1]) is { } ty
                            && tx is >= short.MinValue and <= short.MaxValue && ty is >= short.MinValue and <= short.MaxValue
                            ? [(int)tx, (int)ty] : throw new RequestRejectedException($"Event {id}: event_tile is missing or not two 16-bit integers.");
                    }
                    events.Add(new PlaythroughEvent(id, type.Value, EventRequest.Int(e, "chunk", id), EventRequest.Int(e, "entry", id), inputs, 0, null, [], null, tileActor, tile));
                    break;
                case LockstepEventType.Frame:
                    events.Add(new PlaythroughEvent(id, LockstepEventType.Frame, 0, 0, inputs, EventRequest.Ticks(e, "ticks", id), null, []));
                    break;
                case LockstepEventType.Service:
                    var name = EventRequest.Text(e, "service");
                    if (!ServiceTable.TryGetValue(name, out var service) || (!BaseServices.Contains(name) && !regional))
                    {
                        throw new RequestRejectedException($"Event {id}: unknown service \"{name}\".");
                    }
                    var arity = service.Words;
                    var arguments = (e["arguments"] as JsonArray ?? throw new RequestRejectedException($"Event {id}: a service needs an arguments array."))
                        .Select(a => EventRequest.Whole(a) is { } n && n is >= short.MinValue and <= ushort.MaxValue ? (int)n
                            : throw new RequestRejectedException($"Event {id}: a service argument is not a 16-bit integer.")).ToArray();
                    if (arguments.Length != arity)
                    {
                        throw new RequestRejectedException($"Event {id}: {name} takes {arity} argument(s).");
                    }
                    var responses = (e["ui_responses"] as JsonArray)?.Select(r => ((string)r!["picker"]!, (int)r["control"]!)).ToArray();
                    uint? free = e["cr16_free_memory"] is null ? null
                        : EventRequest.Whole(e["cr16_free_memory"]) is { } bytes && bytes is >= 0 and <= uint.MaxValue ? (uint)bytes
                        : throw new RequestRejectedException($"Event {id}: cr16_free_memory is not an unsigned 32-bit byte count.");
                    events.Add(new PlaythroughEvent(id, LockstepEventType.Service, 0, 0, inputs, 0, name, arguments, responses, FreeMemory: free));
                    break;
                default:
                    throw new RequestRejectedException($"Event {id}: type \"{typeWord}\" is not gpl, mas, frame or service.");
            }
        }
        var bootstrap = request["bootstrap_clock_extension"] is null ? null : EventRequest.Text(request, "bootstrap_clock_extension");
        if (bootstrap is not null && bootstrap != FrozenLoadClock)
        {
            throw new RequestRejectedException($"Only the bootstrap clock extension {FrozenLoadClock} is supported.");
        }
        var extensions = new List<string>();
        foreach (var node in request["projection_extensions"] as JsonArray ?? [])
        {
            var name = (string?)node;
            if (name is not (ExperienceExtension or Cr12InterfacesExtension))
            {
                throw new RequestRejectedException($"Projection extension \"{name}\" is not supported.");
            }
            extensions.Add(name);
        }
        var serviceExtension = serviceName;
        return new PlaythroughRequest(start, EventRequest.Text(request, "original_observation_sha256"), EventRequest.Text(request, "script_sha256"), events,
            bootstrap, extensions, serviceExtension);
    }
}
