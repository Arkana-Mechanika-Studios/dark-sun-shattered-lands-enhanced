using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The main window's party strip text (sub_7914D, sub_79238, sub_7A98F, sub_79C75 and sub_79042, matched C) and its help line (sub_78B2D, assembly) over
/// <see cref="PartsWorld"/> and a window that logs what is drawn.
/// </summary>
public sealed class HudTextTests
{
    private static GuiControlRecord Area(int id, int left, int top, int width, int height) => new(GuiControlTag.Apfm, id, left, top, width, height);

    private static (PartsWorld World, PartsCanvas Canvas) Strip(params GuiControlRecord[] controls)
    {
        var w = new PartsWorld();
        var canvas = new PartsCanvas { Controls = new GuiControls(controls) };
        w.World.HudText.Window = canvas;
        return (w, canvas);
    }

    [Fact]
    public void ADescriptionIsCutToThirtyUpperCasedAndDrawnInTheCaptionBar()
    {
        var (w, canvas) = Strip(Area(0x2C06, 10, 20, 150, 10));
        w.World.HudText.DrawDescription(canvas, 0x2C06, "pick up the long sword and then some more");
        // the bar is centred at the control's left + 0x57 = 97 on its top 20; the first caption clears a bar as wide as the one before it (none); the
        // thirty letters are 240 pixels wide (eight each), so the text starts 120 to the left of the centre
        Assert.Equal(
            [
                "fill 97,21,97,28 21",
                "format -23,20 %C%C%C%s [0,255,254,27,20,17,PICK UP THE LONG SWORD AND THE]",
                "present 77,71,317,78",
            ],
            canvas.Log);
        Assert.Equal(240, w.World.HudText.DescriptionWidth);
    }

    [Fact]
    public void ADescriptionWithTheSameSumOfCharactersIsNotDrawnAgain()
    {
        var (w, canvas) = Strip(Area(0x2C06, 10, 20, 150, 10));
        var hud = w.World.HudText;
        hud.DrawDescription(canvas, 0x2C06, "ab");
        var drawn = canvas.Log.Count;
        hud.DrawDescription(canvas, 0x2C06, "ab");
        hud.DrawDescription(canvas, 0x2C06, "ba");
        Assert.Equal(drawn, canvas.Log.Count);
        hud.DrawDescription(canvas, 0x2C06, "abc");
        Assert.True(canvas.Log.Count > drawn);
        Assert.Equal((short)(97 + 98 + 99), hud.DescriptionSum);
    }

    [Fact]
    public void TheLastDescriptionIsDrawnAgainWithoutBeingShownOrChangingTheLine()
    {
        // GitHub issue #8: the host composes every frame, so the frame draws the line again after its window (GuiInterface.Draw)
        var (w, canvas) = Strip(Area(0x2C06, 10, 20, 150, 10));
        var hud = w.World.HudText;
        hud.DrawDescription(canvas, 0x2C06, "hello world");
        canvas.Log.Clear();
        hud.RedrawDescription();
        Assert.Equal(
            [
                "fill 53,21,141,28 21",
                "format 53,20 %C%C%C%s [0,255,254,27,20,17,HELLO WORLD]",
            ],
            canvas.Log);
        Assert.Same(canvas, hud.DescriptionWindow);
        Assert.Equal(88, hud.DescriptionWidth);
        Assert.False(hud.DescriptionIsDefault);
    }

    [Fact]
    public void AClearedOrEmptyDescriptionIsNotDrawnAgain()
    {
        var (w, canvas) = Strip(Area(0x2C06, 10, 20, 150, 10));
        var hud = w.World.HudText;
        hud.RedrawDescription();                                                      // nothing drawn yet
        hud.DrawDescription(canvas, 0x2C06, "hello world");
        hud.DescriptionIsDefault = true;                                              // the command bar's ClearHelp cleared the line
        canvas.Log.Clear();
        hud.RedrawDescription();
        Assert.Empty(canvas.Log);
        hud.DrawDescription(canvas, 0x2C06, string.Empty);
        canvas.Log.Clear();
        hud.RedrawDescription();
        Assert.Empty(canvas.Log);
    }

