using System.Reflection;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the combat input cases (oracle/contracts/combat, the maintainers' notes (not published) "GUI input and mode 5 targeting") against
/// <see cref="CombatCommands"/>, <see cref="Targeting"/>, <see cref="PowerGeometry"/> and <see cref="PsionicPermission"/>. The world is the lockstep party
/// save with the case's projected cells written from a checkpoint (<see cref="CombatInputWorld"/>); a step runs the C# function the original ran between
/// two checkpoints, and every modelled cell then equals the later checkpoint's. A cell the C# does not model must have been left unchanged by the original
/// (the fields that did change are reported, never counted as a pass). The clock is a recorded input, not a compared cell: these captures ran on the
/// running timer, not the manual clock.
/// </summary>
public sealed class CombatInputReplayTests(ITestOutputHelper output)
{
    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private (CombatInputCase? Case, string Folder, string Save) Open(string file)
    {
        var folder = GameDirectory.Locate();
        var save = Save();
        if (folder is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")))
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, the player's game is not at hand");
            return (null, "", "");
        }
        var (loaded, reason) = CombatInputCase.Load(file, folder, save);
        if (loaded is null)
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, {reason}");
        }
        return (loaded, folder, save ?? "");
    }

    /// <summary>A hit test (sub_30752) answering what the original's native call answered; a point it never tested has no object.</summary>
    private static Func<int, int, int?> RecordedHits(CombatInputCase c, List<string> assumed)
    {
        var hits = new Dictionary<(int, int), int>();
        foreach (var p in c.Root["controlled_preparations"]!.AsArray().Where(p => p!["function_file_offset"]!.GetValue<int>() == 154450))
        {
            var words = p!["argument_words"]!.AsArray();
            var returned = p["returned_ax"]!.GetValue<int>();
            hits[(words[2]!.GetValue<int>(), words[3]!.GetValue<int>())] = returned != 0 ? returned : -1;
        }
        return (x, y) =>
        {
            if (hits.TryGetValue((x, y), out var handle))
            {
                return handle == -1 ? null : handle;
            }
            assumed.Add($"({x},{y})");
            return null;
        };
    }

    // the recorded native result of a native hit test is the object's handle (native_hit_actor 1); "returned_ax" 1 is that handle, 0 means none
    private sealed class StopAfterCast : Exception;

    private sealed class RecordingHost(Action onRedraw) : ICombatHost
    {
        public void Pump() { }
        public void Redraw() => onRedraw();
        public void CenterOn(int actor) { }
        public int Menu(string title, IReadOnlyList<string> options) => 0;
        public void Message(string text) { }
        public void Sound(int id) { }
        public void Music(int id) { }
    }

    private sealed class RecordingCast(Func<Targeting.TargetingSession, bool> onCast) : ICastService
    {
        public bool Cast(Targeting.TargetingSession descriptor) => onCast(descriptor);
    }

    private void Compare(List<string> failures, string step, CombatInputWorld world, CombatInputCase c, int checkpoint, IEnumerable<string>? only = null,
        IEnumerable<string>? except = null)
    {
        var differences = world.Differences(c.States[checkpoint], only, except);
        output.WriteLine($"{step}: {(differences.Count == 0 ? $"all {world.Compared} modelled cells equal checkpoint " + checkpoint : differences.Count + " of " + world.Compared + " differ from checkpoint " + checkpoint)}");
        failures.AddRange(differences.Take(10).Select(d => $"{c.Name} {step}: {d}"));
    }

    private void Unchanged(CombatInputCase c, string step, int from, int to)
    {
        var changed = CombatInputWorld.Unmodelled(c.States[from], c.States[to]);
        output.WriteLine($"{step}: the original also changed, outside the C#'s model: {(changed.Count == 0 ? "nothing" : string.Join(", ", changed))}");
    }

    [Fact]
    public void ThePartyPsionicTargetingReplaysTheOriginalsPermissionLevelBeginPreviewAndClick()
    {
        var (c, folder, save) = Open("party-psionic-targeting.json");
        if (c is null)
        {
            return;
        }
        var failures = new List<string>();
        var start = c.Checkpoint("before_control_0x5ca10");
        var world = CombatInputWorld.Build(folder, save, c.States[start], c.Root["load_segment"]!.GetValue<int>());
        var game = world.World;
        var assumed = new List<string>();
        game.CombatInput.HitTest = RecordedHits(c, assumed);
        var preparations = c.Root["controlled_preparations"]!.AsArray();
        int Returned(string purpose) => preparations.First(p => p!["purpose"]!.GetValue<string>().StartsWith(purpose, StringComparison.Ordinal))!["returned_ax"]!.GetValue<int>();

        // 1. the psionic permission (0,3): sub_51DFA -> sub_66AE0 returned 1 and wrote nothing
        var permitted = game.Psionics.CanStart(0, 3);
        Assert.Equal(Returned("Native permission check") != 0, permitted);
        Compare(failures, "psionic permission (0,3)", world, c, c.Checkpoint("after_control_0x5ca10"));
        Unchanged(c, "psionic permission (0,3)", start, c.Checkpoint("after_control_0x5ca10"));

        // 2. the caster level (0,141): sub_89636 (PowerEffects.CasterLevel, internal) returned 0
        var level = new DarkSun.Core.World.Powers.PowerEffects(game).CasterLevel(0, 141);
        Assert.Equal(Returned("Obtain native caster level"), level);
        Compare(failures, "caster level (0,141)", world, c, c.Checkpoint("after_control_0x81b16"));

        // 3. begin (0,3003,141,0,level): sub_53005 -> sub_8BCF1 left cursor mode 5 and the descriptor
        game.Targeting.Begin(0, 3003, 141, 0, (byte)level);
        var begun = c.Checkpoint("after_control_0x84471");
        Compare(failures, "target begin", world, c, begun);
        Unchanged(c, "target begin", c.Checkpoint("before_control_0x84471"), begun);

        // 4. the preview entry (252,46) the idle pump made: sub_5300A -> sub_8B8CB moved the cursor cell and judged it
        var drawn = c.Checkpoint("combat_target_draw");
        var preview = c.Calls.First(x => x!["name"]!.GetValue<string>() == "combat_target_draw")!["argument_words"]!.AsArray();
        game.Targeting.Update(preview[0]!.GetValue<int>() + game.Engine.View.X, preview[1]!.GetValue<int>() + game.Engine.View.Y);
        var clicked = c.Checkpoint("world_cursor_action");
        Compare(failures, "target preview", world, c, clicked);
        Unchanged(c, "target preview", drawn, clicked);

        // 5. the press (150,97) the GUI delivered to the view callback: sub_53000 -> sub_8B820 chose the target and reached the execution
        var executed = c.Checkpoint("combat_target_execute");
        var atExecution = new List<string>();
        var atCast = new List<string>();
        var executionCells = 0;
        game.CombatHost = new RecordingHost(() =>
        {
            if (atExecution.Count == 0)
            {
                atExecution.AddRange(world.Differences(c.States[executed]));
                executionCells = world.Compared;
            }
        });
        game.Targeting.Caster = new RecordingCast(descriptor =>
        {
            // the cast engine (sub_7F9F5) is not ported: stop here. What the original did next is not claimed
            atCast.AddRange(world.Differences(c.States[c.Checkpoint("terminal_gui_preview_and_click")], only: ["turns", "mode", "input_actor", "current_actor", "cursor_mode"]));
            throw new StopAfterCast();
        });
        Assert.Throws<StopAfterCast>(() => game.CombatInput.LeftClick(150, 97));
        output.WriteLine($"mode 5 click (150,97): {(atExecution.Count == 0 ? $"all {executionCells} modelled cells equal checkpoint " + executed + " at the execution entry" : atExecution.Count + " differ")}");
        failures.AddRange(atExecution.Take(10).Select(d => $"mode 5 click at execution: {d}"));
        output.WriteLine($"cast entry: the hit marker and the input cells {(atCast.Count == 0 ? "equal the terminal checkpoint" : atCast.Count + " differ")}");
        failures.AddRange(atCast.Take(10).Select(d => $"cast entry: {d}"));
        Unchanged(c, "mode 5 click through the cast", executed, c.Checkpoint("terminal_gui_preview_and_click"));
        // the cast engine is not ported, but the cost table it debits is: the original's PSP fall (27 -> 22) is the cost of power 3 in 3FB9
        var terminal = c.States[c.Checkpoint("terminal_gui_preview_and_click")]["combat"]!.AsArray().First(r => r!["index"]!.GetValue<int>() == 0)!["psionic_points"]!.GetValue<int>();
        var before = c.States[executed]["combat"]!.AsArray().First(r => r!["index"]!.GetValue<int>() == 0)!["psionic_points"]!.GetValue<int>();
        Assert.Equal(before - terminal, game.CombatAi.Tables.SpecialCost(3));
        if (assumed.Count > 0)
        {
            output.WriteLine($"hit test: no native result was recorded at {string.Join(", ", assumed.Distinct())}; the C# was given no object there");
        }
        output.WriteLine("NOT REPLAYABLE: the cast (sub_7F9F5: the 5 PSP debit, the effect animation actor, the RNG), the callback's return and the turn's end "
            + "(the original did not return before the guard)");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void TheKeyboardHelperSub4015BIsTheBiosShiftState()
    {
        // the targeting and object-action checks read sub_4015B; its bytes are mov ah,2; int 16h; xor ah,ah; retf: the keyboard shift flags, not a random number
        if (GameDirectory.Locate() is not { } folder || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        var exe = TestInputs.ReadGameFile(Path.Combine(folder, "DSUN.EXE"));
        Assert.Equal("b402cd1632e4cb", Convert.ToHexStringLower(exe.AsSpan(0x3555B, 7)));
    }

    [Fact]
    public void TheNpcHostClickAttemptLeavesTheClickIgnoredAndTheStateUnchanged()
    {
        var (c, folder, save) = Open("npc-host-click-attempt.json");
        if (c is null)
        {
            return;
        }
        // the checkpoint before the press was dispatched (call 64) and the one after the release was dispatched (call 68)
        var before = c.Checkpoints.Select((x, i) => (x, i)).First(p => p.x!["call_sequence"]!.GetValue<int>() == 61).i;
        var after = c.Checkpoints.Select((x, i) => (x, i)).First(p => p.x!["call_sequence"]!.GetValue<int>() == 69).i;
        var world = CombatInputWorld.Build(folder, save, c.States[before], c.Root["load_segment"]!.GetValue<int>());
        var game = world.World;
        var inputActor = (short)game.CombatState.TurnActor;
        output.WriteLine($"state before the press: combat mode {game.Registers.Mode}, active actor {game.Engine.Input.CursorSource}, turn actor DS:4B75 {inputActor}, input mode {game.Engine.Input.UpdateMode}");
        Assert.False(game.CombatInput.AcceptsClicks());
        var press = game.CombatInput.LeftClick(160, 100);
        Assert.Equal(ClickResult.Ignored, press);
        // the press changed none of the cells the C# models (the original's frames moved actors; that is the frame pass, not the click)
        var failures = world.Differences(c.States[before]);
        failures.AddRange(world.Differences(c.States[after], except: ["actors"]));
        output.WriteLine($"ignored click (160,100): {(failures.Count == 0 ? "every modelled cell equals the checkpoint before and, but for the actors' frame work, the one after" : failures.Count + " differ")}");
        Unchanged(c, "ignored click window", before, after);
        output.WriteLine("NOT REPLAYABLE: the gate itself. The original dispatched the press as message kind 3 for window 0 (not kind 5 for window 1000 as the party case's "
            + "press), so the view callback sub_25F48 never ran; what rejected the press is the GUI layer's routing, which the C# does not model");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(10)));
    }
}
