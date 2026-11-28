using DarkSun.Core.Frontend;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The message window (sub_5FCAE, read from the disassembly; its callback and closer are PopupWindowsTests'). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class MessageWindowTests
{
    private const int KeyEnter = 0x1C0D;
    private const int Idle = 3;

    private sealed class Frame : IPartyPresentation
    {
        public List<string> Drawn { get; } = [];

        public void DrawInterfaceBitmap(int number, int x, int y, int mode) => Drawn.Add($"{number} at {x},{y} mode {mode}");
    }

    private sealed class Run
    {
        public EffectScreenOpenerTests.Rig Rig { get; } = new();

        public Frame Frame { get; } = new();

        public PopupWindows Popups { get; private set; } = null!;

        public MessageWindow Window { get; private set; } = null!;

        public List<string> Log { get; } = [];

        public List<(short Scene, short Countdown, short Suspended)> Seen { get; } = [];

        public Queue<GuiMessage> Script { get; } = new();

        public Action? BeforeFirstPoll { get; set; }

        public Run(params GuiMessage[] script)
        {
            Rig.World.PartyPresentation = Frame;
            Rig.World.InterfaceData = ExecutableRig.Data();
            Popups = new PopupWindows(Rig.World, Rig.Manager.Manager, Rig.Dispatcher, Rig.Manager.Display, _ => { });
            foreach (var message in script)
            {
                Script.Enqueue(message);
            }
            Window = new MessageWindow(Rig.World, Rig.Services, Popups, Poll) { Hold = () => Log.Add("hold"), Release = () => Log.Add("release") };
        }

        private int Poll(GuiOpenWindow? filter, out GuiMessage message)
        {
            BeforeFirstPoll?.Invoke();
            BeforeFirstPoll = null;
            Seen.Add((Rig.World.SceneMode, Popups.Countdown, Popups.MessageSuspendedScene));
            message = Script.Dequeue();
            return 0;
        }
    }

    [Fact]
    public void TheWindowOpensAtItsPlaceWithTheMessageCallbackTheFrameAndTheTextAndGoesWithAKey()
    {
        var run = new Run(GuiMessage.KeyPressed(KeyEnter));

        run.Window.Show("Hello there");

        Assert.Equal(["2905 66,90"], run.Rig.Opened);
        Assert.Equal(run.Popups.MessageCallback, run.Rig.Window.MessageCallback);
        Assert.Equal(["14 at 66,90 mode 0"], run.Frame.Drawn);
        Assert.Contains(run.Rig.Canvas.Log, entry => entry.Contains("HELLO THERE"));
        Assert.Null(run.Popups.Message);
        Assert.Equal(0, run.Popups.Countdown);
    }

    [Fact]
    public void TheSceneIsSuspendedWhileTheMessageIsUpAndResumedAfterIt()
    {
        var run = new Run(GuiMessage.KeyPressed(KeyEnter));

        run.Window.Show("x");

        // the one poll saw the scene suspended (mode 2), the cell that says the window did it, and the countdown at its start
        Assert.Equal([(2, MessageWindow.CountdownStart, 1)], run.Seen.Select(s => ((int)s.Scene, s.Countdown, s.Suspended)).Select(s => ((short)s.Item1, s.Item2, (short)s.Item3)));
        Assert.Equal(1, run.Rig.World.SceneMode);
        Assert.Equal(0, run.Popups.MessageSuspendedScene);
    }

    [Fact]
    public void ASceneThatIsSuspendedAlreadyIsLeftSuspended()
    {
        var run = new Run(GuiMessage.KeyPressed(KeyEnter));
        run.Rig.World.SceneMode = 2;

        run.Window.Show("x");

        Assert.Equal(2, run.Rig.World.SceneMode);
        Assert.Equal(0, run.Popups.MessageSuspendedScene);
    }

    [Fact]
    public void EachIdleMessageCountsTheCountdownDownAndAKeyEndsTheWait()
    {
        var run = new Run(GuiMessage.Of(Idle), GuiMessage.Of(Idle), GuiMessage.Of(Idle), GuiMessage.KeyPressed(KeyEnter));

        run.Window.Show("x");

        Assert.Equal([MessageWindow.CountdownStart, MessageWindow.CountdownStart - 1, MessageWindow.CountdownStart - 2, MessageWindow.CountdownStart - 3], run.Seen.Select(s => (int)s.Countdown));
        Assert.Empty(run.Script);
    }

    [Fact]
    public void ACountdownThatRunsOutEndsTheWaitAndTheWindowIsClosed()
    {
        var run = new Run(GuiMessage.Of(Idle));
        run.BeforeFirstPoll = () => run.Popups.Countdown = 1;

        run.Window.Show("x");

        Assert.Empty(run.Script);
        Assert.Null(run.Popups.Message);
        Assert.Equal(1, run.Rig.World.SceneMode);
    }

    [Fact]
    public void TheDisplayIsHeldWhileTheWindowIsMadeAndReleasedAfterItIsDrawn()
    {
        var run = new Run(GuiMessage.KeyPressed(KeyEnter));

        run.Window.Show("x");

        Assert.Equal(["hold", "release"], run.Log);
    }

    [Fact]
    public void AWindowThatCouldNotBeOpenedDrawsNothingAndWaitsForNothing()
    {
        var run = new Run();
        var services = run.Rig.Services with { OpenWindow = (_, _, _, _) => null };
        var window = new MessageWindow(run.Rig.World, services, run.Popups, (GuiOpenWindow? _, out GuiMessage message) =>
        {
            message = default!;
            throw new InvalidOperationException("nothing is polled");
        })
        { Hold = () => run.Log.Add("hold"), Release = () => run.Log.Add("release") };

        window.Show("x");

        Assert.Empty(run.Frame.Drawn);
        Assert.Empty(run.Rig.Canvas.Log);
        Assert.Equal(["hold", "release"], run.Log);
        Assert.Null(run.Popups.Message);
    }

    [Fact]
    public void AMessageThatIsUpIsWaitedOutBeforeTheNextOpens()
    {
        var run = new Run(GuiMessage.Of(Idle), GuiMessage.Of(Idle), GuiMessage.KeyPressed(KeyEnter));
        run.Popups.Message = run.Rig.Window;
        run.Popups.Countdown = 2;

        run.Window.Show("x");

        // the two idle messages ran the earlier window's countdown down to 0; then the new window opened and the key closed it
        Assert.Equal(3, run.Seen.Count);
        Assert.Equal((short)2, run.Seen[0].Countdown);
        Assert.Equal((short)1, run.Seen[1].Countdown);
        Assert.Equal(MessageWindow.CountdownStart, run.Seen[2].Countdown);
        Assert.Equal(["2905 66,90"], run.Rig.Opened);
    }
}
