using System.Buffers.Binary;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The castable-now test of a power (sub_68024) and the visible effect objects of a box (sub_7FDCB), worked out by hand from the assembly of both.
/// </summary>
public sealed class PowerChecksTests
{
    [Fact]
    public void APartyMemberCastsAnythingWhileTheUnlimitedWordIsSet()
    {
        var rig = new ChampionRig();
        rig.World.CombatAi.Book.PartyUnlimited = true;
        Assert.True(rig.World.Powers.CastableNow(2, 10));
        // a handle of 4 or more has no such privilege
        Assert.False(rig.World.Powers.CastableNow(4, 10));
    }

    [Fact]
    public void ANormalPowerNeedsToBeHeld()
    {
        var rig = new ChampionRig();
        Assert.False(rig.World.Powers.CastableNow(1, 10));
        rig.World.CombatAi.Book.PartyBytes[1 * 0x8A + 10] = 0x31;
        Assert.True(rig.World.Powers.CastableNow(1, 10));
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(0xC, true)]
    [InlineData(0xD, false)]
    [InlineData(0xE, false)]
    [InlineData(0xF, true)]
    [InlineData(0x1B, true)]
    [InlineData(0x1C, false)]
    [InlineData(0x2A, true)]
    [InlineData(0x2C, false)]
    public void PowerFortyNineAlsoNeedsAListedRegion(int region, bool castable)
    {
        var rig = new ChampionRig();
        rig.World.CombatAi.Book.PartyBytes[0x49] = 0x11;
        rig.World.Registers.RegionContext = (short)region;
        Assert.Equal(castable, rig.World.Powers.CastableNow(0, 0x49));
        // another held power does not look at the region
        rig.World.CombatAi.Book.PartyBytes[0x48] = 0x11;
        Assert.True(rig.World.Powers.CastableNow(0, 0x48));
    }

    // objects 100.. are effect objects of kind 1; the box tests their records' x, y
    private static ChampionRig BoxRig(params (short X, short Y, short Owner)[] records)
    {
        var rig = new ChampionRig();
        for (var handle = 100; handle < 110; handle++)
        {
            rig.Actor(handle, 14, (byte)1);
        }
        rig.VisibleRecords(records);
        return rig;
    }

    [Fact]
    public void TheBoxListsTheEffectObjectsInsideItInRecordOrder()
    {
        var rig = BoxRig((10, 10, 100), (50, 20, 101), (300, 20, 102), (60, 70, 103), (30, 30, 104));
        var list = new List<(int Handle, int Distance)>();
        Assert.Equal(3, rig.World.Powers.VisibleBox(0, 0, 0, 100, 60, list));
        Assert.Equal([100, 101, 104], list.Select(e => e.Handle));
    }

    [Fact]
    public void AnObjectWithoutAnOwnerOrAKindOrListedBeforeIsSkipped()
    {
        var rig = BoxRig((10, 10, 100), (11, 11, -1), (12, 12, 105), (13, 13, 100));
        rig.Actor(105, 14, (byte)0);
        var list = new List<(int Handle, int Distance)>();
        Assert.Equal(1, rig.World.Powers.VisibleBox(0, 0, 0, 100, 100, list));
        Assert.Equal([100], list.Select(e => e.Handle));
    }

    [Fact]
    public void TheDamageBitKeepsOnlyObjectsWhoseRowHasBitSixOfByteTwo()
    {
        var rig = BoxRig((10, 10, 100), (20, 20, 101));
        rig.Actor(101, 14, (byte)2);
        rig.RowByte(1, 2, 0x00);
        rig.RowByte(2, 2, 0x40);
        var list = new List<(int Handle, int Distance)>();
        // no damage bit in descriptor 3's word +0x1A: both objects count
        Assert.Equal(2, rig.World.Powers.VisibleBox(3, 0, 0, 100, 100, list));
        BinaryPrimitives.WriteInt16LittleEndian(rig.Descriptors.AsSpan(3 * 32 + 0x1A), 2);
        rig.World.PowerTable = DarkSun.Core.World.Combat.ExecutablePowerTable.FromRecords(rig.Descriptors);
        Assert.Equal(1, rig.World.Powers.VisibleBox(3, 0, 0, 100, 100, list));
        Assert.Equal([101], list.Select(e => e.Handle));
    }

    [Fact]
    public void TheBoxIsOrderedAsTheOriginalOrdersItWhichIsWrongForReversedX()
    {
        // x1 = 100 above x2 = 50: the box becomes the column x = 100 with the top edge 50 (and the bottom edge 200)
        var rig = BoxRig((100, 60, 100), (80, 60, 101), (100, 40, 102), (100, 200, 103));
        var list = new List<(int Handle, int Distance)>();
        Assert.Equal(2, rig.World.Powers.VisibleBox(0, 100, 0, 50, 200, list));
        Assert.Equal([100, 103], list.Select(e => e.Handle));
    }

    [Fact]
    public void ReversedYIsOrderedProperly()
    {
        var rig = BoxRig((10, 30, 100), (10, 80, 101));
        var list = new List<(int Handle, int Distance)>();
        Assert.Equal(1, rig.World.Powers.VisibleBox(0, 0, 50, 20, 0, list));
        Assert.Equal([100], list.Select(e => e.Handle));
    }

    [Fact]
    public void TheListStopsAtSixtyFourAndOnlyTheFirstThreeHundredTwentyRecordsAreScanned()
    {
        var rig = new ChampionRig();
        for (var handle = 0; handle < 200; handle++)
        {
            rig.Actor(handle, 14, (byte)1);
        }
        rig.VisibleRecords([.. Enumerable.Range(0, 100).Select(i => ((short)5, (short)5, (short)i))]);
        var list = new List<(int Handle, int Distance)>();
        Assert.Equal(64, rig.World.Powers.VisibleBox(0, 0, 0, 10, 10, list));
        Assert.Equal(63, list[^1].Handle);
        // an object in record 320 is never reached
        rig.VisibleRecords([.. Enumerable.Range(0, 321).Select(i => i == 320 ? ((short)5, (short)5, (short)150) : ((short)500, (short)500, (short)(i % 100)))]);
        Assert.Equal(0, rig.World.Powers.VisibleBox(0, 0, 0, 10, 10, list));
    }
}
