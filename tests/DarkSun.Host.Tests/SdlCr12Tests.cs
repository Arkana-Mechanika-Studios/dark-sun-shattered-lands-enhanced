using System.Text.Json.Nodes;
using DarkSun.Host.Headless.Playthrough;
using Xunit;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// Recorded-session stages 2 to 4 (oracle/contracts/playthrough/cr12-stage2 .. cr12-stage4, the maintainers' notes (not published)) on the wired SDL game: each stage is replayed from its packet's start save
/// (the previous stage's private continuation save) through <see cref="SdlPlaythroughRig"/> with the recorded sessions' interface services (<see cref="SdlCr12Services"/>), and the full projection after every event,
/// the interface extension dsun.cr12-party-interfaces.v1 included, is compared with the original's. Each test holds the measured number of differing events as its ratchet.
/// </summary>
public sealed partial class SdlPlaythroughTests
{
    // the original's interpreter registers keep the boot script (MAS 99) until a script of the scene runs; the C# machine starts cold (the LoadPath cause, for every event that precedes the first script)
    private static readonly Cause BootScript = new("original process history: boot script until the first script runs",
        new(@"^vm\.(active_chunk|active_type|chunk_id|chunk_type|context_depth|in_script|ip_slot|ip_ring\[1\]|last_opcode|storage_dirty)$"),
        c => c.Actual == "0" && (int)c.OriginalState["vm"]!["chunk_id"]! == 99,
        "CAPTURE LIMITATION: the registers of the original's interpreter still hold the boot-time MAS 99 until the first script of the scene runs; the C# machine starts cold");

    // VM_STORAGE_DIRTY (377C:0000) is never reset once set, and the original's boot script left it set; the C# sets it only when a script of the scene stores to a local
    private static readonly Cause BootStorage = new("original process history: storage dirty flag set by the boot script",
        new(@"^vm\.storage_dirty$"), c => c.Original == "1" && c.Actual == "0",
        "CAPTURE LIMITATION: the flag is set by the original's boot-time script and never reset (ScriptMemory.LocalsChanged); the C# machine starts cold");

    // an effect object's fade event (kind 3) carries the object's handle and the group in its first two payload words; the other four of its twelve bytes are the caller's uninitialised stack
    private static readonly Cause FadePayload = new("timed event payload residue (fade of an effect object)",
        new(@"^timed_queues\[\d+\]\.records\[\d+\]\.payload_words\[[2-5]\]$"),
        c => c.Actual == "0" && IsKind(c, 3),
        "DIVERGENCE (original undefined behaviour): the fade event of an effect object (kind 3) gets two meaningful payload words (the object, its group); the other four are the caller's uninitialised stack where the C# holds zeros");

    private static bool IsKind(ReplayCell c, int kind)
    {
        var match = System.Text.RegularExpressions.Regex.Match(c.Path, @"^timed_queues\[(\d+)\]\.records\[(\d+)\]");
        var records = c.OriginalState["timed_queues"]![int.Parse(match.Groups[1].Value)]!["records"]!.AsArray();
        var at = int.Parse(match.Groups[2].Value);
        return at < records.Count && (int)records[at]!["kind"]! == kind;
    }

    /// <summary>The events whose music slot (MusicDriver.Transition, the byte 4356:3D75) differs from the packet's audio.json observation (boundaries[].after.state.bank) after the event, in the last replay.</summary>
    internal int AudioDifferences;

    /// <summary>The first such difference, or null.</summary>
    internal string? FirstAudioDifference;

    // dsun.cr12-native-audio.v1: the native game's logical audio state at the end of every event; a packet without audio.json (or a boundary without a bank) compares nothing
    private int CompareBanks(PlaythroughCase c, Dictionary<string, int> banks)
    {
        FirstAudioDifference = null;
        var path = Path.Combine(Path.GetDirectoryName(c.RequestPath)!, "audio.json");
        if (!File.Exists(path))
        {
            return 0;
        }
        var differing = 0;
        var compared = 0;
        foreach (var boundary in JsonNode.Parse(File.ReadAllText(path))!["boundaries"]!.AsArray())
        {
            var id = (string)boundary!["event_id"]!;
            if ((string?)boundary["status"] != "ran" || boundary["after"]?["state"]?["bank"] is not { } bank || !banks.TryGetValue(id, out var actual))
            {
                continue;
            }
            compared++;
            if (actual != (int)bank)
            {
                differing++;
                FirstAudioDifference ??= $"{id}: music slot original {(int)bank}, C# {actual}";
            }
        }
        output.WriteLine($"  music slot (3D75) compared at {compared} events, {differing} differ{(FirstAudioDifference is null ? "" : ", first " + FirstAudioDifference)}");
        return differing;
    }

