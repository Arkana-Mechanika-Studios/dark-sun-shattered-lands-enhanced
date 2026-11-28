using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The GUI run loop (sub_3595C gui_run, matched C). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class GuiRunTests
{
    private sealed class Messages(params GuiMessage[] messages) : IGuiMessageSource
    {
        private readonly Queue<GuiMessage> _queue = new(messages);

        public GuiMessage Next() => _queue.Dequeue();
    }

    private static (GuiRun Run, ManagerRig Rig, GuiDispatcher Dispatcher) Create(params GuiMessage[] messages)
    {
        var rig = new ManagerRig();
        var dispatcher = new GuiDispatcher(rig.Windows, rig.KeyTarget);
        var services = new GuiManagerServices(rig.Windows, rig.KeyTarget, rig.Interaction, rig.ClipState, rig.Clips, rig.Draw, rig.Cursor, rig.Pointer, rig.Highlight, rig.Surfaces, rig.Font, rig.Errors, rig.Display, 319);
        return (new GuiRun(services, dispatcher, new Messages(messages), () => (150, 90)), rig, dispatcher);
    }

    [Fact]
    public void TheFirstCallStartsTheGuiAndModeTwoReturnsAtOnce()
    {
        var (run, rig, _) = Create();
        rig.Pointer.PressState = 3;

        Assert.Equal(0, run.Run(GuiRun.StartOnly));

        Assert.Equal((150, 90, 150, 90), (rig.Cursor.MouseX, rig.Cursor.MouseY, rig.Cursor.X, rig.Cursor.Y));
        Assert.Equal(0, rig.Pointer.PressState);
        Assert.Equal(["cursor-draw"], rig.Log);
        Assert.Equal(0x10, rig.Interaction.Flags);
    }

    [Fact]
    public void TheGuiIsStartedOnlyOnce()
    {
        var (run, rig, _) = Create();

        run.Run(GuiRun.StartOnly);
        rig.Cursor.X = 5;
        run.Run(GuiRun.StartOnly);

        Assert.Equal(5, rig.Cursor.X);
        Assert.Single(rig.Log);
    }

    [Fact]
    public void AnyOtherModeSetsTheErrorCodeAndAnswersMinusOne()
    {
        var (run, rig, _) = Create();

        Assert.Equal(-1, run.Run(7));

        Assert.Equal(GuiRun.BadModeCode, rig.Errors.Code);
        Assert.Equal(0x10, rig.Interaction.Flags);                 // the start was made first
    }

    [Fact]
    public void TheLoopDispatchesEachMessageUntilTheStopBitIsSet()
    {
        var (run, rig, dispatcher) = Create(GuiMessage.ControlPressed(5), GuiMessage.ControlPressed(6), GuiMessage.ControlPressed(7));
        var seen = new List<int>();
        dispatcher.SetGlobalHandler(message =>
        {
            seen.Add(message.ControlId);
            if (message.ControlId == 6)
            {
                rig.Interaction.Flags |= 0x20;
            }
            return 0;
        });

        Assert.Equal(0, run.Run(GuiRun.Loop));

        Assert.Equal([5, 6], seen);
        Assert.Equal(0x10, rig.Interaction.Flags);                 // the stop bit is cleared on the way out
        Assert.Equal(2, rig.Log.Count(l => l == "present"));
    }

    [Fact]
    public void ACloseMessageEndsTheLoopWithoutBeingDispatched()
    {
        var (run, rig, dispatcher) = Create(GuiMessage.CloseRequest().WithWord(1, 0));
        var calls = 0;
        dispatcher.SetGlobalHandler(_ => ++calls);

        Assert.Equal(0, run.Run(GuiRun.Loop));

        Assert.Equal(0, calls);
        Assert.DoesNotContain("present", rig.Log);
    }

    [Fact]
    public void ANonzeroAnswerOfTheDispatcherEndsTheLoopWithTheWaitsAnswerWhichIsZero()
    {
        var (run, _, dispatcher) = Create(GuiMessage.ControlPressed(5), GuiMessage.ControlPressed(6));
        dispatcher.SetGlobalHandler(_ => 9);

        Assert.Equal(0, run.Run(GuiRun.Loop));
    }
}
