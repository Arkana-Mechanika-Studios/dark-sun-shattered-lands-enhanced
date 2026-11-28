using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Host.Headless;

/// <summary>
/// The C# side of the event lockstep (docs/LOCKSTEP_HOST.md): reads a dsun.lockstep-events.v1 request, loads the
/// save once, runs the events in order on that one world and writes a dsun.lockstep-events-actual.v1 with the world's
/// projection (<see cref="WorldStateProjection"/>) after every event. It never reads expected values. Exit code 0 when
/// every event ran, 1 when one failed (the response is still written), 2 for a request it rejects (no response).
/// </summary>
internal static class EventLockstep
{
    public const string ActualSchema = "dsun.lockstep-events-actual.v1";
    public const string ActualSchemaV2 = "dsun.lockstep-events-actual.v2";

    /// <summary>The most instructions one event may execute. The original has no limit; a script that loops without asking
    /// anything would otherwise never end, so it fails as unsupported instead.</summary>
    public const long InstructionLimit = 10_000_000;

    /// <summary>The timing fields a v2 event reports besides the answer counts.</summary>
    private static readonly string[] TimingFields =
    [
        "start_tick", "end_tick", "start_tick_pending", "end_tick_pending", "start_palette_due", "end_palette_due",
        "scheduled_frames", "completed_frames", "frames",
    ];

    /// <summary>What a v2 question's dialog does in the original that the host does not reproduce (reported, never hidden).</summary>
    private static readonly string[] DialogDivergences =
    [
        "the dialog's display work is not reproduced: the redraw and display buffers, the hold counter DS:0BB8, DS:0BBF/0BBD, the cursor and portrait resources, the F_3e60 record flags and the window objects (only the words DS:0BB6, 1F82, 11B8, 4C25, 11B2, 11B4, 0BC9 and the animation cache are)",
        "the menu, Continue and yes/no dialogs follow the original's code (they suspend the scene; only the text CLOSE and ReadText resume it) but have no native trace: only ReadText's words are captured",
        "palette work: the host does not clear palette_due; whether the idle callback does is not traced",
    ];

    public static int Run(byte[] requestBytes, JsonObject requestJson, string requestPath, string responsePath, Action<GameWorld>? afterLoad = null)
    {
        try
        {
            var request = EventRequest.Parse(requestJson);
            var files = VerifyFiles(request, Path.GetDirectoryName(Path.GetFullPath(requestPath)));
            var response = Execute(request, Convert.ToHexStringLower(SHA256.HashData(requestBytes)), files.Save, files.Gpl, files.Region, files.Resources, files.Bitmaps, afterLoad,
                null, files.Game, files.SaveFile);
            return WriteResponse(responsePath, response, indented: true);
        }
        catch (RequestRejectedException e)
        {
            return Rejected(e);
        }
    }

    /// <summary>Writes a runner's response file and reports how many of its events ran: 0 when all did, 1 when some did not.</summary>
    internal static int WriteResponse(string responsePath, JsonObject response, bool indented)
    {
        File.WriteAllText(responsePath, response.ToJsonString(new JsonSerializerOptions { WriteIndented = indented }));
        var events = response["events"]!.AsArray();
        var ran = events.Count(e => (string?)e!["status"] == EventOutcomes.Wire(EventStatus.Ran));
        Console.WriteLine($"{responsePath}: {ran} of {events.Count} event(s) ran");
        return ran == events.Count ? 0 : 1;
    }

    /// <summary>Reports a request the runner refused to run (a file that is not the original's, a missing save) and gives the exit code 2.</summary>
    internal static int Rejected(RequestRejectedException e)
    {
        Console.Error.WriteLine("Request rejected: " + e.Message);
        return 2;
    }

    /// <summary>
    /// Verifies the executable, the save and every archive a request names against the player's files, before anything runs; returns the game folder and the save's bytes.
    /// </summary>
    /// <param name="explainBadName">whether an archive name that is not a plain file name is reported as such (else as a hash mismatch, as the playthrough runner does)</param>
    internal static (string Game, byte[] SaveBytes) VerifyStartFiles(EventRequest request, string? requestFolder, bool explainBadName)
    {
        var game = GameDirectory.Locate() ?? throw new RequestRejectedException("The player's game folder was not found (DSUN_GAME or dsun.local.json).");
        if (GameFiles.TryReadExecutable(game) is not { } exe || Sha(exe) != request.ExeSha256)
        {
            throw new RequestRejectedException("The request names another original executable than the player's.");
        }
        var savePath = Resolve(request.SavePath, requestFolder) ?? throw new RequestRejectedException($"Save {request.SavePath} was not found.");
        var saveBytes = File.ReadAllBytes(savePath);
        if (Sha(saveBytes) != request.SaveSha256)
        {
            throw new RequestRejectedException("The save file does not match the request's hash.");
        }
        foreach (var (name, hash) in request.Archives)
        {
            var plainName = name == Path.GetFileName(name);
            if (explainBadName && !plainName)
            {
                throw new RequestRejectedException($"Archive {name} is not a file name in the game folder.");
            }
            if (!plainName || GameFiles.TryReadFile(Path.Combine(game, name)) is not { } archive || Sha(archive) != hash)
            {
                throw new RequestRejectedException($"Archive {name} does not match the request's hash.");
            }
        }
        return (game, saveBytes);
    }

