using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Host.Tests;

/// <summary>
/// The dialog guard: while a question is open the original has suspended the scene (sub_27B2A: the world, the animation resources and
/// the input mode off), and the string dialog's return resumes it (sub_856F5 / sub_27CC9). The words are the native table of
/// the maintainers' notes (not published) ("ReadText service entry / First GUI poll / ReadText returns").
/// </summary>
public sealed partial class EventLockstepV2Tests
{
    /// <summary>The words the native table records, in its order: DS:0BB6, 1F82, 11B8, 4C25, 11B2, 11B4.</summary>
    private static int[] Words(GameWorld world) =>
    [
        world.WorldEnabled ? 1 : 0, world.Engine.Animations.ResourcesEnabled ? 1 : 0, world.Engine.Input.UpdateMode, world.Engine.Input.ControlMode,
        world.TextWait ? 1 : 0, world.StringReady ? 1 : 0,
    ];

    private sealed class Dialog : ITextWindowInput
    {
        public Action? Open { get; set; }

        public void WaitForDismiss(TextWindow window) => Open?.Invoke();

        public int ChooseItem(TextWindow window)
        {
            Open?.Invoke();
            return 1;
        }

        public byte[] ReadLine(TextWindow window)
        {
            Open?.Invoke();
            return "Abc"u8.ToArray();
        }
    }

    private static (ScriptMachine Machine, GameWorld World, Dialog Input) DialogMachine(Setup s, byte[] script)
    {
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(s.Game, "GPLDATA.GFF")));
        var names = new WorldRegisters();
        var world = SavedWorld.Read(s.Bank, gpl, null, names, new LoggedScriptWorld(_ => { }));
        var input = new Dialog();
        var machine = new ScriptMachine(new PatchedLibrary(new ScriptLibrary(gpl), new Dictionary<int, byte[]> { [7001] = script }),
            new ScriptHost(names, world.Objects, new TextWindow(input), world, new BorlandRandom { State = 1 }.Next), SavedScriptVariables.Read(s.Bank));
        world.SceneMode = 1;
        world.Engine.Input.UpdateMode = 1;
        return (machine, world, input);
    }

    [Fact]
    public void InputStringDisablesTheWorldWhileItsQuestionIsOpenAndRestoresItOnReturn()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (machine, world, input) = DialogMachine(s, [0x42, 0x86, 2, 0x31]);
        int[]? open = null;
        input.Open = () => open = Words(world);
        Assert.Equal([1, 1, 1, 0, 0, 0], Words(world));              // ReadText service entry
        machine.Run(7001, 0, ScriptMachine.Gpl);
        Assert.Equal([0, 0, 0, 1, 1, 0], open!);                       // first GUI poll, after opening
        Assert.Equal([1, 1, 1, 1, 0, 1], Words(world));              // ReadText returns
        Assert.Equal((short)1, world.SceneMode);
    }

    [Fact]
    public void AMenuQuestionDisablesTheWorldAndOnlyTheTextCloseResumesIt()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (machine, world, input) = DialogMachine(s, [0x2B, 0x31]);            // Continue
        int[]? open = null;
        input.Open = () => open = Words(world);
        machine.Run(7001, 0, ScriptMachine.Gpl);
        Assert.Equal([0, 0, 0, 1, 1, 0], open!);
        // the answer ends the wait (sub_856C0: DS:11B2 = 0) but the scene stays suspended until sub_856F5, which the text "CLOSE" calls
        Assert.Equal([0, 0, 0, 1, 0, 0], Words(world));
        Assert.Equal((short)2, world.SceneMode);
        var text = new ScriptHost(new WorldRegisters(), world.Objects, new TextWindow(input), world, () => 0).Text;
        text.Print("CLOSE"u8, 0);
        Assert.Equal([1, 1, 1, 1, 0, 0], Words(world));
        Assert.Equal((short)1, world.SceneMode);
    }

    [Fact]
    public void WithSceneMode0TheDialogChangesNothingInTheWorld()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (machine, world, input) = DialogMachine(s, [0x42, 0x86, 2, 0x31]);
        world.SceneMode = 0;
        int[]? open = null;
        input.Open = () => open = Words(world);
        machine.Run(7001, 0, ScriptMachine.Gpl);
        Assert.Equal([1, 1, 1, 0, 1, 0], open!);                      // sub_27B2A returns at once when DS:0BC9 is 0
    }

    [Fact]
    public void TheSuspensionGivesUpTheAnimationCacheAndTheResumeLeavesItEmpty()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (_, world, _) = DialogMachine(s, [0x31]);
        var animations = world.Engine.Animations;
        // an actor on a cache slot becomes a deferred (negated resource) animation, the cache is emptied, and the resume only turns
        // the resources back on (they load again when the actors need them)
        var cache = new AnimationCache(new NoResources(), animations);
        var visible = world.Resolver.Visible;
        var actor = Enumerable.Range(0, visible.Count).Select(i => (int)visible.Owner(i)).First(o => o is >= 0 and < ActorTable.Capacity);
        var slot = cache.Acquire(1234);
        Assert.True(slot > 0);
        world.Actors.SetAnimation(actor, slot);
        world.SuspendScene();
        Assert.Equal(-1234, world.Actors.Animation(actor));
        Assert.Equal((0, 0), (cache.References(slot), cache.Resource(slot)));
        Assert.False(animations.ResourcesEnabled);
        world.ResumeScene();
        Assert.True(animations.ResourcesEnabled);
        Assert.Equal(-1234, world.Actors.Animation(actor));
    }

    private sealed class NoResources : IResourceSource
    {
        public byte[]? Read(ResourceKind kind, int resource) => kind == ResourceKind.Animation ? new byte[AnimationCache.HeaderSize + 8] : null;
    }

    [Fact]
    public void TheSceneDialogTwoModesRequestRunsBothFramesWithNoNestedScript()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        // the shape of oracle/contracts/events_v2/scene-dialog-two-modes.json: GPL 20:371 asks for a string, answered after two
        // frames (1 tick, then 2); the party save's idle script (the arena announcer) must not fire during the question
        var request = Request(s, 1, 63, true, ("dialog-two-modes", (20, 371), """{"strings":[{"value":"abc","before_answer":[{"ticks":1},{"ticks":2}]}]}"""));
        request["clock"]!["initial_palette_due"] = true;
        var (code, response) = Run(s, request, "dialog-two-modes");
        Assert.Equal(0, code);
        var e = Event(response!, 0);
        Assert.Equal("ran", (string)e["status"]!);
        Assert.Null(e["nested_scripts"]);
        var timing = Timing(response!, 0);
        Assert.Equal((63u, 66u, 2, 2), (Tick(timing["start_tick"]), Tick(timing["end_tick"]), Int(timing["scheduled_frames"]), Int(timing["completed_frames"])));
        // the callbacks ran with the world off: the tick-pending flag was never consumed, the palette flag stays
        Assert.Equal((1, 1), (Int(timing["end_tick_pending"]), Int(timing["end_palette_due"])));
        Assert.Equal(["strings", "strings"], timing["frames"]!.AsArray().Select(r => (string)r!["kind"]!));
        Assert.All(timing["frames"]!.AsArray(), r => Assert.Equal(1, Int(r!["completed"])));
    }
}
