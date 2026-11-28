using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;

namespace DarkSun.Host.Headless.Playthrough;

/// <summary>
/// The C# side of the step-7 playthrough: reads a dsun.lockstep-playthrough-replay.v1 request, loads the save once,
/// runs the realized events in order on that one world (scripts, frames with the source-bound clock yields, the controlled services) and
/// writes a dsun.lockstep-playthrough-actual.v1 with the full projection after the load and after every event. It never reads expected
/// values (the request's wait receipts included). Exit code 0 when every event ran, 1 when one failed (the response is still written), 2 for
/// a request it rejects (no response).
/// </summary>
internal static class PlaythroughLockstep
{
    public const string ActualSchema = "dsun.lockstep-playthrough-actual.v1";

    public static int Run(byte[] requestBytes, JsonObject requestJson, string requestPath, string responsePath)
    {
        try
        {
            var request = PlaythroughRequest.Parse(requestJson);
            var (game, save, saveBytes) = VerifyFiles(request.Start, Path.GetDirectoryName(Path.GetFullPath(requestPath)));
            var session = PlaythroughSession.Open(game, save, request.Start.Bank, request.Start.RandomState, request.Start.Clock!, PrivateSaveFolder(saveBytes, responsePath));
            var response = Execute(request, Convert.ToHexStringLower(SHA256.HashData(requestBytes)), session);
            return EventLockstep.WriteResponse(responsePath, response, indented: false);
        }
        catch (RequestRejectedException e)
        {
            return EventLockstep.Rejected(e);
        }
    }

    /// <summary>Verifies the executable, the save and every archive the start names against the player's files, before anything runs.</summary>
    private static (string Game, SaveGame Save, byte[] SaveBytes) VerifyFiles(EventRequest start, string? requestFolder)
    {
        var (game, saveBytes) = EventLockstep.VerifyStartFiles(start, requestFolder, explainBadName: false);
        foreach (var needed in new[] { "GPLDATA.GFF", "SEGOBJEX.GFF", "RESOURCE.GFF" })
        {
            if (!start.Archives.ContainsKey(needed))
            {
                throw new RequestRejectedException($"The start must name {needed} in archives.");
            }
        }
        var save = SaveGame.Read(GffArchive.Parse(saveBytes));
        if (!save.Banks.ContainsKey(start.Bank))
        {
            throw new RequestRejectedException($"The save has no bank {start.Bank}.");
        }
        return (game, save, saveBytes);
    }