    [Fact]
    public void TheCaptionClearsTheBarOfThePreviousWidth()
    {
        var (w, canvas) = Strip(Area(0x2C06, 10, 20, 150, 10));
        var hud = w.World.HudText;
        hud.DrawDescription(canvas, 0x2C06, "SHORT");
        canvas.Log.Clear();
        hud.DrawDescription(canvas, 0x2C06, "A LONGER TEXT");
        Assert.Equal("fill 77,21,117,28 21", canvas.Log[0]);                         // 97 - 20 .. 97 + 20: the first caption was 5 letters = 40 wide
        Assert.Equal(104, hud.DescriptionWidth);
    }

    [Fact]
    public void DrawingACaptionShowsTheWiderOfTheTwoAndClearsTheDefaultMark()
    {
        var (w, canvas) = Strip();
        var hud = w.World.HudText;
        hud.DescriptionIsDefault = true;
        hud.DrawCaption(canvas, "ab", 50, 4, 0x1B, 0x11, 0x15, 100);
        Assert.Equal(
            [
                "fill 0,5,100,12 21",
                "format 42,4 %C%C%C%s [0,255,254,27,20,17,ab]",
                "present 100,55,200,62",
            ],
            canvas.Log);
        Assert.False(hud.DescriptionIsDefault);
    }

    [Fact]
    public void TheHeaderIsTheNameInCapitalsCutTo20WithTheHeaderColourSet()
    {
        var (w, canvas) = Strip();
        w.World.HudText.DrawHeader(canvas, 0x2C05, "Alexandria the Magnificent");
        Assert.Equal(["mode 4", "control 2C05 'ALEXANDRIA THE MAGNI'", "mode 4"], canvas.Log);
        Assert.Equal(0x11, canvas.Colors[5]);
    }

    [Fact]
    public void TheLevelLabelShowsTheSignedByte()
    {
        var (w, canvas) = Strip();
        w.World.HudText.LevelOrPicks = -3;
        w.World.HudText.DrawLevel();
        Assert.Equal(["control 2C38 'LEVEL -3'", "refresh"], canvas.Log);
    }

    private static (PartsWorld World, PartsCanvas Canvas) Portraits()
    {
        var (w, canvas) = Strip(
            Area(0x2C06, 10, 20, 150, 10),
            new GuiControlRecord("BUTN", 0x2C24, 0, 0, 10, 10, Status: 1),
            new GuiControlRecord("BUTN", 0x2C25, 20, 0, 10, 10),
            new GuiControlRecord("BUTN", 0x2C26, 40, 0, 10, 10));
        w.Name(1, "Ayla");
        return (w, canvas);
    }

    [Fact]
    public void ClickingAPortraitMovesTheSelectionRedrawsAndNamesTheMember()
    {
        var (w, canvas) = Portraits();
        w.World.HudText.SelectPortrait(0x2C25);
        var state = w.World.Inventory.State;
        Assert.Equal(1, state.SelectedActor);
        Assert.Equal(0, canvas.Controls.Button(0x2C24)!.Status & 1);                  // the old portrait is released (state 5)
        Assert.Equal(1, canvas.Controls.Button(0x2C25)!.Status & 1);                  // the new one pressed (state 4)
        Assert.Equal("redraw", canvas.Log[0]);
        Assert.Contains("AYLA", canvas.Log[2]);
        Assert.Equal("refresh", canvas.Log[^1]);
    }

    [Fact]
    public void ClickingTheSelectedPortraitDoesNothingAndAnEmptySlotShowsTheHint()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, canvas) = Portraits();
        w.World.HudText.SelectPortrait(0x2C24);
        Assert.Empty(canvas.Log);
        PartsWorld.Word(w.Characters, 2 * 71 + 16, 0);
        w.World.HudText.SelectPortrait(0x2C26);
        Assert.Contains(OriginalText.Get(OriginalMessage.PressRightButton), string.Join("|", canvas.Log));
    }
}

/// <summary>The main window's help line (sub_78B2D).</summary>
public sealed class HudHelpTests
{
    // the strip 0..199 x 0..49 of a window at (100, 50); portraits 0x2BC1.. 20 wide from x 0, leader buttons 0x2BC5.. at y 20, computer buttons 0x2BC9.. at
    // y 30, the screen buttons 0x27E5.. at y 40 and the statistics buttons 0x2BFD.. at y 45
    private static GuiControlRecord Area(int id, int left, int top, int width, int height) => new(GuiControlTag.Apfm, id, left, top, width, height);