    // the witnessed events whose frame (page or palette) a packet's screen-witness.json may still disagree with; a packet not listed must show the original's frames (each nonzero value needs its cause)
    // the bursts of the music's messages a packet's sound-witness.json may still disagree with (the recorder (not published)); a packet not listed must send what the original sent
    internal static readonly Dictionary<string, int> SoundRatchets = new()
    {
    };

    internal static readonly Dictionary<string, int> ScreenRatchets = new()
    {
        // every frame of a world view with a tile's transparent pixel (region 41's tiles 116 and 121 at screen x 312 or 280) is compared up to that pixel: the original shows what its page held
        // there before (BUG (changed) sub_31D62-tile-hole-page-residue), the C# its cleared 0; ScreenWitnessReplay.HoleResidue accepts a page that equals the original's once the pixels no
        // draw covered get one colour, and counts it (2026-11-25, the x4 recordings: colours 48, 102 and 254 seen)
        // the arrival's own event: the rebuild sub_27F55 takes the pointer off (sub_3988F) until the next frame's display exchange (GameSession.RegionCursorOff), as in rgn1e-walls-x2
        // and regen02-tport04-x2, which replay equal; region 255 differs (rgnff-x4 below)
        // the combat highlight (fights; "highlight" below): at some turns the original shows an actor in one colour (its side's: 0x2D for the party, 0x18 for foes). The hover
        // highlight sub_28D26(actor) toggles it (on, off, on: matched C, HoverHighlight) and the scene draw sub_30A0C draws the actor DS:0BCB through the table 38BB:0004 while
        // DS:0BCD is 0. The callers in combat are pick_next_actor sub_61C96 (three calls unless the flag byte of combat record number <handle> has 0x20: creatures pass too, by the
        // handle-indexed read), the turn focus sub_290D6 (three calls for a party member) and cycle_target sub_64D88 (one); a party turn makes six calls and ends with it off, a
        // creature's three and ends with it on. Modelled with all three callers and the picture kept while the actor's sprite is unchanged (tried 2026-11-25): gpl006 replays equal,
        // but gpl104-x4 shows the creature in colour at 42 events where the original's turn after it took the picture away, so the original's repaint of the highlighted actor
        // (the off call's redraw of the marked rectangle sub_3176C / sub_2F51A, or the changed rectangles of the update pass) is not reproduced. Not modelled: the C# shows no highlight
        ["gpl006-x2"] = 2,
        // the fights re-recorded with the screen witness (the x4 recordings), by cause (build/tmp/witness4/classify.py over the DSUN_WITNESS_DUMP frames):
        //   highlight: the combat highlight above, original only (frame and attack events in pairs);
        //   plate: the name plate (sub_2962B, drawn by sub_29908 on the original's redraws) shows the party member it was last drawn for in the original, the current active actor
        //     (DS:4979, a creature's "???/???") in the C#, whose composition draws the interface panels every frame; and creatures placed at a fight's start are on the C#'s first
        //     frame before the original's redraw paints them (gpl058 0003, gpl148 0001). Not modelled (the original repaints changed rectangles only);
        //   defeat: the last frame of a defeat that runs GPL 74 (gpl041, gpl049, gpl058, gpl094, gpl114): the original's palette is being faded to entry 0's colour (95 to 161
        //     entries there) with the pointer off the page, the C#'s hidden replay shows the region palette and the wait cursor. Not traced (the fade's routine and step count)
        ["gpl114-x4"] = 3,      // highlight 2, defeat 1
        ["gpl104-x4"] = 8,      // highlight 8 (two with the plate)
        ["gpl194-x4"] = 6,      // plate 4 (one with cycled entries 12-15 and 225-230 off by more than a rotation), highlight 2
        ["gpl049-x4"] = 3,      // highlight 2, defeat 1
        ["gpl058-x4"] = 4,      // creatures not painted yet 1, highlight 2, defeat 1
        ["gpl094-x4"] = 1,      // defeat 1
        ["gpl148-x4"] = 8,      // plate 6 (one with creatures not painted yet), highlight 3 (one with the plate), cycled entries
        ["gpl041-x4"] = 5,      // highlight 4, defeat 1
        ["gpl062-x4"] = 2,      // highlight 2
        ["gpl164-x4"] = 2,      // plate 1, defeat 1
        ["gpl154-ai-x4"] = 2,   // plate with a creature not painted yet 1, defeat 1 (its statistics screen replays equal since the lower row presses 3781:0369)
        // gpl162-x4: plate 2, defeat 1, and 12 frames (0006..0019) while the view scrolls where the static brazier object at a wall row's edge has its pedestal's foot (a 7 x 4
        // piece) in front of the wall in the original and behind it in the C# (WorldRenderer.DrawScene's order of a static object's record against the walls of the row below; the
        // C# makes the object's actor only for the draw, the original turns it into an actor when it first comes into view, sub_2F087). Not traced
        ["gpl162-x4"] = 15,
        ["gpl091-posttalk-ai-x4"] = 3,   // plate 2 (one with a static tree object the original has not painted yet), defeat 1
        // the script's event in mode presents: the menu's flashes now run in the replay (TextWindowHost.ChooseItem runs Finish for a replayed answer: 3 x (pressed, released) per choice,
        // the original's sequence), but between the first text's dismissal and the next text with its menu the original shows a frame of the world without the windows, which the
        // C# does not, and the frame before each choice's flashes differs (29 shown frames, C# 25; DSUN_WITNESS_DUMP writes both sequences); the end frame and every menu frame are
        // equal. Not traced (which close the original makes between the two texts)
        ["cr16-gpl168-x2"] = 1,
        // the cold-start creation (27 of 29 events). Fixed from it (2026-11-25): the sheet's two markers (sub_6EAC1: the alignment and hit points rectangles, y unmoved), the chosen-class
        // mark (its y table at 38D4:0199) and the race picture's backup area (0, 0)-(90, 112). Still open: the statistics screen's name box ink (original colour 0x2F, the C# GUI colour
        // slot 5 = 0xFE), the creation screen after the picture steps (the original's page still shows the sheet, the class buttons and the disciplines' title of the character before
        // the steps when the callback returns: a deferred display), the discipline mark, the statistics screen after an accept (the original clears the screen around it to black; the
        // C# keeps the creation screen there) and the opening scenes (the hidden replay plays no movie)
        ["creation-halfling-cleric-x2"] = 27,
        // the description window (WIND 15503) closed over the scene: the original repaints nothing where it was (BUG (changed) sub_92316-description-close-leaves-window), so its text
        // stays on the page at the close and the three idle frames (actors walk through it); the C# composes the scene
        ["cr16-wind15503-x4"] = 4,
        // the action menu (WIND 15500) after the first click on its body control 0x3B60: the original shows the INFO button in its light state (the text 0x2F on the button's face),
        // the C# in its plain state; the close and the idle frames are equal. Not traced (which state the click's enter or press gives the button)
        ["cr16-wind15500-x4"] = 1,
        // the button menu's smaller window (WIND 14001, free memory 0x2000 inside sub_5F6F0) answered with its cancel over the command bar: the state is equal at every event, the
        // frame after the popup closed is not (132 pixels): the original shows the HUD's top-left button (13..35, 12..23) in its grey frame (index 23 where the C# draws the cycled
        // colours 240..248) and a clean pointer at (210, 114), where the C# pointer's save-under holds a piece of that button's coloured frame. The bar's close and the idle frames are
        // equal. Not traced: the popup's tail in sub_5F861 (the draw hook swap sub_79C69 / sub_79C49 and the redraw sub_7BA9D) is the host's (replaced.csv)
        ["cr16-wind14001-m4"] = 1,
        // a story scene (scene 1, mode presents): the end frame is equal (the wait cursor the scene window's opener chose, GameSession.SceneWindowOpened; the tile holes), but the shown
        // frames are not: the original's display exchanges show the cleared page of the teardown and then the world (3 frames), the C#'s movie host presents the cleared page and
        // the movie's frames through its own display, outside the stack screen the witness observes (1 frame). Not modelled (which page the teardown's sub_3595C(2) exchange shows)
        ["scene01-x4"] = 1,
        // region 255 entered from region 42: at every event the original's palette has 128 entries (12..254) at entry 0's colour (26, 21, 29), a fade to entry 0 part done, as the
        // defeats' last frames (above), and the arrival frame shows the pointer (the C# takes it off as for any rebuild); the C# keeps the region palette; the pages are equal at the
        // idle frames. Not traced (the fade's routine, and why region 255's palette is not loaded over it)
        ["rgnff-x4"] = 8,
        // GPL 62's second idle frame: the active actor (DS:4979) is a creature here (handle above 4), and the C# composition draws the interface panels every frame, so its name plate
        // ("???/???", sub_2962B) is on the screen; the original draws the panels only when something asks for them (the hover highlight's redraw sub_29908, a turn focus), which
        // nothing did in that frame, so its page has no plate. The hover pump itself runs only in combat in the original's mode 1 (WorldUpdate.HoverPump). Not modelled (the
        // original's redraw of the panels on demand; the C# host composes whole frames)
        ["cr16-gpl062-x4"] = 1,
    };