    private sealed record Files(SaveBank Save, GffArchive Gpl, GffArchive? Region, IResourceSource? Resources, IBitmapSizes? Bitmaps, string Game, SaveGame SaveFile);

    /// <summary>Verifies every hash the request names against the files, before anything runs.</summary>
    private static Files VerifyFiles(EventRequest request, string? requestFolder)
    {
        var (game, saveBytes) = VerifyStartFiles(request, requestFolder, explainBadName: true);
        var save = SaveGame.Read(GffArchive.Parse(saveBytes));
        if (!save.Banks.TryGetValue(request.Bank, out var bank))
        {
            throw new RequestRejectedException($"The save has no bank {request.Bank}.");
        }
        var gpl = Archive(game, request, "GPLDATA.GFF") ?? throw new RequestRejectedException("The request must name GPLDATA.GFF in archives.");
        var region = RegionArchive(game, request, bank);
        var creatures = Archive(game, request, "SEGOBJEX.GFF");
        // a v2 request runs frames, which also need RESOURCE.GFF (animations, bitmap sizes) as the SDL host's world has
        if (request.IsV2 && creatures is not null && Archive(game, request, "RESOURCE.GFF") is { } resource)
        {
            GffArchive[] sizes = region is null ? [resource, creatures, gpl] : [resource, creatures, gpl, region];
            return new Files(bank, gpl, region, new GameResources(creatures, resource), new BitmapSizes(sizes), game, save);
        }
        return new Files(bank, gpl, region, creatures is null ? null : new GameResources(creatures), null, game, save);
    }

    private static GffArchive? RegionArchive(string game, EventRequest request, SaveBank bank)
    {
        // the region files are named by the region number in hex (region 42 is RGN2A.GFF)
        var name = GameFiles.RegionFileName(SavedWorld.RegionNumber(bank));
        return File.Exists(Path.Combine(game, name))
            ? Archive(game, request, name) ?? throw new RequestRejectedException($"The save is in region {name}, which the request must name in archives.")
            : null;
    }

    /// <summary>An archive the request has hashed (so verified), or null when it is not among them.</summary>
    private static GffArchive? Archive(string game, EventRequest request, string name) =>
        request.Archives.ContainsKey(name) ? GameFiles.Open(game, name) : null;

