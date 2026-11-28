using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The cursor the pointer shows over the world view (sub_2826A exe 0x1D66A), worked out by hand from the original's code (no oracle capture holds it): the party
/// of <see cref="PartsWorld"/> (handles 0 to 3; actor 0 selected and active) and an item on the ground (handle 200), on a map with walls and blocked ground.
/// </summary>
public sealed class HoverCursorTests
{
    private const int Ground = 200;
    private const int Walk = 1, Look = 2, Use = 3, Attack = 4;

    private sealed class Capabilities : IItemUseServices
    {
        public int Value { get; set; }

        public int ObjectFlags(int handle) => Value;
    }

    private sealed class Rig
    {
        public PartsWorld Parts { get; } = new();
        public byte[] Cells { get; } = new byte[RegionGrid.Cells];
        public Capabilities Scripts { get; } = new();
        public int Under { get; set; } = -1;
        public HoverCursor Cursor { get; }
        public GameWorld World => Parts.World;

        public Rig(int mode)
        {
            Parts.Describe(3, 120, 4, 0);
            Parts.Handle(Ground, ObjectKind.Item, 3);
            World.Map = new RegionGrid(Cells);
            World.ItemUse.Services = Scripts;
            World.Registers.SelectedActor = 0;
            World.Engine.Input.CursorSource = 0;
            World.Engine.Input.UpdateMode = (short)mode;
            // tiles: the selected actor (2, 2), a second member (6, 2), the item (5, 5)
            Place(0, 2, 2);
            Place(1, 6, 2);
            Place(Ground, 5, 5);
            Cursor = new HoverCursor(World, (_, _, _, _) => Under);
        }

        public void Place(int actor, int tileX, int tileY) => World.Actors.SetCachedPosition(actor, (ushort)(tileX * 16), (ushort)(tileY * 16));

        public void Wall(int tileX, int tileY) => Cells[tileY * RegionGrid.Width + tileX] |= RegionGrid.Flag80;

        public void Blocked(int tileX, int tileY) => Cells[tileY * RegionGrid.Width + tileX] |= RegionGrid.Flag40;
    }

    // ---- look (mode 2)

    [Fact]
    public void LookingAtNothingGivesTheNothingCursor()
    {
        Assert.Equal(HoverCursor.LookNothing, new Rig(Look).Cursor.Choose(100, 100));
    }

    [Fact]
    public void ACreatureInSightCanBeLookedAt()
    {
        var rig = new Rig(Look) { Under = 1 };
        Assert.Equal(HoverCursor.LookAt, rig.Cursor.Choose(100, 100));
    }

    [Fact]
    public void AWallBetweenTheSelectedActorAndTheObjectMakesItNothing()
    {
        var rig = new Rig(Look) { Under = 1 };
        rig.Wall(4, 2);
        Assert.Equal(HoverCursor.LookNothing, rig.Cursor.Choose(100, 100));
    }

    [Fact]
    public void AnObjectWithNeitherMenuFlagsNorTheUseTalkLookOrDoorScriptsIsNothing()
    {
        var rig = new Rig(Look) { Under = Ground };
        rig.Parts.Template(4)[8] = 0x20;                                // too big to be taken: no menu flags
        Assert.Equal(HoverCursor.LookNothing, rig.Cursor.Choose(100, 100));
        rig.Scripts.Value = 0x02;                                       // an attack script alone does not count
        Assert.Equal(HoverCursor.LookNothing, rig.Cursor.Choose(100, 100));
        foreach (var script in new[] { 0x01, 0x04, 0x08, 0x10 })
        {
            rig.Scripts.Value = script;
            Assert.Equal(HoverCursor.LookAt, rig.Cursor.Choose(100, 100));
        }
    }

    [Fact]
    public void ATakeableItemOffersTheLookCursorWithoutScripts()
    {
        var rig = new Rig(Look) { Under = Ground };
        Assert.Equal(HoverCursor.LookAt, rig.Cursor.Choose(100, 100));
    }

