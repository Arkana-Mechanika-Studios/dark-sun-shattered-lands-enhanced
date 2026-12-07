using System.Text.Json.Nodes;
using DarkSun.Host.Headless;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Host.Sdl;
using Xunit;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The recorded sessions' direct sweeps (oracle/contracts/sweeps/{regions,fights,scenes,music}/&lt;label&gt;, the maintainers' notes (not published) the recorded sessions): each stage starts from a held native save and its first event is a
/// controlled entry, a call of the original's own routine with the recorded arguments, replayed here like any recorded-session packet:
/// <list type="bullet">
/// <item>region: the service party_tport, exe 0x6AC07 (region, tile x, tile y) -> GameWorld.TeleportParty (PlaythroughServices);</item>
/// <item>fight: a gpl event on the recorded GPL context (type, chunk, IP of the Fight instruction), the opcode handler exe 0xACFB -> ScriptMachine's Fight -> GameWorld.Fight -> CombatEntry.Prepare;</item>
/// <item>scene: the service cr15_scene, Movie.Run exe 0x91D10 (scene id, low word then high word) with the CINE setup and teardown around it (SdlCr12Services.PlayScene);</item>
/// <item>music: the service cr15_music, exe 0x1FB12 (a sequence-bank id) -> GameWorld.Music;</item>
/// <item>regeneration: the service cr16_regeneration, sub_2D3E5 exe 0x227E5 -> PassiveRegeneration.Tick; each later pass is a frame event followed by that call, as _main runs the idle pump
/// and then the regeneration (GameSession.RunFrame), since the recorder's frame is the idle pump alone.</item>
/// <item>creation: no start save; a cold boot to the title, then the creation of every member and the title's Start as the recorded-session stage-1 services (oracle/cr16_creation.py),
/// replayed on the SDL game booted cold (<see cref="SdlColdStartRig"/>, ReplayCreation) and compared with the frontend projection and the creation reads (ColdStartProjection).</item>
/// <item>screen: the inventory opener inventory_open, exe 0x6C1AB, then clicks on the active window (ui_click) and keys (ui_key, the SDL window's own key path WorldWindow.KeyWordPressed)
/// (oracle/cr15_capture.py SCREENS): the character screens' exit, portraits and hot keys.</item>
/// </list>
/// A routine offset outside the service vocabulary is refused when the request is parsed (PlaythroughRequest.ServiceTable), never skipped.
/// </summary>
public sealed partial class SdlPlaythroughTests
{
    /// <summary>The differing events a published sweep stage may still have (the ratchet, measured when the stage landed); a stage not listed must replay equal.</summary>
    private static readonly Dictionary<string, int> Cr15Ratchets = new()
    {
        // gpl122 (events 68-70), original undefined behaviour, no capture of the two words: the first swing of creature 28 on actor 2 in the new round (d20 7, threshold 16, armour class 10 here, every condition byte clear) misses in the original (no damage, 4 animation passes, 10 rand calls) and hits in the C# (damage 1 and 11, 80 extra ticks, then actor 2 dies and the fight diverges).
        // sub_84947 (exe 0x7C557, asm in the unpublished byte-exact C reconstruction) writes the stack words [bp-4]/[bp-2] only when condition byte 7 bit 0x10 is set (lines 41-62) but compares armour+adjust with them always (lines 103-111); with the bit clear the original reads stack residue and may replace the armour class by it (CombatRules.ConditionDefence, UNCERTAIN).
        // Evidence: forcing the miss for creature 28 at game time 29646 makes gpl122 replay with 0 differing events (random state, ticks, hit points, animations); the effect-reach fix (QueuedEffectVisuals) already made events 0..67 equal.
        ["gpl122"] = 3,
        // gpl062 (events 16-19), original undefined behaviour, no capture of the two words: the swing of creature 44 on actor 0 (d20 19, threshold 15, armour class 4 here) misses in the original (no damage, 9 animation passes, 3 rand calls) and hits in the C# (damage 3, a second swing, 4 calls, 32 extra ticks, then the fight diverges).
        // sub_84947 (exe 0x7C557, asm in the unpublished byte-exact C reconstruction) compares armour+adjust with the stack words [bp-4]+[bp-2] at 0x7C557+0xD0 also when condition byte 7 bit 0x10 is clear; they are never written then, so the original reads stack residue and may replace the armour class by it.
        // Evidence: forcing the miss for creature 44 makes events 0..18 equal (random state, ticks, hit points, animations); only the residue words are missing from the capture (CombatRules.ConditionDefence, UNCERTAIN).
        ["gpl062"] = 4,
        // gpl094 (event 17, the defeat), original undefined behaviour: actor 38 (a fleeing bystander) keeps its flee order and walks in the C#; in the original the order waits (kind -18, path cleared) because a far route was just planned (OrderPath.Plan, LastFarPlan within 32 ticks).
        // That needs the stale local farDistance (OrderPath.UnknownDistance, an uninitialised stack slot) to be above 24 for the earlier planner. Evidence: UnknownDistance = 40 makes gpl094 equal (0 events differ), but the same value breaks region stage rgn1a (orders[46].kind 15 vs -15), so the residue is not constant and is not modelled.
        ["gpl094"] = 1,
        // gpl094-x4 (event 17, the defeat), the gpl094 fight re-recorded with the screen witness: the same stale farDistance.
        ["gpl094-x4"] = 1,
        // cr16-gpl062 (recorded-session scripts, events 1-3: idle01..idle03), the same original undefined behaviour as gpl094 (not the recorded sessions gpl062 ConditionDefence residue: no fight, no swing): in the first idle frame (clock 32) slot 36 plans a far route (distance 33) and the original then sets LastFarPlan
        // (OrderPath.Plan, exe 0x2022F..0x205F1: `(sbyte)direction > -1 && slot >= 4 && farDistance > 24`), so slots 37 and 43 wait (path cleared; order 43 kind -15). farDistance is the uninitialised stack local, which the C# holds at 0 until a run measured a distance, so LastFarPlan stays 0 and 37/43 walk.
        // Evidence: OrderPath.UnknownDistance = 40 (temporary) makes this stage replay with 0 differing events (35 cells at idle01 gone, idle02/03 too); LastFarPlan seeded to 1 or 20 instead makes slot 36 wait (9 cells), so the window itself is not the cause. The residue is not constant (UnknownDistance = 40 breaks region stage rgn1a, see gpl094), so it is not modelled. CAPTURE LIMIT / original UB: the stack slot is not in the packet.
        ["cr16-gpl062"] = 3,
        // gpl124 (events 19-64), original undefined behaviour, no capture of the two words: actor 6 (handle 26) swinging at PC 1 (d20 12, threshold 16, armour class 6 here, condition byte 7 bit 0x10 clear) misses in the original and hits in the C#; same sub_84947 path as gpl062 and gpl122.
        // Evidence: forcing the first bit-clear swing of handle 26 to miss (armour -60 in ConditionDefence, temporary) makes gpl124 replay with 0 differing events (random state, ticks, animations). The words are the 16 bit stack at the caller's SP-0x12 and SP-0x10: below the call from sub_633F3 (exe 0x58DD3, call far 42AB:00F2) they are most likely the INT 3Fh frame (IP, CS) of the overlay thunk, or what the overlay manager left there; which one varies with the overlay manager's path (not modelled). A capture of the entry at 0x7C557 with the two stack words would settle it.
        ["gpl124"] = 46,
        // gpl091-posttalk-ai-r01 (event 24, the last frame 0018), the same original undefined behaviour as gpl094 and cr16-gpl062: at that frame seven actors (29, 32, 37, 41, 43, 44, 46) hold the waiting order in the original (kind -18, path cleared) and walk in the C# (kind 18),
        // because an earlier far-route planner set OrderPath's LastFarPlan from the uninitialised stack local farDistance (exe 0x2022F..0x205F1, `farDistance > 24`), which the C# holds at 0.
        // Evidence: OrderPath.UnknownDistance = 40 (temporary) makes this stage replay with 0 differing events; the residue is not constant (the same value breaks region stage rgn1a), so it is not modelled. CAPTURE LIMIT / original UB: the stack slot is not in the packet.
        ["gpl091-posttalk-ai-r01"] = 1,
        // gpl091-posttalk-ai-x4 (the last frame), the same fight re-recorded with the screen witness: the same stale farDistance.
        ["gpl091-posttalk-ai-x4"] = 1,
        // cr16-gpl030, cr16-gpl046, cr16-gpl106 and cr16-gpl153 (recorded-session scripts, the all1 recording, events 1-3: idle01..idle03; the script entry event 0 replays equal), the same original undefined behaviour as gpl094, cr16-gpl062 and
        // gpl091-posttalk-ai-r01: after the script's orders, actors that walk in one program wait in the other (actors 43/44 in GPL 30, 37 in GPL 46, 29 in GPL 106, 41 in GPL 153: animation, flags, orders, paths), because OrderPath.Plan
        // (exe 0x2022F..0x205F1, `farDistance > 24`) sets LastFarPlan from the uninitialised stack local farDistance, which the C# models as the last measured distance (or 0). The later cells (visible, map flags, vm) follow from the walk: forcing farDistance (temporary) to 0 makes GPL 30 and 106 replay with 0 differing events, vm cells included; 245 makes GPL 153 equal; GPL 46 has no vm cells.
        // Evidence: a native probe at exe 0x203EB read 245 for the stale word in GPL 30's entry run where the C# holds 0; a separate stale word for script-issued runs (temporary) made GPL 46 equal and GPL 106 differ at 1 event, GPL 30/153 unchanged,
        // so the residue depends on the earlier callers' stack and is not modelled. Accepted by project decision (2026-11-23). CAPTURE LIMIT / original UB: the stack slot is not in the packet.
        ["cr16-gpl030-all1"] = 3,
        ["cr16-gpl046-all1"] = 3,
        ["cr16-gpl106-all1"] = 3,
        ["cr16-gpl153-all1"] = 3,
        // cr16-gpl129-u1 (event 1, idle01; the entry and idle02/03 replay equal), the same stale farDistance: actor 43 waits in the original and walks in the C#. Evidence: forcing farDistance to 245 (temporary) makes it replay with 0 differing events; 0 leaves it at 1.
        ["cr16-gpl129-u1"] = 1,
        // gpl090 (event 38, the defeat frame 0056; events 0-37 replay equal), the same stale farDistance as gpl091-posttalk-ai-r01 in the same region 33: actors 29, 32, 37, 40, 41, 43, 44, 46 hold the waiting order in the original (kind -18) and walk in the C#.
        // Evidence: forcing farDistance to 245 (temporary) makes it replay with 0 differing events; 0 leaves it at 1.
        ["gpl090"] = 1,
        // gpl104-r02 (events 169-190, the life of the second expiry event; every other cell replays equal), original undefined behaviour: the kind 7 expiry that sub_7EB92 (exe 0x76442, asm in
        // the unpublished byte-exact C reconstruction) queues through 2267:020D gets the 12 bytes at [bp-0Eh]; only the owner word [bp-0Eh] and the serial byte [bp-0Ch] are written, so the
        // high byte of payload word 1 ([bp-0Bh]) is stack residue: 0x4B in both of this fight's expiries (19200 = 0x4B00 at event 54, 19201 = 0x4B01 at event 169). The common "timed event payload residue"
        // cause covers word 1 only while the serial is 0 (C# word 0), so the second expiry (serial 1, C# word 1) is the one that counts here.
        // Evidence: forcing that byte to 0x4B (GameTime.Payload, temporary) makes gpl104-r02 replay with 0 differing events. CAPTURE LIMIT / original UB: the stack byte is not modelled.
        ["gpl104-r02"] = 22,
        // gpl167-r02 (events 169-190, the same unset payload byte as gpl104-r02): forcing it to 0x4B (GameTime.Payload, temporary) makes it replay with 0 differing events.
        ["gpl167-r02"] = 22,
        // gpl104-residue-r1 (events 169-190), the gpl104-r02 fight re-recorded with residue probes: the same unset payload byte (19201 = 0x4B01 at event 169).
        // Evidence: forcing it to 0x4B (GameTime.Payload, temporary, 2026-11-25) makes it replay with 0 differing events.
        ["gpl104-residue-r1"] = 22,
        // gpl104-x4 (events 169-190), the gpl104-r02 fight re-recorded with the screen witness: the same unset payload byte; its projection replays as gpl104-r02's.
        ["gpl104-x4"] = 22,
        // gpl194-r02, gpl195-r02, gpl203-r02, gpl204-r02, gpl205-r02 (event 142 only, the frame where the fight ends and the party returns to the world; events 0-141 replay equal), the same
        // stale farDistance as gpl090 and gpl094: the bystanders 24 and 25 (template 150; only 25 in gpl204-r02, where 24 walks in both) hold the waiting order in the original (kind -18, path
        // cleared, standing frame) and take a step in the C# (kind 18, a route of 8 or 9 steps), because OrderPath.Plan (exe 0x2022F..0x205F1, `farDistance > 24`) sets LastFarPlan from the uninitialised stack local farDistance; the visible
        // order, combat last directions, map flags and vm names follow from the step. Evidence: forcing farDistance to 245 (temporary) makes gpl194/195/203/205-r02 replay with 0 differing
        // events; in gpl204-r02 the same value makes actor 24 wait where the original walks it, and 245 for slot 24's plan alone (the others as modelled) makes gpl204-r02 equal: the residue
        // differs between the runs of one frame, so it is not modelled. CAPTURE LIMIT / original UB: the stack slot is not in the packet.
        ["gpl194-r02"] = 1,
        ["gpl195-r02"] = 1,
        ["gpl203-r02"] = 1,
        ["gpl204-r02"] = 1,
        ["gpl205-r02"] = 1,
        // gpl192-r02 (event 142 only, the same fight end and the same cells as gpl194-r02): forcing farDistance to 245 (temporary) makes it replay with 0 differing events.
        ["gpl192-r02"] = 1,
        // gpl194-x4 (the fight end, event 142), the gpl194-r02 fight re-recorded with the screen witness: the same stale farDistance as gpl194-r02.
        ["gpl194-x4"] = 1,
        // regen21-n2 (events 1-2, frame01 and pass01; the entry replays equal), the same stale farDistance as gpl091-posttalk-ai-r01 from the same region-33 save: in the first 64-tick frame
        // actors 29 and 32 hold the waiting order in the original (animation, flags, orders, paths, map flags) and walk in the C#; the regeneration call after it changes nothing (no top-up is due).
        // Evidence: forcing farDistance to 245 or to 40 (temporary) makes it replay with 0 differing events; 0 leaves it at 2. CAPTURE LIMIT / original UB: the stack slot is not in the packet.
        ["regen21-n2"] = 2,
    };