    private static (PartsWorld World, PartsCanvas Canvas, List<string> Cleared) Hud()
    {
        var w = new PartsWorld();
        var controls = new List<GuiControlRecord> { Area(0x2BC0, 0, 0, 200, 50), Area(0x2C05, 0, 0, 200, 8), Area(0x2C06, 10, 20, 150, 10) };
        for (var i = 0; i < 4; i++)
        {
            controls.Add(Area(0x2BC1 + i, i * 20, 8, 20, 10));
            controls.Add(Area(0x2BC5 + i, i * 20, 20, 20, 5));
            controls.Add(Area(0x2BC9 + i, i * 20, 30, 20, 5));
        }
        for (var i = 0; i < 7; i++)
        {
            controls.Add(Area(0x27E5 + i, i * 10, 40, 10, 4));
        }
        for (var i = 0; i < 6; i++)
        {
            controls.Add(Area(0x2BFD + i, i * 10, 45, 10, 4));
        }
        controls.Add(Area(0x2C03, 100, 40, 10, 4));
        controls.Add(Area(0x2C04, 110, 40, 10, 4));
        var canvas = new PartsCanvas { Controls = new GuiControls(controls) };
        w.World.HudText.Window = canvas;
        w.Name(1, "Ayla");
        w.Name(2, "Bram");
        var cleared = new List<string>();
        w.World.HudHelp.ClearDescription = (_, control) => cleared.Add($"clear {control:X}");
        return (w, canvas, cleared);
    }

    // a message: the kind, the control, the action, and the pointer's x and y in the words 6 and 7
    private static short[] Message(int kind, int control, int action, int x = 0, int y = 0)
    {
        var message = new short[12];
        message[0] = (short)kind;
        message[1] = (short)control;
        message[2] = (short)action;
        message[6] = (short)x;
        message[7] = (short)y;
        return message;
    }

    // a leave message (action 4) with the pointer at window coordinates (x, y)
    private static short[] Over(int x, int y) => Message(1, 0, 4, x + 100, y + 50);

    private static string Drawn(PartsCanvas canvas) => string.Join("|", canvas.Log);

    // GitHub issues #10 and #12: a help line still set when the main window was cleared stopped the game with "The main window is not set"
    [Fact]
    public void WithNoMainWindowTheCallbackDoesNothing()
    {
        var (w, canvas, cleared) = Hud();
        w.World.HudText.Window = null;
        w.World.HudHelp.Hovering = true;
        Assert.Equal(0, w.World.HudHelp.Callback(Message(3, 0, 0)));
        Assert.Equal(0, w.World.HudHelp.Callback(Over(25, 10)));
        Assert.Equal(0, w.World.HudHelp.Callback(Message(1, 0x2BC0, 2)));
        Assert.Empty(canvas.Log);
        Assert.Empty(cleared);
    }

    [Fact]
    public void APointerMoveWithTheStripNotEnteredDoesNothing()
    {
        var (w, canvas, cleared) = Hud();
        Assert.Equal(0, w.World.HudHelp.Callback(Message(3, 0, 0)));
        Assert.Empty(canvas.Log);
        Assert.Empty(cleared);
    }