    private void ReplayCr12(int stage, int allowedDifferingEvents) => ReplayPacket($"playthrough/cr12-stage{stage}", $"cr12-stage{stage}", allowedDifferingEvents);

    // the events whose music slot (MusicDriver.Transition) a packet's native audio.json may still disagree with (the ratchet, measured when the packet landed); a packet not listed must agree
    private static readonly Dictionary<string, int> AudioRatchets = new()
    {
    };

    private void ReplayPacket(string set, string name, int allowedDifferingEvents, int expectedMenuIoFiles = 0)
    {
        var (c, reason) = PlaythroughCase.LoadPacket(set);
        if (c is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        var report = PlayCase(c, name, set, [BootScript, BootStorage, FadePayload, UnsetPlanDestination], cr12: true);
        Assert.True(report!.Ran == report.Events, $"{report.Ran} of {report.Events} events ran: {report.FirstFailure}");
        Assert.True(report.DifferingEvents <= allowedDifferingEvents, $"{report.DifferingEvents} events differ from the original (allowed {allowedDifferingEvents}), first: {report.FirstDifference}");
        // the music slot after every event equals the native audio observation's bank (byte 4356:3D75)
        var allowedAudio = AudioRatchets.GetValueOrDefault(name, 0);
        Assert.True(AudioDifferences <= allowedAudio, $"{AudioDifferences} events differ from the original's music slot (allowed {allowedAudio}), first: {FirstAudioDifference}");
        // the screen witness (screen-witness.json): the frame the host shows after every witnessed event equals the original's displayed page and DAC, up to the stage's pixel ratchet
        // the sound witness (sound-witness.json): the C# music's bursts equal the original's MPU-401 bursts, up to the stage's ratchet
        var allowedSounds = SoundRatchets.GetValueOrDefault(name, 0);
        Assert.True((Sounds?.Differing ?? 0) <= allowedSounds, $"{Sounds?.Differing} of {Sounds?.Compared} sound bursts differ from the original's (allowed {allowedSounds}), first: {Sounds?.First}");
        var allowedScreens = ScreenRatchets.GetValueOrDefault(name, 0);
        Assert.True((Screens?.Differing ?? 0) <= allowedScreens, $"{Screens?.Differing} witnessed events differ from the original's screen (allowed {allowedScreens}), first: {Screens?.First}");
        // The recorded sessions: every file the original's game menus wrote (menu-io.json) is written byte for byte by the C# game
        Assert.True(MenuIoCompared == expectedMenuIoFiles, $"{MenuIoCompared} menu I/O files compared, expected {expectedMenuIoFiles}");
        Assert.True(MenuIoDifferences == 0, $"{MenuIoDifferences} of {MenuIoCompared} files written by the game's menus differ from menu-io.json");
    }

    [Fact]
    public void Cr12StageTwoArenaVictoryAndExit() => ReplayCr12(2, 0);   // equal to the original at every event (new_round dispatches the due timed events, so the expired sleep of creature 44 is gone)

    [Fact]
    public void Cr12StageThreeTravelLevelsAndItemUse() => ReplayCr12(3, 0);   // equal to the original at every event

    [Fact]
    public void Cr12StageFourSaveAndLoadInPlace() => ReplayCr12(4, 0);   // equal to the original at every event

    // Recorded-session stage 1 (oracle/contracts/playthrough/cr14-stage01-arena-return, the maintainers' notes (not published)): the pens escort, the next-bout door request, the arena re-entry, then a save / restart / load through the game's menus
    [Fact]
    public void Cr14StageOneArenaReturn() => ReplayPacket("playthrough/cr14-stage01-arena-return", "cr14-stage01-arena-return", 0, expectedMenuIoFiles: 6);

    // Recorded-session stage 2 (oracle/contracts/playthrough/cr14-stage02-arena-bout2): the second arena bout, two menu saves, the return to region 41
    [Fact]
    public void Cr14StageTwoArenaBout2() => ReplayPacket("playthrough/cr14-stage02-arena-bout2", "cr14-stage02-arena-bout2", 0, expectedMenuIoFiles: 4);

    // Recorded-session full playthrough, stage 1 (oracle/contracts/playthrough/cr14-stage01-bout1, the recorder (not published)): the new party's options (animations off, Easy),
    // computer control for all four, the show fight, the first bout won under computer control, the exit, the guard's escort to the pens and a menu save
    [Fact]
    public void Cr14PlaythroughStageOneFirstBout() => ReplayPacket("playthrough/cr14-stage01-bout1", "cr14-stage01-bout1", 0, expectedMenuIoFiles: 2);

    // Recorded-session full playthrough, stage 2 (oracle/contracts/playthrough/cr14-stage02-bout2): into the pens, rest, the guard's summons and escort to the arena, the second bout
    // under computer control, the exit, the escort back and a menu save
    [Fact]
    public void Cr14PlaythroughStageTwoSecondBout() => ReplayPacket("playthrough/cr14-stage02-bout2", "cr14-stage02-bout2", 0, expectedMenuIoFiles: 2);

    // Recorded-session full playthrough, stage 3 (oracle/contracts/playthrough/cr14-stage03-bout3): the pens, rest, the summons, the third bout, the escort back and a menu save
    [Fact]
    public void Cr14PlaythroughStageThreeThirdBout() => ReplayPacket("playthrough/cr14-stage03-bout3", "cr14-stage03-bout3", 0, expectedMenuIoFiles: 2);

    // Recorded-session full playthrough, stage 4 (oracle/contracts/playthrough/cr14-stage04-escape-pact): the talk with the prisoner that makes the escape pact (gf499), the walk to the main door, a menu save
    [Fact]
    public void Cr14PlaythroughStageFourEscapePact() => ReplayPacket("playthrough/cr14-stage04-escape-pact", "cr14-stage04-escape-pact", 0, expectedMenuIoFiles: 2);

    // Recorded-session full playthrough, stage 5 (oracle/contracts/playthrough/cr14-stage05-alarm-fight): the knock, the guard's menu, the alarm fight (gf20) won under
    // computer control, a menu save
    [Fact]
    public void Cr14PlaythroughStageFiveAlarmFight() => ReplayPacket("playthrough/cr14-stage05-alarm-fight", "cr14-stage05-alarm-fight", 0, expectedMenuIoFiles: 2);

    // Recorded-session full playthrough, stage 6 (oracle/contracts/playthrough/cr14-stage06-grate): the walk west across region 41 to the sewer grate, the grate's menu
    // (rip it open), into region 40 at (115,90), a menu save
    [Fact]
    public void Cr14PlaythroughStageSixGrate() => ReplayPacket("playthrough/cr14-stage06-grate", "cr14-stage06-grate", 0, expectedMenuIoFiles: 2);

    // Recorded-session full playthrough, stage 7 (oracle/contracts/playthrough/cr14-stage07-sewer-door): the Tari toll answered with a threat, the walk west to the key
    // lying by the wall (82,92), its use (GPL 124 unlocks the door 1135), through the door to (90,86), a menu save
    [Fact]
    public void Cr14PlaythroughStageSevenSewerDoor() => ReplayPacket("playthrough/cr14-stage07-sewer-door", "cr14-stage07-sewer-door", 0, expectedMenuIoFiles: 2);

    // Recorded-session full playthrough, stage 8 (oracle/contracts/playthrough/cr14-stage08-sewer-walk): from the door north and west round the closed doors of region 40,
    // a fight won under computer control at (16,30) (the third member falls), a menu save
    // OPEN (ratchet 2): at event 227 (ch3e-walk-0228) the original gives the approaching creature 25 (template 156, one pixel inside the view's left margin as the
    // view scrolls left) its bitmap slot a frame before the C# does (the scroll redraw's strip, CameraScroll.Redraw "continuing", is the suspect); two events differ
    [Fact]
    public void Cr14PlaythroughStageEightSewerWalk() => ReplayPacket("playthrough/cr14-stage08-sewer-walk", "cr14-stage08-sewer-walk", 2, expectedMenuIoFiles: 2);

    [Fact]
    public void Cr14PlaythroughStageNineAmbushes() => ReplayPacket("playthrough/cr14-stage09-ambushes", "cr14-stage09-ambushes", 0, expectedMenuIoFiles: 2);

    // the region's exit challenge is answered with the word the script holds in local string 0 ({"local_string": 0}), read from the player's copy on both sides.
    [Fact]
    public void Cr14PlaythroughStageTenChallenge() => ReplayPacket("playthrough/cr14-stage10-challenge", "cr14-stage10-challenge", 0, expectedMenuIoFiles: 2);

    // Recorded-session full playthrough, stage 11 (oracle/contracts/playthrough/cr14-stage11-gate): north and east across region 38, the guard's fight near (75,8) won
    // under computer control, the bone gate opened with a look-click, the north exit's question answered yes, into region 10 at (34,94), a menu save
    [Fact]
    public void Cr14PlaythroughStageElevenGate() => ReplayPacket("playthrough/cr14-stage11-gate", "cr14-stage11-gate", 0, expectedMenuIoFiles: 2);
}