    // actor_run_order_path plans a route for an order of kind 0 (none) with the destination locals unset (OrderPath.Plan: UnknownDestination, "a kind outside 1, 10, 11, 13, 15, 17, 18, 19
    // leaves the destination locals unset in the original"). Evidence, native sweep rgn21 event 45 and rgn22 event 56 (the party's first order after a region exit, orders[0].kind 0): the
    // record's destination words are (319, 1) and (251, -10199), no tile of any region, and the route built toward them differs from the C# one (which steers to the unset local's zero).
    // formation_direction (DS:165B) is the selected actor's route direction copied by the update pass, so it follows the same garbage route. Where the original's build toward the
    // residue fails (its record's destination x becomes -1 and its direction FF: Recorded-session stage 10, the leader's run in which region 40's exit moves the party into region 38, residue
    // (?, 20); probed at the run's tail exe 0x205F1, which copies the direction only when it is not FF), the original keeps the formation direction of its last step and the C#
    // copies the first step of its route toward zero (direction 7 from (68, 1)).
    private static readonly Cause UnsetPlanDestination = new("uninitialised destination of an order of kind 0",
        new(@"^(paths\[\d+\]\.(steps\[\d+\]|cursor|direction|tail\[[0-3]\])|formation_direction)$"), UnsetDestinationHolds,
        "DIVERGENCE (original undefined behaviour): a route planned for an order of kind 0 steers to two uninitialised stack locals (the previous call's residue: destination (319, 1) in rgn21, "
        + "(251, -10199) in rgn22, (?, 20) in rgn38 where the original's build fails); the C# plans toward zero, so the record's destination, route, cursor and direction (and the formation direction copied from it) differ; the start tile and walked length still compare");