    [Fact]
    public void OverAPortraitOfAnotherMemberTheLineSaysSelectAndTheMemberIsNamed()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, canvas, _) = Hud();
        w.World.HudHelp.Callback(Over(25, 10));                                      // the second portrait (0x2BC2)
        Assert.True(w.World.HudHelp.Hovering);
        Assert.Contains("SELECT AYLA", Drawn(canvas));
    }

    [Fact]
    public void OverTheSelectedPortraitTheLineIsTheNameAndOverAnEmptyOneTheHint()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, canvas, _) = Hud();
        w.World.HudHelp.Callback(Over(5, 10));
        Assert.DoesNotContain("SELECT", Drawn(canvas));
        PartsWorld.Word(w.Characters, 3 * 71 + 16, 0);
        w.World.HudText.DescriptionSum = 0;
        canvas.Log.Clear();
        w.World.HudHelp.Callback(Over(65, 10));
        Assert.Contains(OriginalText.Get(OriginalMessage.PressRightButton), Drawn(canvas));
    }

    [Fact]
    public void TheLeaderButtonsSayWhoLeadsAndWhoCouldAndOnlyForPresentMembers()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, canvas, _) = Hud();
        w.World.Registers.SelectedActor = 1;
        w.World.HudHelp.Callback(Over(25, 22));                                      // 0x2BC6: member 1
        Assert.Contains("AYLA IS LEADER", Drawn(canvas));
        canvas.Log.Clear();
        w.World.HudText.DescriptionSum = 0;
        w.World.HudHelp.Callback(Over(45, 22));                                      // 0x2BC7: member 2
        Assert.Contains("MAKE BRAM LEADER", Drawn(canvas));
        PartsWorld.Word(w.Characters, 3 * 71 + 16, 0);
        w.World.HudText.DescriptionSum = 0;
        canvas.Log.Clear();
        w.World.HudHelp.Callback(Over(65, 22));
        Assert.Contains(OriginalText.Get(OriginalMessage.InactiveCharacter), Drawn(canvas));
    }

    [Fact]
    public void TheComputerControlButtonsShowLockedOnAndOff()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, canvas, _) = Hud();
        w.Combat[0 * 58 + 33] = 0x20;
        w.World.HudHelp.Callback(Over(5, 32));                                       // 0x2BC9: member 0
        Assert.Contains(OriginalText.Get(OriginalMessage.ComputerControlOn), Drawn(canvas));
        w.Combat[1 * 58 + 33] = 0x40;
        canvas.Log.Clear();
        w.World.HudText.DescriptionSum = 0;
        w.World.HudHelp.Callback(Over(25, 32));                                      // 0x2BCA: member 1, locked and off: the append limit cuts it to "OF"
        Assert.Contains((OriginalText.Get(OriginalMessage.ComputerControlLocked) + " OF"), Drawn(canvas));
    }

    [Fact]
    public void TheFirstScreenButtonNeedsTheSuspendedSceneTheOthersDoNot()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, canvas, _) = Hud();
        w.World.HudHelp.Callback(Over(5, 41));                                       // 0x27E5
        Assert.DoesNotContain("GAME MENU", Drawn(canvas));
        w.World.HudHelp.Callback(Over(15, 41));                                      // 0x27E6
        Assert.Contains(OriginalText.Get(OriginalMessage.HelpReturnToGame), Drawn(canvas));
        w.World.SceneMode = 2;
        w.World.HudHelp.Callback(Over(5, 41));
        Assert.Contains("GAME MENU", Drawn(canvas));
    }

    [Fact]
    public void TheStatisticsButtonsShareThreeTextsInPairsAndNeedTheSuspendedScene()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, canvas, _) = Hud();
        w.World.HudHelp.Callback(Over(5, 46));
        Assert.DoesNotContain(OriginalText.Get(OriginalMessage.HitPointsPrefix), Drawn(canvas));
        w.World.SceneMode = 2;
        w.World.HudHelp.Callback(Over(15, 46));                                      // 0x2BFE: the first pair
        Assert.Contains(OriginalText.Get(OriginalMessage.HelpHitPoints), Drawn(canvas));
        canvas.Log.Clear();
        w.World.HudText.DescriptionSum = 0;
        w.World.HudHelp.Callback(Over(25, 46));                                      // 0x2BFF: the second pair
        Assert.Contains(OriginalText.Get(OriginalMessage.HelpPsionicPoints), Drawn(canvas));
        canvas.Log.Clear();
        w.World.HudText.DescriptionSum = 0;
        w.World.HudHelp.Callback(Over(55, 46));                                      // 0x2C02: the third pair
        Assert.Contains(OriginalText.Get(OriginalMessage.HelpCurrentStatus), Drawn(canvas));
    }

    [Fact]
    public void ThePowerButtonsShowTheTextThePowerScreensSetOrClearTheLine()
    {
        var (w, canvas, cleared) = Hud();
        w.World.HudHelp.FirstPowerHelp = "CAST A SPELL";
        w.World.HudHelp.Callback(Over(105, 41));
        Assert.Contains("CAST A SPELL", Drawn(canvas));
        w.World.HudHelp.Callback(Over(115, 41));                                     // no text for the second: the line is put back
        Assert.Equal(["clear 2C06"], cleared);
    }

    [Fact]
    public void WithoutAHookTheLineIsPutBackByTheCommandBarsClearHelp()
    {
        // orig: the help callback calls 420D:002A, sub_6BB32 (CommandBarWindow.ClearHelp), which is the default of the hook: until 2026-11-21 no host set the hook
        // and the help text stayed on the line
        var (w, canvas, _) = Hud();
        w.World.HudHelp.ClearDescription = null;
        w.World.HudHelp.FirstPowerHelp = "CAST A SPELL";
        w.World.HudHelp.Callback(Over(105, 41));
        Assert.False(w.World.HudText.DescriptionIsDefault);
        w.World.HudHelp.Callback(Over(115, 41));
        Assert.True(w.World.HudText.DescriptionIsDefault);
    }

    [Fact]
    public void WhenNothingIsFoundTheLineIsClearedUnlessTheInventoryWindowIsOpen()
    {
        var (w, canvas, cleared) = Hud();
        w.World.HudHelp.Callback(Over(190, 3));                                      // inside the strip, over no button
        Assert.Equal(["clear 2C06"], cleared);
        w.World.HudHelp.InventoryWindowOpen = true;
        w.World.HudHelp.Callback(Over(190, 3));
        Assert.Single(cleared);
        Assert.Empty(canvas.Log);
        Assert.True(w.World.HudHelp.Hovering);
    }

    [Fact]
    public void OutsideTheStripNothingIsFoundAndTheHoverFlagStays()
    {
        var (w, _, cleared) = Hud();
        w.World.HudHelp.Callback(Over(300, 300));
        Assert.False(w.World.HudHelp.Hovering);
        Assert.Equal(["clear 2C06"], cleared);
    }

    [Fact]
    public void AMoveStillInsideTheHoverControlDoesNothingElseTheStripIsScannedAgain()
    {
        var (w, canvas, cleared) = Hud();
        w.World.HudHelp.Hovering = true;
        canvas.Pointer = (110, 55);                                                  // window (10, 5): inside control 0x2C05
        w.World.HudHelp.Callback(Message(3, 0, 0));
        Assert.Empty(cleared);
        canvas.Pointer = (110, 100);                                                 // window (10, 50): outside the strip
        w.World.HudHelp.Callback(Message(3, 0, 0));
        Assert.Equal(["clear 2C06"], cleared);
    }

    [Fact]
    public void PressingTheStripDescribesTheHeldItemOrClearsTheLine()
    {
        var (w, canvas, cleared) = Hud();
        w.World.HudHelp.Hovering = true;
        w.World.HudHelp.Callback(Message(1, 0x2BC1, 2));
        Assert.Empty(cleared);                                                       // the control is not the strip's: nothing happens
        Assert.True(w.World.HudHelp.Hovering);
        w.World.HudHelp.Callback(Message(1, 0x2BC0, 2));
        Assert.False(w.World.HudHelp.Hovering);
        Assert.Equal(["clear 2C06"], cleared);
        w.World.HudHelp.InventoryWindowOpen = true;
        w.World.HudHelp.Callback(Message(1, 0x2BC0, 2));
        Assert.Equal(["clear 2C06", "clear 2C06"], cleared);                         // no item is held: the line is cleared
    }

    [Fact]
    public void PressingTheStripWithAnItemInHandNamesIt()
    {
        var (w, _, cleared) = Hud();
        w.Describe(3, 120, 4, 14);
        PartsWorld.Word(w.Items, 3 * 21 + 18, 2);
        w.NameEntry(2, "Club");
        w.Hold(3);
        w.World.Contents.Gather(PartsWorld.Held, w.World.Inventory.State.HeldGraph);
        w.World.Inventory.State.HeldNode = 0;
        w.World.HudHelp.InventoryWindowOpen = true;
        w.World.HudHelp.Callback(Message(1, 0x2BC0, 2));
        Assert.Equal(["inventory message Wooden Club"], w.Host.Log);
        Assert.Empty(cleared);
    }

    [Fact]
    public void AHoverActionOnTheStripClosesTheOpenDetails()
    {
        var (w, _, _) = Hud();
        w.Describe(3, 120, 4, 14);
        w.World.ItemUse.OpenDetails(3, 10, 10, 0);
        Assert.True(w.World.ItemUse.DetailsOpen);
        w.World.HudHelp.Callback(Message(1, 0x2BC1, 0x40));
        Assert.True(w.World.ItemUse.DetailsOpen);
        w.World.HudHelp.Callback(Message(1, 0x2BC0, 0x40));
        Assert.False(w.World.ItemUse.DetailsOpen);
    }

    [Fact]
    public void AnyOtherActionDoesNothing()
    {
        var (w, canvas, cleared) = Hud();
        Assert.Equal(0, w.World.HudHelp.Callback(Message(1, 0x2BC0, 8)));
        Assert.Empty(canvas.Log);
        Assert.Empty(cleared);
    }
}
