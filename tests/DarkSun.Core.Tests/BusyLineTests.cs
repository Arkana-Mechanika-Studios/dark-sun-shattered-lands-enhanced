using DarkSun.Core.Frontend;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>The one-shot busy line (sub_60B17, matched C). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class BusyLineTests
{
    private sealed class Frame : IPartyPresentation
    {
        public List<string> Drawn { get; } = [];

        public void DrawInterfaceBitmap(int number, int x, int y, int mode) => Drawn.Add($"{number} at {x},{y} mode {mode}");
    }

    private static (EffectScreenOpenerTests.Rig Rig, BusyLine Line, Frame Frame, PopupWindows Popups) Make()
    {
        var rig = new EffectScreenOpenerTests.Rig();
        var frame = new Frame();
        rig.World.PartyPresentation = frame;
        rig.World.InterfaceData = ExecutableRig.Data();
        var popups = new PopupWindows(rig.World, rig.Manager.Manager, rig.Dispatcher, rig.Manager.Display, _ => { });
        return (rig, new BusyLine(rig.World, rig.Services, popups), frame, popups);
    }

    [Fact]
    public void TheWindowOpensAtItsPlaceWithTheMessageWindowsCallback()
    {
        var (rig, line, _, popups) = Make();

        line.Show(OriginalText.Get(OriginalMessage.SavingGame));

        Assert.Equal(["2905 66,90"], rig.Opened);
        Assert.Equal(popups.MessageCallback, rig.Window.MessageCallback);
    }

    [Fact]
    public void TheFrameIsDrawnAtTheWindowsCornerAndTheTextIsWrittenInCapitalsOnTheDescriptionLine()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (rig, line, frame, _) = Make();

        line.Show("Saving game");

        Assert.Equal(["14 at 66,90 mode 0"], frame.Drawn);
        Assert.Contains(rig.Canvas.Log, entry => entry.Contains(OriginalText.Get(OriginalMessage.SavingGame)));
    }

    [Fact]
    public void TheDisplayIsPresentedOnceAndTheWindowIsClosedAtOnce()
    {
        var (rig, line, _, _) = Make();
        var presents = rig.Manager.Log.Count(entry => entry == "present");

        line.Show(OriginalText.Get(OriginalMessage.LoadingGame));

        Assert.Equal(presents + 1, rig.Manager.Log.Count(entry => entry == "present"));
        Assert.DoesNotContain(rig.Window, rig.Manager.Windows.Windows);
    }

    [Fact]
    public void AWindowThatCouldNotBeOpenedDrawsNothing()
    {
        var (rig, _, frame, popups) = Make();
        var services = rig.Services with { OpenWindow = (_, _, _, _) => null };

        new BusyLine(rig.World, services, popups).Show("x");

        Assert.Empty(frame.Drawn);
        Assert.Empty(rig.Canvas.Log);
    }
}