    private static bool UnsetDestinationHolds(ReplayCell c)
    {
        var state = c.OriginalState;
        var match = System.Text.RegularExpressions.Regex.Match(c.Path, @"^paths\[(\d+)\]");
        var slot = match.Success ? int.Parse(match.Groups[1].Value) : 0;
        var order = state["orders"]!.AsArray().FirstOrDefault(o => (int)o!["index"]! == slot);
        var kindZero = order is not null && (int)order["kind"]! == 0;
        if (!match.Success)
        {
            // the formation direction is slot 0's route direction, or the one before it when the original's route toward the residue was dropped (destination x -1, no direction)
            var path = state["paths"]![0]!;
            var dropped = (int)path["direction"]! == -1 && (int)path["tail"]![0]! == 0xFF && (int)path["tail"]![1]! == 0xFF;
            return kindZero && (dropped || (int)path["direction"]! == (int)state["formation_direction"]!);
        }
        return kindZero;
    }

    private static string SweepsFolder => PlaythroughCase.Folder("sweeps");

    /// <summary>
    /// The variable naming the stages one process replays ("kind/stage" joined by commas): the C# test runner (a tool of the maintainers (not published)) splits the sweep
    /// over several processes, because SDL runs one replay at a time in a process. Unset: every stage.
    /// </summary>
    public const string StagesVariable = "DSUN_CR15_STAGES";

