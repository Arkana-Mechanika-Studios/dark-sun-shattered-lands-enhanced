using System.Text.Json.Nodes;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Host.Tests;

/// <summary>
/// A script started while another is paused at its question. The original's vm_run_gpl saves nothing of an outer script: it resets
/// the global stop, trace, context depth, IP slot, if and compare depths, installs its own context and clears only the stop flag
/// when it ends, so the outer script continues on whatever
/// state the nested one left. The machine's fields are those cells, so a nested Run clobbers them the same way.
/// </summary>
public sealed partial class EventLockstepV2Tests
{
    /// <summary>The party save's idle script (the arena announcer) replaced by the 3:68 script, which plays two sounds and ends.</summary>
    private static Action<GameWorld> SoundsInsteadOfTheAnnouncer => world =>
    {
        // the nested scripts need the world to run during the question: with the scene mode 0 the original's dialog does not suspend it (sub_27B2A returns)
        world.SceneMode = 0;
        world.Engine.Input.UpdateMode = 1;
        for (var slot = 0; slot < OrderTable.Slots; slot++)
        {
            if (world.Orders.Chunk(slot, visibility: false) != 0)
            {
                world.Orders.SetScript(slot, visibility: false, entry: 68, chunk: 3);
            }
        }
    };

    [Fact]
    public void ANestedScriptThatEndsLeavesTheOuterScriptOnTheStateItLeftNotItsOwn()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var answers = MenuAnswers("""{"value":1,"before_answer":[{"ticks":1},{"ticks":2}]}""");
        var (_, response) = Run(s, Request(s, 1, 100, true, ("m", Menu, answers)), "nested-ends", SoundsInsteadOfTheAnnouncer);
        var e = Event(response!, 0);
        var timing = Timing(response!, 0);
        // the frames ran the sounds script as a nested script while the question was open
        Assert.NotEmpty(e["nested_scripts"]!.AsArray());
        Assert.All(e["nested_scripts"]!.AsArray(), n =>
        {
            Assert.Equal((3, 68), (Int(n!["chunk"]), Int(n["entry"])));
            Assert.StartsWith("menu 0 frame", (string)n["during"]!, StringComparison.Ordinal);
        });
        // the first one began over the outer script (the menu script, chunk 12); it left chunk 3 loaded, which is what the next
        // frame's nested script finds as "the outer" chunk, because the original reloads nothing
        Assert.Equal([12, 3], e["nested_scripts"]!.AsArray().Select(n => Int(n!["outer_chunk"])));
        Assert.Contains("sound 36", e["services"]!.AsArray().Select(x => (string)x!));
        Assert.Equal((2, 2), (Int(timing["scheduled_frames"]), Int(timing["completed_frames"])));
        // the outer script's answer was delivered once and it never asked its second menu question (the immediate-answer run does, and
        // fails input exhausted there): its code after the question was lost to the nested run, which left its own IP on the shared ring
        // slot and its chunk loaded. Where the outer script ends up reading then is whatever those bytes are; here it runs off the end of
        // the sounds chunk's neighbour and stops fatal, as the original's arena reads would be garbage too.
        Assert.Equal(1, Int(timing["answers"]!["menu"]));
        Assert.NotEqual("input exhausted", (string)e["status"]!);
        Assert.Single(e["text"]!.AsArray());
    }

    // ---- the machine alone, on synthetic chunks

    private sealed class PatchedLibrary(IScriptLibrary inner, Dictionary<int, byte[]> chunks) : IScriptLibrary
    {
        public byte[]? Load(int chunk, int type) => type == ScriptMachine.Gpl && chunks.TryGetValue(chunk, out var bytes) ? bytes : inner.Load(chunk, type);
    }

    /// <summary>A text window input that runs an action when a question opens (the frames of an open question run scripts).</summary>
    private sealed class OnQuestion : ITextWindowInput
    {
        public Action? Open { get; set; }
        public Func<byte[]>? Line { get; set; }
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window)
        {
            Open?.Invoke();
            return 1;
        }

        public byte[] ReadLine(TextWindow window)
        {
            Open?.Invoke();
            return Line!();
        }
    }

    private static (ScriptMachine Machine, OnQuestion Input) Machine(Setup s, params (int Chunk, byte[] Code)[] chunks)
    {
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(s.Game, "GPLDATA.GFF")));
        var names = new WorldRegisters();
        var world = SavedWorld.Read(s.Bank, gpl, null, names, new LoggedScriptWorld(_ => { }));
        var input = new OnQuestion();
        var machine = new ScriptMachine(new PatchedLibrary(new ScriptLibrary(gpl), chunks.ToDictionary(c => c.Chunk, c => c.Code)),
            new ScriptHost(names, world.Objects, new TextWindow(input), world, new BorlandRandom { State = 1 }.Next), SavedScriptVariables.Read(s.Bank));
        return (machine, input);
    }

    private static byte[] Store(int word, int value) => [0x16, 0x00, (byte)value, 0x87, (byte)word];

    [Fact]
    public void ARunStartedInsideAQuestionOverwritesTheOuterContextAsTheOriginalsVmRunDoes()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        // outer 7001: word 10 = 1; Continue (a one-item menu: the question); word 11 = 2; ExitScript.   nested 7002: word 12 = 3; ExitScript
        byte[] outer = [.. Store(10, 1), 0x2B, .. Store(11, 2), 0x31];
        byte[] inner = [.. Store(12, 3), 0x31];
        var (machine, input) = Machine(s, (7001, outer), (7002, inner));
        var seen = new List<NestedRun>();
        machine.NestedRunStarted = seen.Add;
        input.Open = () =>
        {
            Assert.Equal(1, machine.RunDepth);
            machine.Run(7002, 0, ScriptMachine.Gpl);
            Assert.Equal(1, machine.RunDepth);
        };
        machine.Run(7001, 0, ScriptMachine.Gpl);

        Assert.Equal(0, machine.RunDepth);
        var run = Assert.Single(seen);
        // what the outer script had when the nested one began: chunk 7001 in context 1 at ring slot 1, just past the Continue opcode
        Assert.Equal(new NestedRun(7002, 0, ScriptMachine.Gpl, 7001, 1, 1, outer.Length - 1 - Store(11, 2).Length), run);
        var words = machine.Variables.GlobalWords;
        Assert.Equal((1, 3), (words[10], words[12]));
        // the nested run reset the context depth to 0 and left its own IP on the shared ring slot, so the outer script never reached
        // "word 11 = 2": it continued after the nested script's end
        Assert.Equal(0, words[11]);
        Assert.False(machine.Stopped);                       // only the stop flag is cleared, by the nested run and by the outer one
    }

    [Fact]
    public void ANestedRunDoesNotRestartTheInstructionCountOfTheOuterEvent()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        // the host's limit counts one event's instructions; a run nested in a question must not reset it
        byte[] outer = [0x2B, 0x31];
        byte[] inner = [.. Store(12, 3), .. Store(12, 4), 0x31];
        var (machine, input) = Machine(s, (7001, outer), (7002, inner));
        machine.InstructionLimit = 3;
        input.Open = () => machine.Run(7002, 0, ScriptMachine.Gpl);
        // the outer's Continue is instruction 1, the nested run's three instructions are 2..4: past the limit of 3
        Assert.Throws<ScriptLimitException>(() => machine.Run(7001, 0, ScriptMachine.Gpl));
    }

    [Fact]
    public void InputStringStoresIntoTheCellItNamedBeforeTheDialogOpened()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        // the dialog's frames run a nested script whose CopyText changes the parameter cells; the original read the destination before
        // the dialog (sub_7493D(ptr, 0x28)), so the line still lands in the cell ReadText named
        byte[] outer = [0x42, 0x86, 2, 0x31];
        byte[] inner = [0x0A, 0x86, 4, 0x86, 5, 0x31];
        var (machine, input) = Machine(s, (7001, outer), (7002, inner));
        input.Line = () => "Abc"u8.ToArray();
        input.Open = () => machine.Run(7002, 0, ScriptMachine.Gpl);
        machine.Run(7001, 0, ScriptMachine.Gpl);
        var cell = machine.Variables.GlobalStrings.AsSpan(2 * ScriptVariables.StringSize, 3);
        Assert.Equal("abc", System.Text.Encoding.Latin1.GetString(cell));
    }

    [Fact]
    public void AnExceptionInANestedRunLeavesTheRunDepthRight()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (machine, input) = Machine(s, (7001, [0x2B, 0x31]));
        input.Open = () => machine.Run(7999, 0, ScriptMachine.Gpl);                         // no such chunk: fatal
        Assert.Throws<ScriptFatalException>(() => machine.Run(7001, 0, ScriptMachine.Gpl));
        Assert.Equal(0, machine.RunDepth);
    }
}