    internal static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>A request path: absolute, or relative to the working folder, the request's folder or one enclosing either
    /// (the project folder).</summary>
    internal static string? Resolve(string path, string? requestFolder)
    {
        if (Path.IsPathRooted(path))
        {
            return File.Exists(path) ? path : null;
        }
        foreach (var start in new[] { Directory.GetCurrentDirectory(), requestFolder })
        {
            for (var dir = start is null ? null : new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, path);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        return null;
    }

    // the native runs seed the Borland generator at the first scene boundary, after the scene opening: a tile script that draws a number during the opening
    // does not use the request's state (DIVERGENCE: the original's unseeded generator is not reproducible)
    private static void OpenSceneAfterLoad(GameWorld world, ScriptMachine machine, ScriptEvents events, BorlandRandom random, uint randomState)
    {
        GameSetup.OpenSceneAfterLoad(world, machine, events);
        random.State = randomState;
    }

    /// <summary>
    /// The region host of the lockstep world: no display, so the transition's display work does nothing, but the world reads back the bitmap sizes of the region it
    /// enters and a guest's leaving or a message is logged as a service (the host calls of docs/LOCKSTEP_HOST.md, outside the projection).
    /// </summary>
    // orig: sub_27F55 exe 0x1D355 and sub_729F7 exe 0x69487 display work (IRegionHost); the same host as the playthrough session's
    private sealed class LockstepRegionHost(Action<string> log) : DarkSun.Core.World.Regions.IRegionHost
    {
        public PlayedGame? Game { get; set; }

        public void SuspendScene(int region)
        {
        }

        public void RebuildScene(int region, bool fresh)
        {
            if (Game?.RegionArchive(region) is GffArchive archive)
            {
                Game.World.BitmapSizes = Game.SizesFor(archive);
            }
        }

        public void Waiting()
        {
        }

        public void GuestLeaves(int selected) => log($"guest {selected} leaves");

        public void Message(string text) => log("message " + text);
    }

    /// <summary>Runs the events on the loaded save and builds the response (the files already verified).</summary>
    /// <param name="resources">the game's object resources; the world is restored as the original does (actors rebuilt) when given</param>
    /// <param name="bitmaps">the bitmap sizes of RESOURCE.GFF, which a v2 request's frames need</param>
    /// <param name="afterLoad">a seam for tests: changes the loaded world (after the clock seed) before the first event</param>
    /// <param name="observe">a seam for tests: reads the world (and the frame machinery, null without world resources) once after the load
    /// (event id "&lt;loaded&gt;") and after every event that ran or failed (not after a skipped one), before the next one starts</param>
    public static JsonObject Execute(EventRequest request, string requestSha256, SaveBank bank, GffArchive gpl, GffArchive? region,
        IResourceSource? resources = null, IBitmapSizes? bitmaps = null, Action<GameWorld>? afterLoad = null,
        Action<string, GameWorld, WorldUpdate?>? observe = null, string? gameFolder = null, SaveGame? saveFile = null)
    {
        var input = new EventInput();
        var services = new List<string>();
        var logged = new LoggedScriptWorld(services.Add);
        GameWorld world;
        ScriptMachine machine;
        BorlandRandom random;
        PlayedGame? played = null;
        if (request.IsV2 && resources is not null && region is not null && gameFolder is not null && saveFile is not null)
        {
            // a v2 request runs the world a host plays: the game's setup (the executable's tables, the region transition over the save's banks, the resources
            // of every region, the tile events of movement and creation), as the playthrough host does
            var host = new LockstepRegionHost(services.Add);
            played = GameSetup.Load(gameFolder, bank, saveFile, new TextWindow(input), logged, host);
            host.Game = played;
            (world, machine, random) = (played.World, played.Machine, played.World.Random);
            random.State = request.RandomState;
        }
        else
        {
            var names = new WorldRegisters();
            world = resources is null ? SavedWorld.Read(bank, gpl, region, names, logged)
                : SavedWorld.Restore(bank, gpl, region, names, logged, resources);
            // one generator, seeded once: the scripts' RandomNumber and the world's own users (frames, combat: turn order, attacks, deaths)
            random = new BorlandRandom { State = request.RandomState };
            world.Random = random;
            machine = new ScriptMachine(new ScriptLibrary(gpl),
                new ScriptHost(names, world.Objects, new TextWindow(input), world, random.Next), SavedScriptVariables.Read(bank))
            {
                InstructionLimit = InstructionLimit,
            };
        }

        // v2: the manual clock. The frames run on this world and machine; the clock seed is set once, after the load, and does not
        // touch the saved game time. A host without the world's resources cannot run frames (their events then fail unsupported).
        FrameClock? clock = null;
        var nested = new JsonArray();
        if (request.IsV2)
        {
            var events = played?.Events ?? new ScriptEvents(machine, world);
            if (resources is not null && bitmaps is not null)
            {
                world.BitmapSizes = bitmaps;
                var update = played?.Update ?? new WorldUpdate(world, events);
                clock = new FrameClock(update, world);
                input.Frames = clock;
            }
            if (resources is not null)
            {
                OpenSceneAfterLoad(world, machine, events, random, request.RandomState);
            }
            // the scene is running (DS:0BC9 = 1) at the natural scene boundary the native runs start from; a dialog suspends it
            world.SceneMode = 1;
            var seed = request.Clock!;
            world.Engine.Animations.Clock = seed.Tick;
            if (clock is not null)
            {
                clock.Update.TickPending = seed.TickPending;
                clock.Update.PaletteDue = seed.PaletteDue;
            }
            // a script started while another is paused in the input dialog (a frame fires the idle or visibility scripts) is reported
            machine.NestedRunStarted = run => nested.Add(new JsonObject
            {
                ["chunk"] = run.Chunk, ["entry"] = run.Entry, ["type"] = run.Type,
                ["during"] = clock?.Current is { } c ? $"{c.Kind} {c.Index} frame {c.Ordinal}" : "",
                ["outer_chunk"] = run.OuterChunk, ["outer_context_depth"] = run.OuterContextDepth, ["outer_ip_slot"] = run.OuterSlot, ["outer_ip"] = run.OuterIp,
            });
        }

        // a request's recorded bytes past the grid take precedence over the game's own layout (the font after the map)
        world.MapNeighbourhood = request.MapNeighbourhood?.Over(world.MapNeighbourhood) ?? world.MapNeighbourhood;
        afterLoad?.Invoke(world);
        observe?.Invoke("<loaded>", world, clock?.Update);
        var results = new JsonArray();
        var unmodelled = new SortedSet<string>(StringComparer.Ordinal);
        var failed = false;
        foreach (var e in request.Events)
        {
            if (failed)
            {
                results.Add(EventOutcomes.SkippedEntry(e.Id));
                continue;
            }
            input.Begin(e.Inputs);
            services.Clear();
            nested.Clear();
            clock?.Begin();
            var (startTick, startPending, startPalette) = clock is null ? (0u, false, false)
                : (clock.Tick, clock.Update.TickPending, clock.Update.PaletteDue);
            var result = new JsonObject { ["id"] = e.Id };
            var outcome = EventOutcomes.Run(() =>
            {
                if (e.Type == LockstepEventType.Frame)
                {
                    var frames = clock ?? throw new ScriptUnsupportedException(
                        "Frames need the world's resources: the request must name SEGOBJEX.GFF and RESOURCE.GFF in archives.");
                    frames.Schedule(1);
                    frames.Run("event", 0, e.Ticks);
                }
                else
                {
                    machine.Run(e.Chunk, e.Entry, e.Type == LockstepEventType.Mas ? ScriptMachine.Mas : ScriptMachine.Gpl);
                }
            }, playthrough: false);
            result["status"] = EventOutcomes.Wire(outcome.Status);
            if (outcome.Reason is not null)
            {
                result["reason"] = outcome.Reason;
                result["last_opcode"] = $"{machine.LastOpcode:X2} {ScriptOpcodes.Name(machine.LastOpcode)}";
                failed = true;
            }
            var projection = WorldStateProjection.Project(world, machine.Variables, random.State);
            unmodelled.UnionWith(projection.Unmodelled);
            result["state"] = projection.State;
            result["text"] = new JsonArray([.. input.Pages.Select(p => (JsonNode)JsonValue.Create(p)!)]);
            result["services"] = new JsonArray([.. services.Select(s => (JsonNode)JsonValue.Create(s)!)]);
            if (input.Unused.Count > 0)
            {
                result["unused_inputs"] = JsonSerializer.SerializeToNode(input.Unused);
            }
            if (request.IsV2)
            {
                if (clock is null)
                {
                    // no world resources: only the answer counts are known, the rest is listed as unmodelled (and fails the comparison)
                    unmodelled.UnionWith(TimingFields.Select(f => "timing." + f));
                    result["timing"] = new JsonObject
                    {
                        ["answers"] = FrameClock.Answers(input.Consumed),
                    };
                }
                else
                {
                    result["timing"] = clock.Timing(startTick, startPending, startPalette, input.Consumed);
                }
                if (nested.Count > 0)
                {
                    result["nested_scripts"] = nested.DeepClone();
                }
            }
            results.Add(result);
            observe?.Invoke(e.Id, world, clock?.Update);
        }
        if (request.IsV2)
        {
            return new JsonObject
            {
                ["schema"] = ActualSchemaV2,
                ["projection"] = WorldStateProjection.Name,
                ["request_sha256"] = requestSha256,
                ["clock"] = new JsonObject { ["mode"] = ClockSeed.Mode },
                ["events"] = results,
                ["unmodelled"] = new JsonArray([.. unmodelled.Select(u => (JsonNode)JsonValue.Create(u)!)]),
                ["load_divergences"] = new JsonArray([.. WorldStateProjection.LoadDivergences(resources is not null).Select(u => (JsonNode)JsonValue.Create(u)!)]),
                ["dialog_divergences"] = new JsonArray([.. DialogDivergences.Select(u => (JsonNode)JsonValue.Create(u)!)]),
            };
        }
        return new JsonObject
        {
            ["schema"] = ActualSchema,
            ["projection"] = WorldStateProjection.Name,
            ["request_sha256"] = requestSha256,
            ["events"] = results,
            ["unmodelled"] = new JsonArray([.. unmodelled.Select(u => (JsonNode)JsonValue.Create(u)!)]),
            ["load_divergences"] = new JsonArray([.. WorldStateProjection.LoadDivergences(resources is not null).Select(u => (JsonNode)JsonValue.Create(u)!)]),
        };
    }
}
