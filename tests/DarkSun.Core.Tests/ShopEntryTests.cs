using DarkSun.Core.Scripting;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The Shop opcode's service (sub_74012) and its handler (sub_15562). Expectations are worked out from the matched C of both; no original case captured them.
/// </summary>
public sealed class ShopEntryTests
{
    [Fact]
    public void ANonnegativeSelectorIsAHandleAndOpensTheSelectedMembersInventoryWithIt()
    {
        var w = new PartsWorld();
        w.World.Registers.SelectedActor = 2;
        Assert.True(w.World.ShopEntry.Open(3));
        var screens = w.World.Screens;
        Assert.Equal(CharacterScreen.Inventory, screens.Open);
        Assert.Equal(2, screens.Actor);
        Assert.Equal(3, w.World.Inventory.State.SecondaryOwner);
        Assert.True(w.World.TextWait);                          // the dialog flag sub_85E84 waits on
    }

    [Fact]
    public void ANegativeSelectorIsAnExternalIdAndTheFirstObjectWithItIsTheCounterpart()
    {
        var w = new PartsWorld();
        PartsWorld.Word(w.Combat, 1 * 58 + 6, -77);
        Assert.True(w.World.ShopEntry.Open(-77));
        Assert.Equal(1, w.World.Inventory.State.SecondaryOwner);
    }

    [Fact]
    public void ASelectorThatNamesNoObjectOpensNothing()
    {
        var w = new PartsWorld();
        Assert.False(w.World.ShopEntry.Open(-4242));
        Assert.Equal(CharacterScreen.None, w.World.Screens.Open);
        Assert.False(w.World.TextWait);
    }

    [Fact]
    public void ACounterpartThatIsNoCombatantIsDroppedByTheOpener()
    {
        var w = new PartsWorld();
        w.World.Registers.SelectedActor = 0;
        Assert.True(w.World.ShopEntry.Open(7));                 // handle 7 has no catalog entry: the opener forgets the secondary owner
        Assert.Equal(InventoryState.NoSecondary, w.World.Inventory.State.SecondaryOwner);
        Assert.Equal(CharacterScreen.Inventory, w.World.Screens.Open);
    }

    [Fact]
    public void TheWorldAnswersTheOpcodeThroughTheService()
    {
        var w = new PartsWorld();
        w.World.Registers.SelectedActor = 1;
        w.World.Shop(2);
        Assert.Equal(2, w.World.Inventory.State.SecondaryOwner);
        Assert.Equal(1, w.World.Screens.Actor);
    }

    [Fact]
    public void AWorldWithoutTheServiceRefusesTheOpcodeAsItDidBeforeItWasPorted()
    {
        IScriptWorld world = new LoggedScriptWorld(_ => { });
        Assert.Throws<ScriptUnsupportedException>(() => world.Shop(3));
    }
}