    /// <summary>The private folder of the numbered saves of a command-line run: beside the response, under the disposable build output, never the game folder; the
    /// request's save is its SAVE01.SAV.</summary>
    private static string PrivateSaveFolder(byte[] startSave, string responsePath)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(responsePath)) ?? ".", Path.GetFileNameWithoutExtension(responsePath) + "-saves");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, SaveSlots.SlotFile(1)), startSave);
        return folder;
    }

    /// <summary>Runs the events on the loaded session and builds the response.</summary>
    /// <param name="observe">a seam for tests: reads the session after every event that ran or failed</param>
    /// <param name="connect">a seam for a host with devices of its own (the SDL game): called whenever the wiring is made (at the start and after a load replaces the world), it
    /// returns true when the host's own devices are connected and the playthrough's presentation, waits and request host are not to be installed</param>
    /// <param name="service">a seam for a host with windows of its own: runs a service event (returns true) or leaves it to the playthrough's services (false); the recorded sessions' interface services need it</param>
    /// <param name="interfaces">a seam for a host with windows of its own: the dsun.cr12-party-interfaces.v1 state (the recorder (not published) project), added to every projection when the request asks for the extension; it may also complete the state it is given (the windows' pointers)</param>
    public static JsonObject Execute(PlaythroughRequest request, string requestSha256, PlaythroughSession session,
        Action<string, PlaythroughSession>? observe = null, Func<PlaythroughSession, bool>? connect = null,
        Func<PlaythroughSession, PlaythroughEvent, bool>? service = null, Func<PlaythroughSession, JsonObject, JsonObject>? interfaces = null,
        Action<JsonObject, JsonObject>? report = null)
    {
        var input = session.Input;
        var experience = request.ProjectionExtensions?.Contains(PlaythroughRequest.ExperienceExtension) == true;
        var cr12 = request.ProjectionExtensions?.Contains(PlaythroughRequest.Cr12InterfacesExtension) == true;
        PlayedGame game = null!;
        FrameClock clock = null!;
        PlaythroughWaits waits = null!;
        ScriptMachine machine = null!;
        var generation = -1;

        // the playthrough's wiring over the session's world; a load replaces the world, and the wiring is made again over the loaded one
        void Bind()
        {
            game = session.Game;
            var world = game.World;
            clock = session.Clock;
            waits = new PlaythroughWaits(game, clock);
            if (connect?.Invoke(session) != true)
            {
                var presentation = new PlaythroughPresentation(game, waits, input, session.Services);
                world.CombatHost = presentation;
                world.Powers.Presentation = presentation;
                world.Engine.Host = new PlaythroughRequestHost(game, waits);
            }
            machine = game.Machine;
            generation = session.Generation;
        }

        (JsonObject State, List<string> Unmodelled) Project()
        {
            var (projected, missing) = PlaythroughProjection.Project(game, experience);
            if (cr12 && interfaces is not null)
            {
                projected["interfaces"] = interfaces(session, projected);
            }
            else if (cr12)
            {
                missing.Add("interfaces");
            }
            return (projected, missing);
        }

        Bind();
        var unmodelled = new SortedSet<string>(StringComparer.Ordinal);
        var (initial, initialUnmodelled) = Project();
        unmodelled.UnionWith(initialUnmodelled);
        var results = new JsonArray();
        var previous = initial;
        var failed = false;
        foreach (var e in request.Events)
        {
            if (failed)
            {
                results.Add(EventOutcomes.SkippedEntry(e.Id));
                continue;
            }
            input.Begin(e.Inputs);
            session.Services.Clear();
            clock.Begin();
            waits.Begin();
            var (startTick, startPending, startPalette) = (clock.Tick, clock.Update.TickPending, clock.Update.PaletteDue);
            var result = new JsonObject { ["id"] = e.Id };
            var outcome = EventOutcomes.Run(() =>
            {
                switch (e.Type)
                {
                    case LockstepEventType.Frame:
                        clock.Schedule(1);
                        clock.Run("event", 0, e.Ticks);
                        break;
                    case LockstepEventType.Service:
                        if (service?.Invoke(session, e) != true)
                        {
                            PlaythroughServices.Run(session, e);
                        }
                        break;
                    default:
                        if (e.EventTileActor is { } tileActor)
                        {
                            // orig: BindEventTile exe 0x1F6F6 with the recorded actor selector, before the ordinary GPL event runs the Fight instruction
                            game.World.BindEventTile(tileActor);
                            var registers = game.World.Registers;
                            if (registers.EventX != e.EventTile![0] || registers.EventY != e.EventTile[1] || registers.EventZ != 0)
                            {
                                throw new InvalidOperationException($"BindEventTile({tileActor}) gave event tile [{registers.EventX},{registers.EventY},{registers.EventZ}], the packet declares [{e.EventTile[0]},{e.EventTile[1]},0]");
                            }
                        }
                        machine.Run(e.Chunk, e.Entry, e.Type == LockstepEventType.Mas ? ScriptMachine.Mas : ScriptMachine.Gpl);
                        break;
                }
            }, playthrough: true);
            if (generation != session.Generation)
            {
                Bind();
            }
            result["status"] = EventOutcomes.Wire(outcome.Status);
            if (outcome.Reason is not null)
            {
                result["reason"] = outcome.Reason;
                result["last_opcode"] = $"{machine.LastOpcode:X2} {ScriptOpcodes.Name(machine.LastOpcode)}";
                failed = true;
            }
            var (state, missing) = Project();
            unmodelled.UnionWith(missing);
            result["state_encoding"] = "previous-relative delta";
            result["state"] = Delta(previous, state);
            previous = state;
            result["timing"] = clock.Timing(startTick, startPending, startPalette, input.Consumed);
            result["waits"] = waits.Receipts.DeepClone();
            result["unused_inputs"] = JsonSerializer.SerializeToNode(input.Unused);
            result["text"] = new JsonArray([.. input.Pages.Select(p => (JsonNode)JsonValue.Create(p)!)]);
            result["services"] = new JsonArray([.. session.Services.Select(s => (JsonNode)JsonValue.Create(s)!)]);
            if (input.Menus.Count > 0 && Environment.GetEnvironmentVariable("DSUN_EXPLORE_MENUS") == "1")
            {
                result["menus"] = new JsonArray([.. input.Menus.Select(m => (JsonNode)new JsonArray([.. m.Select(i => (JsonNode)JsonValue.Create(i)!)]))]);
            }
            results.Add(result);
            observe?.Invoke(e.Id, session);
            // the event's result and the complete projection after it, as they are made (an interactive route trial reads them one event at a time)
            report?.Invoke(result, previous);
        }
        var response = new JsonObject
        {
            ["schema"] = ActualSchema,
            ["projection"] = PlaythroughProjection.Name,
            ["request_sha256"] = requestSha256,
            ["original_observation_sha256"] = request.ObservationSha256,
            ["script_sha256"] = request.ScriptSha256,
            ["unmodelled"] = new JsonArray([.. unmodelled.Select(u => (JsonNode)JsonValue.Create(u)!)]),
            ["initial"] = initial,
            ["events"] = results,
        };
        // the requested extensions and bootstrap profile are acknowledged as they were asked for, never invented
        if (request.BootstrapClock is not null)
        {
            response["bootstrap_clock_extension"] = request.BootstrapClock;
        }
        if (request.ProjectionExtensions is { Count: > 0 })
        {
            response["projection_extensions"] = new JsonArray([.. request.ProjectionExtensions.Select(x => (JsonNode)JsonValue.Create(x)!)]);
        }
        return response;
    }

    // the record lists a delta merges row by row (the recorder (not published) RECORD_LISTS); every other changed field is replaced whole
    private static readonly HashSet<string> RecordLists = ["actors", "orders", "paths", "catalog", "combat", "turns", "effects", "queued_effects"];

    /// <summary>The fields of <paramref name="next"/> that differ from <paramref name="previous"/>, in the encoding <c>combat.expand</c> merges:
    /// a record list gives its changed rows with their index and changed cells only.</summary>
    private static JsonObject Delta(JsonObject previous, JsonObject next)
    {
        var delta = new JsonObject();
        foreach (var (name, value) in next)
        {
            var before = previous[name];
            if (JsonNode.DeepEquals(before, value))
            {
                continue;
            }
            if (RecordLists.Contains(name) && before is JsonArray oldRows && value is JsonArray newRows && oldRows.Count == newRows.Count)
            {
                var rows = new JsonArray();
                for (var i = 0; i < newRows.Count; i++)
                {
                    var row = newRows[i]!.AsObject();
                    var old = oldRows[i]!.AsObject();
                    var cells = new JsonObject { ["index"] = row["index"]!.DeepClone() };
                    foreach (var (field, cell) in row.Where(c => c.Key != "index" && !JsonNode.DeepEquals(old[c.Key], c.Value)))
                    {
                        cells[field] = cell?.DeepClone();
                    }
                    if (cells.Count > 1)
                    {
                        rows.Add(cells);
                    }
                }
                delta[name] = rows;
            }
            else
            {
                delta[name] = value?.DeepClone();
            }
        }
        return delta;
    }
}