    public static IEnumerable<object[]> Cr15Stages()
    {
        var only = Environment.GetEnvironmentVariable(StagesVariable) is { Length: > 0 } list ? new HashSet<string>(list.Split(',')) : null;
        var found = false;
        foreach (var kind in new[] { "regions", "fights", "scenes", "music", "scripts", "sounds", "windows", "regenerations", "creations", "screens" })
        {
            var aggregate = Path.Combine(SweepsFolder, kind, "index.json");
            if (!File.Exists(aggregate))
            {
                continue;
            }
            foreach (var stage in JsonNode.Parse(File.ReadAllText(aggregate))!["stages"]!.AsArray())
            {
                if (only is not null && !only.Contains($"{kind}/{(string)stage!["stage"]!}"))
                {
                    continue;
                }
                found = true;
                yield return [kind, (string)stage!["stage"]!];
            }
        }
        if (!found)
        {
            yield return ["", ""];
        }
    }

    // every published sweep stage, replayed on the SDL game from its start save: every event runs, the projection equals the original's at every event (up to the stage's ratchet)
    [Theory]
    [MemberData(nameof(Cr15Stages))]
    public void Cr15Sweep(string kind, string stage)
    {
        if (kind.Length == 0)
        {
            output.WriteLine("NOT REPLAYABLE: no sweep packet under oracle/contracts/sweeps yet");
            return;
        }
        var set = $"sweeps/{kind}/{stage}";
        var index = JsonNode.Parse(File.ReadAllText(Path.Combine(PlaythroughCase.Folder(set), "index.json")))!;
        if ((string?)index["status"] != "complete")
        {
            output.WriteLine($"NOT REPLAYABLE: {set} is an incomplete native attempt ({(string?)index["result"]?["reason"]})");
            return;
        }
        if (kind == "creations")
        {
            ReplayCreation(set, stage);
            return;
        }
        // a sound stage's first event is the play-sound request (cr16_sound, exe 0x37011): the session's own engine must have received exactly that sound id (SoundEngine.Play reports it)
        var played = new List<string>();
        // chained to the observer already set (a tool of the maintainers (not published)'s recorder, CompletenessRecorder) and restored after the stage
        var previous = DarkSun.Core.Exercise.Observer;
        if (kind == "sounds")
        {
            DarkSun.Core.Exercise.Observer = (k, what) =>
            {
                previous?.Invoke(k, what);
                if (k == "sound")
                {
                    played.Add(what);
                }
            };
        }
        try
        {
            ReplayPacket(set, stage, Cr15Ratchets.GetValueOrDefault(stage, 0));
        }
        finally
        {
            DarkSun.Core.Exercise.Observer = previous;
        }
        if (kind == "sounds")
        {
            var id = int.Parse(stage.AsSpan(5, 3)).ToString(); // the stage name soundNNN-... carries the sound id (the aggregate index's entry arguments[0])
            Assert.Contains(id, played);
        }
    }

