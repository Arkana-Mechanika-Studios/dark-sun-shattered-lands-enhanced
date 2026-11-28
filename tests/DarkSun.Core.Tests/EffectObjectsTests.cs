using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Time;

namespace DarkSun.Core.Tests;

/// <summary>
/// The making of an effect object of a power (sub_7FFB2), worked out by hand from its assembly; the original has no captured case for it. The actor
/// creation is replaced by a recorder that builds the object's record as the real one would.
/// </summary>
public sealed class EffectObjectsTests
{
    private const int Handle = 200;
    private const int Creature = 1;
    private const int Row = 2;
    private const short Power = 55;
    private const int Template = 0x1234;

    private sealed class Host : ICombatHost
    {
        public List<int> Sounds { get; } = [];

        public void Pump()
        {
        }

        public void Redraw()
        {
        }

        public void CenterOn(int actor)
        {
        }

        public int Menu(string title, IReadOnlyList<string> options) => 0;

        public void Message(string text)
        {
        }

        public void Sound(int id) => Sounds.Add(id);

        public void Music(int id)
        {
        }
    }

    private sealed class Fixture
    {
        public ChampionRig Rig { get; } = new();
        public Host Host { get; } = new();
        public List<string> Created { get; } = [];
        public List<string> Applied { get; } = [];
        public EffectObjects Objects { get; }
        public int Answer { get; set; } = Handle;

        public Fixture(int type = 0x34)
        {
            var visuals = new QueuedEffectVisuals(Rig.World);
            visuals.SelfApplication = (target, power, level, allegiance) => Applied.Add($"{target} {power} {level} {allegiance}");
            Objects = new EffectObjects(Rig.World, visuals) { CreateActor = Create };
            Rig.World.CombatHost = Host;
            Rig.Row(Row, Power, type);
            Rig.RowByte(Row, 3, Template & 0xFF);
            Rig.RowByte(Row, 4, Template >> 8);
            // a creature standing where the object appears
            Rig.Creature(Creature, 100, 100);
        }

        public RegionGrid Map => Rig.World.Map!;

        private int Create(int template, int handle, int x, int y, int z, int placementClass, int flags)
        {
            Created.Add($"{template:X} {handle} {x} {y} {z} {placementClass} {flags}");
            if (Answer == -1)
            {
                return -1;
            }
            // the object: half sizes 16 x 16 and offsets 8, 8; its visible record is the first
            Rig.Actor(Answer, 7, (sbyte)8);
            Rig.Actor(Answer, 8, (sbyte)8);
            Rig.Actor(Answer, 18, (sbyte)16);
            Rig.Actor(Answer, 19, (sbyte)16);
            Rig.VisibleRecords(((short)100, (short)100, (short)Answer));
            Rig.World.Actors.SetVisibleIndex(Answer, 0);
            return Answer;
        }

        public (int Due, int Kind, byte[] Payload)[] Events(int queue) =>
            [.. Enumerable.Range(0, Rig.World.Time.Queue.Count(queue)).Select(i =>
                (Rig.World.Time.Queue.Due(queue, i), (int)Rig.World.Time.Queue.Kind(queue, i), Rig.World.Time.Queue.Payload(queue, i).ToArray()))];
    }

    [Fact]
    public void APlacedObjectIsMadeFromTheRowsTemplateAndMarkedWithItsKindLevelAndGroup()
    {
        var f = new Fixture();
        var handle = f.Objects.Create(Row, -1, 100, 100, 3, 6, 5, 0, 0);
        Assert.Equal(Handle, handle);
        // sub_2E48A (template, -1, x, y, height, class 5, flags 1)
        Assert.Equal(["1234 -1 100 100 3 5 1"], f.Created);
        Assert.Equal([0x6B], f.Host.Sounds);
        var record = f.Rig.World.Actors.RecordBytes(Handle);
        Assert.Equal(Row + 1, record[14]);
        Assert.Equal(6 | 5 << 5, record[20]);
        // its first contact pass started the visual of the creature in reach: kind - 1, level, allegiance (the group)
        Assert.Equal(["1 55 6 5"], f.Applied);
    }

    [Fact]
    public void TheLevelIsCutToFiveBitsAndTheGroupToThree()
    {
        var f = new Fixture();
        f.Objects.Create(Row, -1, 100, 100, 0, 200, 0xFD, 0, 0);
        Assert.Equal(0x1F | 5 << 5, f.Rig.World.Actors.RecordBytes(Handle)[20]);
        Assert.Equal(["1 55 31 5"], f.Applied);
    }

    [Fact]
    public void ARowOfBitFourMarksFlagEightyAndBitFiveFlagFortyOnTheObjectsCell()
    {
        var f = new Fixture(0x34);
        f.Objects.Create(Row, -1, 100, 100, 0, 1, 0, 0, 0);
        // the cell is 100 / 16 = 6 on both axes
        Assert.Equal(0xC0, f.Map[6, 6]);
        Assert.Equal(0, f.Map[5, 6]);

        var onlyFour = new Fixture(0x14);
        onlyFour.Objects.Create(Row, -1, 100, 100, 0, 1, 0, 0, 0);
        Assert.Equal(0x80, onlyFour.Map[6, 6]);

        var onlyFive = new Fixture(0x24);
        onlyFive.Objects.Create(Row, -1, 100, 100, 0, 1, 0, 0, 0);
        Assert.Equal(0x40, onlyFive.Map[6, 6]);

        var neither = new Fixture(0x04);
        neither.Objects.Create(Row, -1, 100, 100, 0, 1, 0, 0, 0);
        Assert.Equal(0, neither.Map[6, 6]);
    }

