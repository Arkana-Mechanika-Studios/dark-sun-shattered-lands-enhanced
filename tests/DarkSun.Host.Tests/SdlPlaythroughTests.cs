using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Host.Sdl;
using Xunit;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The wired SDL game against the recording track's original recordings (the maintainers' notes (not published), the maintainers' notes (not published), the maintainers' notes (not published)): each recording is replayed through a hidden
/// GuiSession and GameSession with <see cref="WorldWindow.Attach"/> making the connections the real game makes (<see cref="SdlPlaythroughRig"/>: only the recording's inputs and the controlled
/// services reach it), and the full projection after the load and after every event is compared with the original's (the comparison PlaythroughLockstep's tests make) and with the headless host's
/// replay as a second reference. Differences are reported per event and projection family; the tests hold the measured numbers as ratchets.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed partial class SdlPlaythroughTests(ITestOutputHelper output)
{
    // the unfrozen recording's native timer ran before the capture boundary (PlaythroughReplayTests.Causes)
    private static Cause GameTime(int ahead) => new("load: game time", new(@"^(game_time|timed_clocks\[0\]\.value|vm\.names\.29|vm\.global_longs\[2\])$"),
        c => long.TryParse(c.Original, out var o) && long.TryParse(c.Actual, out var a) && o - a == ahead,
        $"the original's native timer ran {ahead} units before the captured load boundary of the unfrozen recording");

    /// <summary>What one recording's replay on the SDL game came to.</summary>
    internal sealed record Report(string Name, int Events, int Ran, string? FirstFailure, int DifferingEvents, string? FirstDifference, SortedDictionary<string, int> Families,
        int HeadlessDifferingEvents, string? FirstHeadlessDifference, int TimingDifferingEvents, string? FirstTimingDifference, int Frames, int Presented, int Sounds, int Acknowledgements, long Cells, string Wired);

    private static readonly Regex Family = new(@"^[a-z_]+");

    /// <summary>Replays a recording on the SDL game and holds the measured outcome: every event ran, the SDL game equals the headless host's replay at every event and the clock
    /// follows the original's, and no more than <paramref name="allowedDifferingEvents"/> events differ from the original (the ratchet; 0 where the recording is reproduced).</summary>
    private void Replay(string file, string set, IEnumerable<Cause> own, int allowedDifferingEvents)
    {
        var report = Play(file, set, own);
        if (report is null)
        {
            return;
        }
        Assert.True(report.Ran == report.Events, $"{report.Ran} of {report.Events} events ran: {report.FirstFailure}");
        Assert.True(report.DifferingEvents <= allowedDifferingEvents, $"{report.DifferingEvents} events differ from the original (allowed {allowedDifferingEvents}), first: {report.FirstDifference}");
        Assert.True(report.HeadlessDifferingEvents == 0, $"{report.HeadlessDifferingEvents} events differ from the headless host, first: {report.FirstHeadlessDifference}");
        Assert.True(report.TimingDifferingEvents == 0, $"{report.TimingDifferingEvents} events end on another tick than the original, first: {report.FirstTimingDifference}");
        // the product's screen really ran: frames of the main loop's iteration, the screen shown, sounds requested
        Assert.True(report.Frames > 0 && report.Presented > 0, "the window's frames drew and presented nothing");
    }

    private Report? Play(string file, string set, IEnumerable<Cause> own)
    {
        var (c, reason) = PlaythroughCase.Load(file, set);
        if (c is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return null;
        }
        return PlayCase(c, file, set, own);
    }

    /// <summary>Replays a loaded case. A recorded-session stage (<paramref name="cr12"/>) runs its interface services on the game's own interface and has no headless reference (the headless host has no windows).</summary>
    internal Report? PlayCase(PlaythroughCase c, string file, string set, IEnumerable<Cause> own, bool cr12 = false)
    {
        Assert.True(SDL_Init(InitVideo), "SDL video could not start");
        var previous = Environment.GetEnvironmentVariable("DSUN_SAVES");
        var sdlSaves = PlaythroughCase.PrivateSaveFolder("sdl-replay-" + set.Replace('/', '-') + "-saves", c.StartSave);
        var headlessSaves = cr12 ? sdlSaves : PlaythroughCase.PrivateSaveFolder("sdl-replay-" + set + "-headless-saves");
        try
        {
            var causes = own.Concat(PlaythroughReplayHarness.LoadPath).Concat(PlaythroughReplayHarness.Common).ToArray();
            var request = c.Request();
            // The recorded sessions: the roster file the stage starts with (mutable_start_files, bound by hash) is the player's CHARSAVE.GFF of the private folder, which the interface's roster reads
            if (cr12 && c.Start["mutable_start_files"]?["CHARSAVE.GFF"]?["sha256"] is { } rosterHash)
            {
                var roster = TestInputs.FindByHash((string)rosterHash!, "CHARSAVE.GFF");
                Assert.True(roster is not null, "the stage's roster file (CHARSAVE.GFF) is not at hand");
                File.Copy(roster!, Path.Combine(sdlSaves, "CHARSAVE.GFF"), true);
            }
            if (cr12)
            {
                Environment.SetEnvironmentVariable("DSUN_SAVES", sdlSaves);
            }
            var witness = ScreenWitness.Load(Path.GetDirectoryName(c.RequestPath)!);
            var soundWitness = SoundWitness.Load(Path.GetDirectoryName(c.RequestPath)!);
            using var rig = SdlPlaythroughRig.Open(c, sdlSaves, ScreenWitness.Pointer(witness));
            if (cr12)
            {
                rig.Cr12 = new SdlCr12Services(rig);
                rig.Cr12.Seed(rig.Play, c.Initial["interfaces"]!.AsObject());
                rig.Cr12.TakeModalAnswers();
            }
            // The recorded sessions: the packet's menu-io.json (dsun.cr14-native-save-io.v1) names the files the original's game menus wrote at each save and load event, by hash: the numbered save and the roster
            // the C# game has written in its private folder after that event are compared with them
            var menuIo = Path.Combine(Path.GetDirectoryName(c.RequestPath)!, "menu-io.json");
            var menuEntries = cr12 && File.Exists(menuIo) ? JsonNode.Parse(File.ReadAllText(menuIo))!["entries"]!.AsArray().ToDictionary(e => (string)e!["event_id"]!, e => e!.AsObject()) : [];
            MenuIoDifferences = 0;
            MenuIoCompared = 0;
            var banks = new Dictionary<string, int>();
            // the packet's screen witness (screen-witness.json, a newer sweep packet): the frame the host shows after each witnessed event against the original's displayed page and DAC
            Screens = null;
            if (witness is not null)
            {
                Screens = new ScreenWitnessReplay(rig.Gui, witness)
                {
                    CycleRanges = () => Enumerable.Range(0, DarkSun.Presentation.PaletteCycles.SlotCount).Select(slot => rig.Session.Cycles[slot])
                        .Where(c => (c.Flags & 3) == 3).Select(c => ((int)c.First, (int)c.Count)),
                    // the world drawn alone on a scratch canvas: its uncovered pixels are the tile holes (BUG (changed) sub_31D62-tile-hole-page-residue)
                    WorldCovered = () =>
                    {
                        var scratch = new DarkSun.Presentation.IndexedCanvas(ScreenWitness.Width, ScreenWitness.Height);
                        var view = rig.Session.World.Engine.View;
                        rig.Session.View.Draw(scratch, rig.Session.World, view.X, view.Y);
                        return scratch.Covered;
                    },
                };
                // the screen as the game shows it once the save is loaded: the window loop's first pass composes and presents the world through its palette
                rig.Window.Capture();
            }
            // the packet's sound witness (sound-witness.json): the music's messages on emulated time against the original's MPU-401 bursts
            Sounds = soundWitness is null ? null : new SoundWitnessReplay(soundWitness, rig.Sound.Device, rig.Midi, rig.Ail, rig.Clips, rig.Sound.ServiceQueue, rig.TimeDigital);
            // the music volume each options_open of the recording read from the AIL (AilCallLog.SequenceVolume): the playing volume byte of the options state after it
            if (cr12)
            {
                foreach (var row in c.Root["events"]!.AsArray())
                {
                    if ((string?)row!["event"]!["service"] == "options_open" && row["state"]?["interfaces"]?["options"]?["music_volume"] is { } volume)
                    {
                        rig.Ail.RelativeVolumes.Enqueue((int)volume);
                    }
                }
            }
            var actual = rig.Run(request, (id, _) =>
            {
                Sounds?.After(id);
                // what the host shows once the event has ended: with no window of the GUI active, the world window's pass (WorldWindow.Run: IdleStep, then the text host's
                // Show composes and presents); with one active (a character screen, a container, a menu), the page its display exchange presented last
                Screens?.After(id, () =>
                {
                    if (rig.Gui.Stack.Windows.Active is null)
                    {
                        rig.Window.Capture();
                    }
                });
                // the music slot (3D75, MusicDriver.Transition) after every event, for the comparison with the native audio observation
                banks[id] = rig.Sound.Engine.Music.Transition;
                if (menuEntries.TryGetValue(id, out var entry))
                {
                    foreach (var (name, expected) in entry["files"]!.AsObject())
                    {
                        var path = Path.Combine(sdlSaves, name);
                        var bytes = File.Exists(path) ? File.ReadAllBytes(path) : [];
                        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
                        var expectedHash = (string)expected!["sha256"]!;
                        MenuIoCompared++;
                        string verdict;
                        if (hash == expectedHash)
                        {
                            verdict = "byte-identical";
                        }
                        else
                        {
                            var original = TestInputs.FindByHash(expectedHash, name);
                            var why = original is null ? "the original's file is not at hand"
                                : name == "SAVE01.SAV" ? MenuIo.CompareSave(File.ReadAllBytes(original), bytes)
                                : MenuIo.CompareRosterHeader(File.ReadAllBytes(original), bytes);
                            verdict = why is null ? "equal except the declared residue" : "DIFFERENT: " + why;
                            MenuIoDifferences += why is null ? 0 : 1;
                        }
                        output.WriteLine($"  menu I/O {id} {name}: {verdict} (original {expectedHash[..12]}, C# {hash[..12]})");
                        // DSUN_MENUIO_DUMP=<folder under build/tmp>: keeps the file the C# game wrote (a diagnostic; the file is private, never committed)
                        if (Environment.GetEnvironmentVariable("DSUN_MENUIO_DUMP") is { Length: > 0 } dump && File.Exists(path))
                        {
                            Directory.CreateDirectory(dump);
                            File.Copy(path, Path.Combine(dump, id + "-" + name), true);
                        }
                    }
                }
            });
            // DSUN_SDLPLAY_DUMP=<folder under build/tmp>: keeps the SDL game's response (dsun.lockstep-playthrough-actual.v1, the schema oracle's comparison tools read) beside the recording's name
            if (Environment.GetEnvironmentVariable("DSUN_SDLPLAY_DUMP") is { Length: > 0 } dump)
            {
                Directory.CreateDirectory(dump);
                File.WriteAllText(Path.Combine(dump, Path.GetFileNameWithoutExtension(file) + "-sdl-actual.json"), actual.ToJsonString());
            }
            // the headless host has no windows: a recorded-session stage is compared with the original only (its headless reference is the SDL game itself)
            var headless = cr12 ? actual : PlaythroughLockstep.Execute(request, "", c.Open(headlessSaves));
            // DSUN_SDLPLAY_EVENTS=<from>-<to>: prints those events' services, waits and timing from the three runs (a diagnostic)
            if (Environment.GetEnvironmentVariable("DSUN_SDLPLAY_EVENTS") is { Length: > 0 } range && range.Split('-') is [var from, var to])
            {
                for (var i = int.Parse(from); i <= int.Parse(to) && i < actual["events"]!.AsArray().Count; i++)
                {
                    output.WriteLine($"-- event {i} {c.Root["events"]![i]!["event"]!["id"]}");
                    output.WriteLine("  original waits: " + c.Root["events"]![i]!["waits"]!.ToJsonString());
                    output.WriteLine("  headless waits: " + headless["events"]![i]!["waits"]!.ToJsonString());
                    output.WriteLine("  headless services: " + headless["events"]![i]!["services"]!.ToJsonString());
                    output.WriteLine("  SDL services: " + actual["events"]![i]!["services"]!.ToJsonString());
                    output.WriteLine("  original timing: " + c.Root["events"]![i]!["timing"]!.ToJsonString());
                    output.WriteLine("  SDL timing: " + actual["events"]![i]!["timing"]!.ToJsonString());
                }
            }
            AudioDifferences = CompareBanks(c, banks);
            if (Screens is not null)
            {
                Screens.Lines.ForEach(output.WriteLine);
                output.WriteLine($"  screen witness compared at {Screens.Compared} events, {Screens.Differing} differ, {Screens.CyclePhaseEvents} equal up to the colour-cycle phase, {Screens.HoleResidueEvents} up to the tile-hole residue{(Screens.First is null ? "" : ", first " + Screens.First)}");
            }
            if (Sounds is not null)
            {
                Sounds.Finish();
                Sounds.Lines.ForEach(output.WriteLine);
            }
            Trace = output.WriteLine;
            var report = Measure(file, c, actual, headless, causes, rig);
            Print(report);
            return report;
        }
        finally
        {
            if (cr12)
            {
                Environment.SetEnvironmentVariable("DSUN_SAVES", previous);
            }
            SDL_Quit();
            foreach (var folder in new[] { sdlSaves, headlessSaves })
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }
    }

    /// <summary>The screen witness of the last replay (null: the packet has none).</summary>
    internal ScreenWitnessReplay? Screens;

    /// <summary>The sound witness of the last replay (null: the packet has none).</summary>
    internal SoundWitnessReplay? Sounds;

    /// <summary>The files of the last replay's menu save and load events (recorded-session packets) compared with menu-io.json, and how many differ.</summary>
    internal int MenuIoCompared, MenuIoDifferences;

    private static Action<string>? Trace;

    private static Report Measure(string name, PlaythroughCase c, JsonObject actual, JsonObject headless, Cause[] causes, SdlPlaythroughRig rig)
    {
        var originalEvents = c.Root["events"]!.AsArray();
        var sdlEvents = actual["events"]!.AsArray();
        var headlessEvents = headless["events"]!.AsArray();
        Assert.Equal(originalEvents.Count, sdlEvents.Count);
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var families = new SortedDictionary<string, int>(StringComparer.Ordinal);
        long cells = 0;
        int ran = 0, differing = 0, headlessDiffering = 0, timingDiffering = 0;
        string? firstFailure = null, firstDifference = null, firstHeadless = null, firstTiming = null;

        void Count(List<string> rows, string at)
        {
            foreach (var row in rows)
            {
                var path = row[(row.IndexOf(' ') + 1)..];
                path = path[..path.IndexOf(':')];
                var family = Family.Match(path).Value;
                families[family] = families.GetValueOrDefault(family) + 1;
            }
        }

        var original = c.Initial.DeepClone().AsObject();
        var sdl = actual["initial"]!.DeepClone().AsObject();
        var other = headless["initial"]!.DeepClone().AsObject();
        var undeclared = new List<string>();
        cells += PlaythroughReplayHarness.Compare("<load>", original, sdl, causes, counts, undeclared);
        if (undeclared.Count > 0)
        {
            differing++;
            firstDifference = Summary(undeclared);
            Count(undeclared, "<load>");
        }
        var between = new List<string>();
        if (PlaythroughReplayHarness.Compare("<load>", other, sdl, [], new SortedDictionary<string, int>(), between) >= 0 && between.Count > 0)
        {
            headlessDiffering++;
            firstHeadless = "<load> " + Summary(between);
        }
        for (var i = 0; i < originalEvents.Count; i++)
        {
            var o = originalEvents[i]!.AsObject();
            var a = sdlEvents[i]!.AsObject();
            var id = (string)o["event"]!["id"]!;
            var status = (string?)a["status"];
            if (status == "ran")
            {
                ran++;
            }
            else
            {
                firstFailure ??= $"{id} (event {i}): {status} {a["reason"]}";
            }
            if (a["state"] is null)
            {
                // an event skipped after an earlier failure has no state
                continue;
            }
            original = PlaythroughReplayHarness.Expand(original, o["state"]!.AsObject());
            sdl = PlaythroughReplayHarness.Expand(sdl, a["state"]!.AsObject());
            other = PlaythroughReplayHarness.Expand(other, headlessEvents[i]!["state"]!.AsObject());
            undeclared.Clear();
            cells += PlaythroughReplayHarness.Compare(id, original, sdl, causes, counts, undeclared);
            if (!JsonNode.DeepEquals(o["unused_inputs"], a["unused_inputs"]))
            {
                undeclared.Add($"{id} unused_inputs: original {o["unused_inputs"]}, SDL {a["unused_inputs"]}");
            }
            if (undeclared.Count > 0)
            {
                differing++;
                firstDifference ??= $"{id} (event {i}): " + Summary(undeclared);
                Count(undeclared, id);
                // DSUN_SDLPLAY_ROWS=<prefix>: every differing event's cells whose path starts with the prefix ("" = all, "!interfaces" = all but the interface family), a diagnostic
                if (Environment.GetEnvironmentVariable("DSUN_SDLPLAY_ROWS") is { } filter)
                {
                    var keep = undeclared.Where(r => filter.StartsWith('!') ? !r[(r.IndexOf(' ') + 1)..].StartsWith(filter[1..], StringComparison.Ordinal) : r[(r.IndexOf(' ') + 1)..].StartsWith(filter, StringComparison.Ordinal)).ToList();
                    if (keep.Count > 0)
                    {
                        Trace?.Invoke($"-- {i} {id}: {keep.Count} cell(s)" + string.Concat(keep.Take(Environment.GetEnvironmentVariable("DSUN_SDLPLAY_CELLS") is { Length: > 0 } m ? int.Parse(m) : 8).Select(r => "\n    " + r)));
                    }
                }
            }
            between.Clear();
            PlaythroughReplayHarness.Compare(id, other, sdl, [], new SortedDictionary<string, int>(), between);
            if (between.Count > 0)
            {
                headlessDiffering++;
                firstHeadless ??= $"{id} (event {i}): " + Summary(between);
            }
            // the clock: the tick the event ended on, the pending flag and the answers it took, as the original's timing records them
            var timing = TimingDifference(o["timing"]!.AsObject(), a["timing"]!.AsObject());
            if (timing is not null)
            {
                timingDiffering++;
                firstTiming ??= $"{id} (event {i}): {timing}";
            }
        }
        return new Report(name, originalEvents.Count, ran, firstFailure, differing, firstDifference, families, headlessDiffering, firstHeadless, timingDiffering, firstTiming,
            rig.FramesRun, rig.FramesPresented, rig.SoundsPlayed, rig.ModalAcknowledgements, cells,
            $"text-window answers {rig.TextAnswers}, damage bubbles {rig.DamageBubbles}, turn icons {rig.TargetBubbles}");
    }

    // the end tick, the pending flag and the answers taken (the palette flag is the main loop's step, which the recorded idle callback does not make)
    private static string? TimingDifference(JsonObject original, JsonObject actual)
    {
        var rows = new List<string>();
        foreach (var key in new[] { "start_tick", "end_tick", "start_tick_pending", "end_tick_pending", "scheduled_frames", "completed_frames" })
        {
            if (!JsonNode.DeepEquals(original[key], actual[key]))
            {
                rows.Add($"{key} original {original[key]}, SDL {actual[key]}");
            }
        }
        if (!JsonNode.DeepEquals(original["answers"], actual["answers"]))
        {
            rows.Add($"answers original {original["answers"]}, SDL {actual["answers"]}");
        }
        return rows.Count == 0 ? null : string.Join("; ", rows);
    }

    private static string Summary(List<string> rows) => $"{rows.Count} cell(s): " + string.Join(" | ", rows.Take(Environment.GetEnvironmentVariable("DSUN_SDLPLAY_CELLS") is { Length: > 0 } n ? int.Parse(n) : 6));

    private void Print(Report r)
    {
        output.WriteLine($"{r.Name}: events ran {r.Ran} of {r.Events}; events differing from the original {r.DifferingEvents}; from the headless host {r.HeadlessDifferingEvents}; timing {r.TimingDifferingEvents}; cells compared {r.Cells}");
        output.WriteLine($"  main-loop frames {r.Frames}, screen presented {r.Presented}, sounds played {r.Sounds}, modal acknowledgements {r.Acknowledgements}, {r.Wired}");
        if (r.FirstFailure is not null)
        {
            output.WriteLine("  first failure: " + r.FirstFailure);
        }
        if (r.FirstDifference is not null)
        {
            output.WriteLine("  first difference: " + r.FirstDifference);
            output.WriteLine("  families: " + string.Join(", ", r.Families.Select(f => $"{f.Key} {f.Value}")));
        }
        if (r.FirstHeadlessDifference is not null)
        {
            output.WriteLine("  first difference from headless: " + r.FirstHeadlessDifference);
        }
        if (r.FirstTimingDifference is not null)
        {
            output.WriteLine("  first timing difference: " + r.FirstTimingDifference);
        }
    }

    /// <summary>The 26-event isolation of the Whitesands exit: the last event (the arrival in region 7) differs from the original in the party's route record and the formation direction
    /// on the headless host too (the SDL game and the headless host are equal at every event): a world difference, not the SDL host's (see the work report).</summary>
    [Fact]
    public void WhitesandsExitMatchesTheHeadlessHostAndTheOriginalUpToTheArrival() => Replay("whitesands-exit.json", "playthrough", [GameTime(22)], allowedDifferingEvents: 1);

    [Fact]
    public void PartySequenceFrozenLoadEqualsTheOriginal() => Replay("party-sequence-frozen-load.json", "playthrough", [], allowedDifferingEvents: 0);

    [Fact]
    public void PartySequenceEqualsTheOriginal() => Replay("party-sequence.json", "playthrough", [GameTime(23)], allowedDifferingEvents: 0);

    [Fact]
    public void PartyFirstBoutEqualsTheOriginal() => Replay("party-first-bout.json", "party_arena", [], allowedDifferingEvents: 0);

    [Fact]
    public void DesertSequenceEqualsTheOriginal() => Replay("desert-sequence.json", "overland_playthrough", [], allowedDifferingEvents: 0);
}