    // a creation stage (oracle/cr16_creation.py): a cold boot, no start save; the wired SDL game booted cold (SdlColdStartRig) runs the title, the creation of every member and
    // the title's Start, each event compared with the original's frontend projection and the creation reads (ColdStartProjection), up to the stage's ratchet
    private void ReplayCreation(string set, string stage)
    {
        var folder = DarkSun.Content.GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        // the saves the recording would write go to a private scratch folder under build/tmp, never the player's
        string? saves = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null && saves is null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                saves = Path.Combine(dir.FullName, "build", "tmp", "creation-" + Guid.NewGuid().ToString("N")[..8]);
            }
        }
        Assert.NotNull(saves);
        try
        {
            var screens = new List<ScreenWitnessReplay>();
            var result = SdlColdStartTests.ReplayFolder(PlaythroughCase.Folder(set), saves, output.WriteLine, screens);
            var differing = result.Count(r => r.Rows.Count > 0);
            var first = result.FirstOrDefault(r => r.Rows.Count > 0);
            var allowed = Cr15Ratchets.GetValueOrDefault(stage, 0);
            Assert.True(differing <= allowed,
                $"{differing} of {result.Count} events differ from the original (allowed {allowed}), first: {first.Id}: {first.Rows?.FirstOrDefault()}");
            foreach (var witness in screens)
            {
                witness.Lines.ForEach(output.WriteLine);
                output.WriteLine($"  screen witness compared at {witness.Compared} events, {witness.Differing} differ{(witness.First is null ? "" : ", first " + witness.First)}");
                var allowedScreens = ScreenRatchets.GetValueOrDefault(stage, 0);
                Assert.True(witness.Differing <= allowedScreens, $"{witness.Differing} witnessed events differ from the original's screen (allowed {allowedScreens}), first: {witness.First}");
            }
        }
        finally
        {
            if (Directory.Exists(saves))
            {
                Directory.Delete(saves, true);
            }
        }
    }

    // ---- the plumbing, proved on synthetic packets built from the recorded-session stage 2 start (no original observation: these prove that the entry events run on the SDL game, not fidelity)

    private JsonObject? RunSynthetic(params (string Id, JsonObject Event)[] events)
    {
        var (c, reason) = PlaythroughCase.LoadPacket("playthrough/cr14-stage02-arena-bout2");
        if (c is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return null;
        }
        Assert.True(SDL_Init(InitVideo), "SDL video could not start");
        var previous = Environment.GetEnvironmentVariable("DSUN_SAVES");
        var saves = PlaythroughCase.PrivateSaveFolder("sdl-cr15-synthetic-saves", c.StartSave);
        try
        {
            var roster = TestInputs.FindByHash((string)c.Start["mutable_start_files"]!["CHARSAVE.GFF"]!["sha256"]!, "CHARSAVE.GFF");
            Assert.True(roster is not null, "the stage's roster file (CHARSAVE.GFF) is not at hand");
            File.Copy(roster!, Path.Combine(saves, "CHARSAVE.GFF"), true);
            Environment.SetEnvironmentVariable("DSUN_SAVES", saves);
            var request = JsonNode.Parse(File.ReadAllText(c.RequestPath))!.AsObject();
            var rows = new JsonArray();
            foreach (var (id, e) in events)
            {
                e["id"] = id;
                e["inputs"] = new JsonObject { ["acknowledgements"] = new JsonArray([.. Enumerable.Range(0, 24).Select(_ => (JsonNode)new JsonObject { ["before_answer"] = new JsonArray(), ["value"] = 1 })]) };
                rows.Add(new JsonObject { ["event"] = e, ["waits"] = new JsonArray() });
            }
            request["events"] = rows;
            var parsed = PlaythroughRequest.Parse(request);
            using var rig = SdlPlaythroughRig.Open(c, saves);
            rig.Cr12 = new SdlCr12Services(rig);
            rig.Cr12.Seed(rig.Play, c.Initial["interfaces"]!.AsObject());
            rig.Cr12.TakeModalAnswers();
            SceneFactsBefore = SceneFacts(rig.Play);
            var response = rig.Run(parsed);
            SceneFactsAfter = SceneFacts(rig.Play);
            ScenePlayed = rig.Cr12.LastScenePlayed;
            return response;
        }
        finally
        {
            Environment.SetEnvironmentVariable("DSUN_SAVES", previous);
        }
    }

    private bool ScenePlayed;

    private string SceneFactsBefore = "";
    private string SceneFactsAfter = "";

    // the world's scene state a story scene must give back: the region, the scene mode (1 running), whether the world runs, the world clock the frame clock moves, the party's place
    private static string SceneFacts(DarkSun.Host.Headless.Playthrough.PlaythroughSession play)
    {
        var world = play.Game.World;
        var actor = world.Actors.CachedPosition(world.Registers.SelectedActor);
        return $"region {world.Region} mode {world.SceneMode} enabled {world.WorldEnabled} clock {world.Engine.Animations.Clock} selected {world.Registers.SelectedActor} at {actor.X >> 4},{actor.Y >> 4}";
    }

    private static JsonObject Service(string name, params int[] arguments) => new()
    {
        ["type"] = "service",
        ["service"] = name,
        ["arguments"] = new JsonArray([.. arguments.Select(a => (JsonNode)JsonValue.Create(a)!)]),
    };

    private static JsonObject Frame(int ticks) => new() { ["type"] = "frame", ["ticks"] = ticks };

    private static string Status(JsonObject response, int index) => (string)response["events"]![index]!["status"]!;

    // region entry: the teleport service at region 42 (the start's own) and the tile of actor 0's cached position, then idle
    [Fact]
    public void Cr15RegionEntryPlumbing()
    {
        if (RunSynthetic(("cr15-rgn-entry", Service("party_tport", 42, 30, 12)), ("cr15-rgn-idle", Frame(32))) is not { } response)
        {
            return;
        }
        Assert.Equal("ran", Status(response, 0));
        Assert.Equal("ran", Status(response, 1));
        Assert.Equal(42, int.Parse((response["events"]![0]!["state"]!["region"] ?? response["initial"]!["region"])!.ToString()));
    }

    // music entry: the Music service with the bank the stage 2 recording witnessed
    [Fact]
    public void Cr15MusicEntryPlumbing()
    {
        if (RunSynthetic(("cr15-music-entry", Service("cr15_music", 1)), ("cr15-music-idle", Frame(16))) is not { } response)
        {
            return;
        }
        Assert.Equal("ran", Status(response, 0));
        Assert.Equal("ran", Status(response, 1));
    }

    // sound entry: the play-sound request with the stage's arguments (sound 0, the descriptor's default volume and pan words)
    [Fact]
    public void Cr16SoundEntryPlumbing()
    {
        if (RunSynthetic(("cr16-sound-entry", Service("cr16_sound", 0, 6000, 6001)), ("cr16-sound-idle", Frame(16))) is not { } response)
        {
            return;
        }
        Assert.Equal("ran", Status(response, 0));
        Assert.Equal("ran", Status(response, 1));
    }

    // fight entry: the GPL context of the arena's fight script (the recording's ability frame runs chunk 74 from 89, type 1 = GPL), through the ordinary gpl event
    [Fact]
    public void Cr15FightEntryPlumbing()
    {
        var fights = new List<string>();
        var previous = DarkSun.Core.Exercise.Observer; // chained and restored, as in the sweep stages
        DarkSun.Core.Exercise.Observer = (kind, what) =>
        {
            previous?.Invoke(kind, what);
            if (kind == "fight")
            {
                fights.Add(what);
            }
        };
        JsonObject? response;
        try
        {
            response = RunSynthetic(("cr15-fight-entry", new JsonObject { ["type"] = "gpl", ["chunk"] = 74, ["entry"] = 89 }));
        }
        finally
        {
            DarkSun.Core.Exercise.Observer = previous;
        }
        output.WriteLine("fights observed: " + string.Join(", ", fights));
        if (response is null)
        {
            return;
        }
        output.WriteLine($"fight entry: {Status(response, 0)} {(string?)response["events"]![0]!["reason"]}");
        Assert.Equal("ran", Status(response, 0));
        // the Fight opcode handler (exe 0xACFB) was reached in the recorded context (GPL 74); its effect on the projection is the stage's, not the plumbing's
        Assert.Contains("1:74", fights);
    }

    // scene entry: Movie.Run of the first scene of the cinematic file, hidden on the manual clock, with the CINE setup and teardown
    [Fact]
    public void Cr15SceneEntryPlumbing()
    {
        if (RunSynthetic(("cr15-scene-entry", Service("cr15_scene", 1, 0))) is not { } response)
        {
            return;
        }
        output.WriteLine($"scene entry: {Status(response, 0)} {(string?)response["events"]![0]!["reason"]}; Movie.Run played {ScenePlayed}");
        Assert.Equal("ran", Status(response, 0));
    }

    // Recorded-session synthetic scene stages (plumbing, not fidelity): scene 1 and a later scene of CINE.GFF each run the whole lifecycle on the SDL game, the world comes back running on the
    // same clock and the response's projection is well formed
    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public void Cr15SceneStagePlumbingSdl(int scene)
    {
        if (RunSynthetic(("cr15-scene-entry", Service("cr15_scene", scene, 0)), ("cr15-scene-idle", Frame(8))) is not { } response)
        {
            return;
        }
        output.WriteLine($"scene {scene}: {Status(response, 0)} {(string?)response["events"]![0]!["reason"]}; Movie.Run played {ScenePlayed}{Environment.NewLine}  before: {SceneFactsBefore}{Environment.NewLine}  after:  {SceneFactsAfter}");
        Assert.Equal("ran", Status(response, 0));
        Assert.Equal("ran", Status(response, 1));
        Assert.True(ScenePlayed);
        AssertSceneBoundary(response, SceneFactsBefore, SceneFactsAfter);
    }

    // the projection after a scene: the response keeps its shape (schema, initial state, one result per event), the delta of the scene event names no clock, and the facts agree
    internal static void AssertSceneBoundary(JsonObject response, string before, string after)
    {
        Assert.NotNull(response["initial"]);
        Assert.Equal(2, response["events"]!.AsArray().Count);
        var state = response["events"]![0]!["state"] as JsonObject;
        Assert.NotNull(state);
        Assert.False(state!.ContainsKey("clock"), "the scene event moved the world clock");
        // the clock moved only by the 8 ticks of the idle frame that followed the scene
        var clock = new System.Text.RegularExpressions.Regex(@" clock (\d+) ");
        Assert.Equal(int.Parse(clock.Match(before).Groups[1].Value) + 8, int.Parse(clock.Match(after).Groups[1].Value));
        Assert.Equal(clock.Replace(before, " clock # "), clock.Replace(after, " clock # "));
    }

    // a Fight entry carries its BindEventTile selector and event tile together: half of the pair is refused when the request is parsed
    [Fact]
    public void Cr15FightEntryNeedsSelectorAndTile()
    {
        var (c, _) = PlaythroughCase.LoadPacket("playthrough/cr14-stage02-arena-bout2");
        if (c is null)
        {
            return;
        }
        var request = JsonNode.Parse(File.ReadAllText(c.RequestPath))!.AsObject();
        foreach (var half in new[] { "native_event_tile_actor", "event_tile" })
        {
            var gpl = new JsonObject { ["id"] = "x", ["type"] = "gpl", ["chunk"] = 6, ["entry"] = 1814 };
            gpl[half] = half == "event_tile" ? new JsonArray(30, 62) : 0;
            request["events"] = new JsonArray(new JsonObject { ["event"] = gpl, ["waits"] = new JsonArray() });
            Assert.Throws<RequestRejectedException>(() => PlaythroughRequest.Parse(request));
        }
    }

    // an offset the vocabulary does not hold is refused loudly when the request is parsed
    [Fact]
    public void Cr15UnknownEntryIsRefused()
    {
        var (c, _) = PlaythroughCase.LoadPacket("playthrough/cr14-stage02-arena-bout2");
        if (c is null)
        {
            return;
        }
        var request = JsonNode.Parse(File.ReadAllText(c.RequestPath))!.AsObject();
        request["events"] = new JsonArray(new JsonObject { ["event"] = Service("cr15_unknown", 1).AsObject().Also(e => e["id"] = "x"), ["waits"] = new JsonArray() });
        Assert.Throws<RequestRejectedException>(() => PlaythroughRequest.Parse(request));
        request["service_definitions"]!.AsObject()["cr15_music"] = new JsonObject { ["file_offset"] = 0x1FB13, ["argument_words"] = 1 };
        request["events"] = new JsonArray();
        Assert.Throws<RequestRejectedException>(() => PlaythroughRequest.Parse(request));
    }
}

internal static class JsonObjectExtensions
{
    public static JsonObject Also(this JsonObject value, Action<JsonObject> change)
    {
        change(value);
        return value;
    }
}