    [Fact]
    public void ADurationOfZeroOrMoreQueuesTheFadeAtTheBaseTimePlusIt()
    {
        var f = new Fixture();
        f.Objects.Create(Row, 40, 100, 100, 0, 1, 0, 1, 1000);
        Assert.Empty(f.Events(0));
        var events = f.Events(1);
        var only = Assert.Single(events);
        Assert.Equal(1040, only.Due);
        Assert.Equal(TimedEventQueue.KindFade, only.Kind);
        // the handle and the word 2, then the padding
        Assert.Equal(new[] { Handle, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, only.Payload.Select(b => (int)b).ToArray());

        var zero = new Fixture();
        zero.Objects.Create(Row, 0, 100, 100, 0, 1, 0, 0, -5);
        Assert.Equal(-5, Assert.Single(zero.Events(0)).Due);
    }

    [Fact]
    public void ANegativeDurationQueuesNothing()
    {
        var f = new Fixture();
        f.Objects.Create(Row, -1, 100, 100, 0, 1, 0, 0, 1000);
        Assert.Empty(f.Events(0));
        Assert.Empty(f.Events(1));
    }

    [Fact]
    public void ADueTimeWrapsInThirtyTwoBits()
    {
        var f = new Fixture();
        f.Objects.Create(Row, 10, 100, 100, 0, 1, 0, 0, int.MaxValue);
        Assert.Equal(int.MinValue + 9, Assert.Single(f.Events(0)).Due);
    }

    [Fact]
    public void AnObjectKeptOffTheMapIsMadeFarAwayWithoutPassOrFlags()
    {
        var f = new Fixture();
        var handle = f.Objects.Create(Row, 7, EffectObjects.Unplaced, EffectObjects.Unplaced, 0xFF, 6, 5, 0, 0);
        Assert.Equal(Handle, handle);
        Assert.Equal(["1234 -1 2112 2112 0 5 1"], f.Created);
        Assert.Equal([0x6B], f.Host.Sounds);
        Assert.Equal(Row + 1, f.Rig.World.Actors.RecordBytes(Handle)[14]);
        Assert.Empty(f.Applied);
        Assert.All(f.Map.Bytes.ToArray(), cell => Assert.Equal(0, cell));
        Assert.Equal(7, Assert.Single(f.Events(0)).Due);
    }

    [Fact]
    public void OnlyAllThreeOfTheMarkersMakeAnObjectKeptOffTheMap()
    {
        var f = new Fixture();
        // a pair of -1 with a height of 0 is a place like any other, in the cell (0, 0)
        f.Objects.Create(Row, -1, -1, -1, 0, 1, 0, 0, 0);
        Assert.Equal(["1234 -1 -1 -1 0 5 1"], f.Created);
        Assert.Equal(0xC0, f.Map[0, 0]);
    }

    [Theory]
    [InlineData(0xC0, -1)]
    [InlineData(0x40, Handle)]
    [InlineData(0x80, Handle)]
    [InlineData(0x00, Handle)]
    public void AnObjectIsRefusedWhereTheCellHoldsBothFlagFortyAndFlagEighty(int flags, int expected)
    {
        var f = new Fixture();
        RegionGrid.SetFlag(f.Map, 6, 6, (byte)flags);
        Assert.Equal(expected, f.Objects.Create(Row, -1, 100, 100, 0, 1, 0, 0, 0));
        Assert.Equal(expected == -1 ? 0 : 1, f.Created.Count);
        Assert.Equal(expected == -1 ? 0 : 1, f.Host.Sounds.Count);
    }

    [Fact]
    public void AnObjectKeptOffTheMapIgnoresTheFlagsOfTheCellItsPairNames()
    {
        var f = new Fixture();
        RegionGrid.SetFlag(f.Map, 0, 0, 0xC0);
        Assert.Equal(Handle, f.Objects.Create(Row, -1, EffectObjects.Unplaced, EffectObjects.Unplaced, 0xFF, 1, 0, 0, 0));
    }

    [Fact]
    public void ACreationThatFailsMakesNoSoundAndQueuesNothing()
    {
        var f = new Fixture { Answer = -1 };
        Assert.Equal(-1, f.Objects.Create(Row, 5, 100, 100, 0, 1, 0, 0, 0));
        Assert.Empty(f.Host.Sounds);
        Assert.Empty(f.Events(0));
        Assert.Equal(0, f.Map[6, 6]);
    }

    [Fact]
    public void AKindOfNoneUsesThePlainTemplateAndMarksNoKind()
    {
        var f = new Fixture();
        f.Objects.Create(EffectObjects.NoKind, -1, 100, 100, 0, 1, 0, 0, 0);
        Assert.Equal(["1F40 -1 100 100 0 5 1"], f.Created);
        // kind + 1 wraps to 0
        Assert.Equal(0, f.Rig.World.Actors.RecordBytes(Handle)[14]);
    }

    [Fact]
    public void ACellOutsideTheRegionIsNotBlocked()
    {
        // a cell outside the region reads flag 40 as set and flag 80 as clear, so the object is made and marks nothing
        var f = new Fixture(0x34);
        Assert.Equal(Handle, f.Objects.Create(Row, -1, 3000, 3000, 0, 1, 0, 0, 0));
        Assert.All(f.Map.Bytes.ToArray(), cell => Assert.Equal(0, cell));
    }

    [Fact]
    public void ThePositionIsDividedBySixteenTruncatingTowardZero()
    {
        var f = new Fixture(0x14);
        // -15 / 16 = 0 for a signed word
        f.Objects.Create(Row, -1, 15, -15, 0, 1, 0, 0, 0);
        Assert.Equal(0x80, f.Map[0, 0]);
    }
}
