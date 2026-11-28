using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The selected member's portrait frame and portrait in the inventory window (sub_7669A, sub_766EF). Expectations are worked out from their matched C;
/// no original case captured them.
/// </summary>
public sealed class PartyPortraitsTests
{
    // the controls of cells 5 and 6: the panel corner is the left of the second and the top of the first
    private static GuiControls Window() => new(
    [
        new GuiControlRecord("APFM", 0x2BD1, 40, 60, 18, 18),
        new GuiControlRecord("APFM", 0x2BD2, 70, 90, 18, 18),
    ]);

    private static (PartyPortraits Portraits, List<string> Log, PartsWorld World) Make()
    {
        var log = new List<string>();
        var w = new PartsWorld();
        return (new PartyPortraits(w.World, new PieceBitmaps(new LoggedPictures(log))) { Window = Window() }, log, w);
    }

    [Fact]
    public void TheFrameIsPictureThreeEighteenRightAndBelowThePanelCorner()
    {
        var (portraits, log, _) = Make();
        portraits.DrawFrame();
        Assert.Equal(["picture 3 88 78 0"], log);
    }

    [Fact]
    public void ThePortraitIsCentredOnTheCornerPlusSixtyThreeAndSeventyEight()
    {
        var (portraits, log, w) = Make();
        PartsWorld.Word(w.Combat, 0 * 58 + 24, 5);
        portraits.DrawPortrait();
        // picture 5 + 0x12 = 23, a 10 by 10 picture centred on (70 + 0x3F, 60 + 0x4E) = (133, 138)
        Assert.Equal(["picture 23 128 133 0"], log);
    }

    [Fact]
    public void ThePortraitIsTheSelectedMembers()
    {
        var (portraits, log, w) = Make();
        PartsWorld.Word(w.Combat, 2 * 58 + 24, 9);
        w.World.Inventory.State.SelectedActor = 2;
        portraits.DrawPortrait();
        Assert.Equal(["picture 27 128 133 0"], log);
    }

    [Fact]
    public void AMemberWithoutACharacterHasNoPortraitAndTheWindowIsNotLookedAt()
    {
        var log = new List<string>();
        var w = new PartsWorld();
        PartsWorld.Word(w.Characters, 1 * 71 + 16, 0);
        w.World.Inventory.State.SelectedActor = 1;
        var portraits = new PartyPortraits(w.World, new PieceBitmaps(new LoggedPictures(log)));
        portraits.DrawPortrait();
        Assert.Empty(log);
        Assert.Throws<InvalidOperationException>(portraits.DrawFrame);
    }

    [Fact]
    public void TheSumsAreSixteenBitInts()
    {
        var (portraits, log, w) = Make();
        PartsWorld.Word(w.Combat, 24, 0x7FFF);                              // + 0x12 wraps to a negative index, far above the table
        portraits.DrawPortrait();
        Assert.Empty(log);
    }
}