    [Fact]
    public void ADoorWhoseItemRecordHasTheSpecialBit8IsNothing()
    {
        var rig = new Rig(Look) { Under = Ground };
        rig.Parts.Template(4)[15] = 1;                                  // usable
        rig.World.Actors.SetTemplate(Ground, 1130);                     // the first door icon
        Assert.Equal(HoverCursor.LookAt, rig.Cursor.Choose(100, 100));
        rig.Parts.Item(3)[15] = 1;                                      // a special byte without the bit
        Assert.Equal(HoverCursor.LookAt, rig.Cursor.Choose(100, 100));
        rig.Parts.Item(3)[15] = 8;
        Assert.Equal(HoverCursor.LookNothing, rig.Cursor.Choose(100, 100));
        rig.World.Actors.SetTemplate(Ground, 5);                        // not a door: the bit does not matter
        Assert.Equal(HoverCursor.LookAt, rig.Cursor.Choose(100, 100));
    }

    // ---- attack (mode 4)

    [Fact]
    public void ThePointerOnTheActiveActorIsTheSelfCursor()
    {
        var rig = new Rig(Attack) { Under = 0 };
        Assert.Equal(HoverCursor.Self, rig.Cursor.Choose(40, 40));
    }

    [Fact]
    public void ACreatureNextToTheActiveActorIsInReach()
    {
        var rig = new Rig(Attack) { Under = 1 };
        rig.Place(1, 3, 2);
        Assert.Equal(HoverCursor.InReach, rig.Cursor.Choose(100, 100));
    }

    [Fact]
    public void ACreatureFarOffWithoutARangedWeaponIsOutOfReach()
    {
        var rig = new Rig(Attack) { Under = 1 };
        Assert.Equal(HoverCursor.OutOfReach, rig.Cursor.Choose(100, 100));
    }

    [Theory]
    [InlineData(40, 40, HoverCursor.Self)]               // tile (2, 2): the active actor's own
    [InlineData(56, 40, HoverCursor.Self)]               // tile (3, 2): next to it
    [InlineData(72, 40, HoverCursor.OutOfReach)]         // tile (4, 2): two away
    public void GroundUnderThePointerIsMeasuredFromTheActiveActorsFootprint(int x, int y, int expected)
    {
        var rig = new Rig(Attack);
        Assert.Equal(expected, rig.Cursor.Choose(x, y));
    }

    [Fact]
    public void ACreatureOutOfSightIsMeasuredAsTheGroundItStandsOn()
    {
        var rig = new Rig(Attack) { Under = 1 };
        rig.Wall(4, 2);
        // the creature at tile (6, 2) is behind the wall, so the pointer's tile (the view is at 0, 0) is what counts, here that same tile four away
        Assert.Equal(HoverCursor.OutOfReach, rig.Cursor.Choose(100, 40));
        Assert.Equal(HoverCursor.Self, rig.Cursor.Choose(56, 40));
    }

    [Fact]
    public void TheViewsOriginMovesThePointersTile()
    {
        var rig = new Rig(Attack);
        rig.World.Engine.View.X = 32;
        // the pointer at 8 is the map pixel 40, tile 2: the active actor's own
        Assert.Equal(HoverCursor.Self, rig.Cursor.Choose(8, 40));
        Assert.Equal(HoverCursor.OutOfReach, rig.Cursor.Choose(80, 40));
    }

    // ---- walk (mode 1) and the other modes

    [Fact]
    public void BlockedGroundWithNothingOnItIsTheBlockedCursor()
    {
        var rig = new Rig(Walk);
        rig.Blocked(3, 3);
        Assert.Equal(HoverCursor.Blocked, rig.Cursor.Choose(56, 56));
        Assert.Equal(HoverCursor.Default, rig.Cursor.Choose(88, 56));
        rig.Under = 1;
        Assert.Equal(HoverCursor.Default, rig.Cursor.Choose(56, 56));
    }

    [Fact]
    public void WithoutAMapEveryTileIsBlocked()
    {
        var rig = new Rig(Walk);
        rig.World.Map = null;
        Assert.Equal(HoverCursor.Blocked, rig.Cursor.Choose(56, 56));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(Use)]
    [InlineData(5)]
    public void TheOtherModesKeepTheDefaultCursor(int mode)
    {
        var rig = new Rig(mode);
        rig.Blocked(3, 3);
        rig.Under = 1;
        Assert.Equal(HoverCursor.Default, rig.Cursor.Choose(56, 56));
    }
}
