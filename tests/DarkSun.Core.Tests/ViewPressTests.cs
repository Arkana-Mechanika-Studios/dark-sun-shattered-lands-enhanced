using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The left press on the view while a corpse's or chest's six cells are open (GitHub issue #14), over <see cref="PartsWorld"/>: worked out from the view control's handler exe 0x1BCC3,
/// its notification 0x40 (m3_chunk_01BCF7): with the scene suspended the container gives the held item to the party member pressed on (sub_7C5F0, then the rebuild sub_65B79) or
/// closes (sub_65E7D), the item details close (sub_92316), and only a running scene takes the press on to sub_25F48.
/// </summary>
public sealed class ViewPressTests
{
    private const int Chest = 350;
    private const int ChestItem = 50;
    private const int HeldItem = 4;

    // a chest with no items open in the six cells, the scene running before it; optionally an item in hand
    private static PartsWorld Open(bool holding)
    {
        var w = new PartsWorld();
        w.Handle(Chest, ObjectKind.Item, ChestItem);
        w.Describe(ChestItem, 77, 3, 0);
        var state = w.World.Inventory.State;
        state.HeldNode = -1;
        if (holding)
        {
            w.Describe(HeldItem, 55, 3, 0);
            w.Hold(HeldItem);
            state.HeldNode = 0;
        }
        w.World.SceneMode = SceneModes.Running;
        w.World.Engine.Input.Set(1);
        w.World.Containers.Open(Chest);
        Assert.True(w.World.Containers.IsOpen);
        Assert.Equal(SceneModes.Suspended, w.World.SceneMode);
        return w;
    }

    [Fact]
    public void APressOnAPartyMemberWithAnItemInHandGivesItAndTheContainerStaysOpen()
    {
        var w = Open(holding: true);
        w.Describe(5, 56, 3, 14);                                            // member 0 has a pack with room
        w.Pack(0, 5);
        w.World.CombatInput.HitTest = (_, _) => 0;

        Assert.False(w.World.CombatInput.ViewPress(100, 80));                  // the scene stays suspended: no click follows

        Assert.True(w.World.Containers.IsOpen);
        Assert.Equal(SceneModes.Suspended, w.World.SceneMode);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
        Assert.Equal(HeldItem, w.Store.Entry(PartsWorld.PackBase).Index);     // at the head of member 0's pack
    }

    [Fact]
    public void APressElsewhereWithAnItemInHandClosesTheContainerKeepsTheItemAndTheClickFollows()
    {
        var w = Open(holding: true);
        w.World.CombatInput.HitTest = (_, _) => null;

        Assert.True(w.World.CombatInput.ViewPress(100, 80));

        Assert.False(w.World.Containers.IsOpen);
        Assert.Equal(SceneModes.Running, w.World.SceneMode);
        // sub_65E7D: the item stays in hand, the input mode 3 is set (sub_28197; without the cursor override this world has none, sub_29C89 falls back to 1) and its use runs
        Assert.Contains(w.Host.Log, line => line.StartsWith("putdown ", StringComparison.Ordinal));
        Assert.Equal(0, w.World.Inventory.State.HeldNode);
    }

    [Fact]
    public void APressOnAPartyMemberWithNothingInHandClosesTheContainerAndTheClickFollows()
    {
        var w = Open(holding: false);
        w.World.CombatInput.HitTest = (_, _) => 1;

        Assert.True(w.World.CombatInput.ViewPress(100, 80));

        Assert.False(w.World.Containers.IsOpen);
        Assert.Equal(SceneModes.Running, w.World.SceneMode);
        Assert.Equal(1, w.World.Engine.Input.UpdateMode);                      // the mode saved at the suspension is back
    }

    [Fact]
    public void InCombatTheClickFollowsOnlyWithAPartyMemberActive()
    {
        var w = Open(holding: false);
        w.World.Registers.Mode = 2;
        w.World.Engine.Input.CursorSource = 6;

        Assert.False(w.World.CombatInput.ViewPress(100, 80));
        Assert.False(w.World.Containers.IsOpen);                               // the container closes all the same
    }

    [Fact]
    public void WithoutASceneThePressDoesNothing()
    {
        var w = new PartsWorld();
        Assert.Equal(SceneModes.None, w.World.SceneMode);
        Assert.False(w.World.CombatInput.ViewPress(100, 80));
    }

    [Fact]
    public void ARunningScenesPressIsAClickAndAnOpenDetailsWindowStaysUntilTheSceneIsSuspended()
    {
        var w = new PartsWorld();
        w.World.SceneMode = SceneModes.Running;
        Assert.True(w.World.CombatInput.ViewPress(100, 80));

        // the details window over a suspended scene (the inventory's or the container's right press) closes on the press
        w.World.SceneMode = SceneModes.Suspended;
        w.World.ItemUse.OpenDetails(HeldItem, 10, 10, 0);
        Assert.True(w.World.ItemUse.DetailsOpen);
        Assert.False(w.World.CombatInput.ViewPress(100, 80));
        Assert.False(w.World.ItemUse.DetailsOpen);
    }
}
