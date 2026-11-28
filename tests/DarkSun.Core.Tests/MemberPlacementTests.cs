using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The placement the roster's add (sub_5F142) and the end of the creation of a new member (sub_6FCEC) share (<see cref="MemberPlacement"/>), over <see cref="PartsWorld"/>. The expectations are read from
/// sub_6FCEC.asm and the roster's add; the original has no captured case.
/// </summary>
public sealed class MemberPlacementTests
{
    private const int Slot = 2;

    private static (PartsWorld World, MemberPlacement Placement, List<string> Created) Rig()
    {
        var world = new PartsWorld();
        world.Handle(Slot, ObjectKind.None, 0);
        var created = new List<string>();
        var placement = new MemberPlacement(world.World)
        {
            Create = (template, handle, x, y, z, placementClass, flags) =>
            {
                created.Add($"create {template} {handle} {x} {y} {z} {placementClass} {flags}");
                return handle;
            },
        };
        return (world, placement, created);
    }

    [Fact]
    public void AMemberWhoDoesNotLeadIsParkedHiddenWithTheStatusOfItsRecordAndNoOrders()
    {
        var (world, placement, created) = Rig();
        PartsWorld.Word(world.Combat, Slot * 58 + 0x18, 5);
        world.Combat[Slot * 58 + 28] = 3;
        world.World.Registers.SelectedActor = 0;

        placement.Place(Slot);

        Assert.Equal([$"create {0x131} {Slot} {0x840} {0x660} 0 7 0"], created);
        Assert.Equal(3, world.World.Statuses.Bytes[Slot]);
        Assert.Equal(0, world.World.Orders.Kind(Slot));
        Assert.Equal(PathTable.NoDirection, world.World.Paths.Direction(Slot));
        Assert.Equal(0x80, world.World.Actors.RecordBytes(Slot)[0] & 0x80);
    }

    [Fact]
    public void TheLeadingMemberIsPlacedAtThePartyPlaceWhenItIsNotOnTheMapAndShown()
    {
        var (world, placement, created) = Rig();
        world.World.Registers.SelectedActor = Slot;
        world.World.Actors.SetVisibleIndex(Slot, -1);
        world.World.Actors.RecordBytes(Slot)[0] = 0xFF;
        placement.PartyPlace = () => (111, 222);

        placement.Place(Slot);

        Assert.Equal([$"create {0x12C} {Slot} 111 222 0 7 0"], created);
        Assert.Equal(0x7F, world.World.Actors.RecordBytes(Slot)[0]);
    }
}
