using DarkSun.Core.World;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Time;

namespace DarkSun.Core.Tests;

/// <summary>
/// The trail animation of an effect visual (sub_7DFBA), worked out by hand from its assembly; the original has no captured case for it. The actor creation is replaced by a
/// recorder, as in <see cref="EffectObjectsTests"/>, and the host's redraws are logged.
/// </summary>
public sealed class EffectTrailTests
{
    private const int Handle = 200;
    private const int Row = 2;
    private const short Power = 55;
    private const int Template = 0x1234;

    private sealed class Redraw(List<string> log) : IHoverHost
    {
        public int Answer { get; set; }

        public void RestorePanels() => log.Add("restore");

        public int RedrawView(int viewX, int viewY)
        {
            log.Add($"rectangles {viewX},{viewY}");
            return Answer;
        }

        public void DrawPanels() => log.Add("panels");
    }

    private sealed class Host(List<string> log) : IRequestHost
    {
        public bool CursorOverrideActive() => false;

        public int CursorOverrideResource() => 0;

        public void ReleaseOverlayBuffer()
        {
        }

        public void SetCursor(int resource, bool service)
        {
        }

        public short LoadAnimation(int resource) => 0;

        public ushort AnimationSelector(int slot, int entry) => 0;

        public int ResolveItemTemplate(int actor) => 0;

        public int CreateView(int template, int x, int y) => -1;

        public void RedrawView() => log.Add("view");

        public void AnimateView(int actor)
        {
        }

        public void ReleaseView() => log.Add("release");

        public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) => -1;
    }

    private sealed class Fixture
    {
        public ChampionRig Rig { get; } = new();
        public List<string> Log { get; } = [];
        public List<string> Applied { get; } = [];
        public List<string> Created { get; } = [];
        public Redraw Hover { get; }
        public EffectTrail Trail { get; }
        public int Answer { get; set; } = Handle;

        public Fixture(int type = 0x04)
        {
            Hover = new Redraw(Log);
            Rig.World.Engine.Host = new Host(Log);
            var visuals = new QueuedEffectVisuals(Rig.World) { SelfApplication = (target, power, level, allegiance) => Applied.Add($"{target} {power} {level} {allegiance}") };
            var objects = new EffectObjects(Rig.World, visuals) { CreateActor = Create };
            var stepping = new AnimationStepping(Rig.World, NullWorldUpdateHost.Instance, () => -1, _ => { });
            Trail = new EffectTrail(Rig.World, stepping, Hover, visuals, objects, new VisualRecords(Rig.World.Actors, Rig.World.Resolver.Visible));
            Rig.Row(Row, Power, type);
            Rig.RowByte(Row, 3, Template & 0xFF);
            Rig.RowByte(Row, 4, Template >> 8);
            Rig.World.Engine.View.X = 40;
            Rig.World.Engine.View.Y = 24;
        }

        public RegionGrid Map => Rig.World.Map!;

        public VisibleObjects Visible => Rig.World.Resolver.Visible;

        public void Play(short x, short y, (short X, short Y)[] points, short frames = 0, int damage = 0, short gate = 0, byte level = 6, byte allegiance = 5, int count = -1) =>
            Trail.Play(x, y, points, (short)(count < 0 ? points.Length : count), frames, damage, gate, Row, level, allegiance);

        // the object off the map: half sizes 16 x 16, offsets 8 x 8, its record the first of the list
        private int Create(int template, int handle, int x, int y, int z, int placementClass, int flags)
        {
            Created.Add($"{template:X} {handle} {x} {y} {z} {placementClass} {flags}");
            if (Answer == -1)
            {
                return -1;
            }
            Rig.Actor(Answer, 7, (sbyte)8);
            Rig.Actor(Answer, 8, (sbyte)8);
            Rig.Actor(Answer, 18, (sbyte)16);
            Rig.Actor(Answer, 19, (sbyte)16);
            Rig.VisibleRecords(((short)2112, (short)2112, (short)Answer));
            Rig.World.Actors.SetVisibleIndex(Answer, 0);
            return Answer;
        }

        public List<(short X, short Y)> Records() =>
            [.. Enumerable.Range(0, Visible.Count).Select(i => Visible.Get(i)).Where(record => record.Owner == Handle).Select(record => ((short)record.X, (short)record.Y))];
    }

    [Fact]
    public void TheObjectIsMadeOffTheMapOfTheRowsKindWithTheLevelAndAllegiance()
    {
        var f = new Fixture();

        f.Play(100, 100, []);

        Assert.Equal(["1234 -1 2112 2112 0 5 1"], f.Created);
        var record = f.Rig.World.Actors.RecordBytes(Handle);
        Assert.Equal(Row + 1, record[14]);
        Assert.Equal(6 | 5 << 5, record[20]);
    }

    [Fact]
    public void TheDurationIsTheDamagePlusTheAbsoluteFramesAndGatePlusOneFromTheClockOverItsDivisor()
    {
        var f = new Fixture();
        f.Rig.World.Registers.Time = 1000;
        var divisor = f.Rig.World.Time.DivisorOf(0);

        f.Play(100, 100, [], frames: -3, damage: 100, gate: -4);

        var queue = f.Rig.World.Time.Queue;
        Assert.Equal(1, queue.Count(0));
        Assert.Equal(1000 / divisor + 100 + 3 + 4 + 1, queue.Due(0, 0));
        Assert.Equal(TimedEventQueue.KindFade, queue.Kind(0, 0));
    }

    [Fact]
    public void AHandleBelowZeroSkipsThePointsButStillRedrawsAndReleasesTheView()
    {
        var f = new Fixture { Answer = -1 };

        f.Play(100, 100, [(0, 0), (16, 0)]);

        Assert.Equal(["view", "release"], f.Log);
        Assert.Empty(f.Records());
    }

    [Fact]
    public void EachReachablePointGetsAVisualRecordOfTheObjectAtThePoint()
    {
        var f = new Fixture();

        f.Play(100, 100, [(0, 0), (20, 4), (-4, 30)]);

        Assert.Equal([(100, 100), (120, 104), (96, 130)], f.Records().Where(p => p.X != 2112).OrderBy(p => p.X == 100 ? 0 : p.X == 120 ? 1 : 2).ToArray());
        Assert.Equal(["view", "release"], f.Log.Skip(f.Log.Count - 2));
    }

    [Fact]
    public void ThePointIsASumOfSixteenBitWords()
    {
        var f = new Fixture();

        f.Play(unchecked((short)0xFFF0), 64, [(0x20, 0)], count: 1);

        // -16 + 32 = 16, the cell (1, 4)
        Assert.Contains(f.Records(), p => p.X == 16 && p.Y == 64);
    }

    [Fact]
    public void APointOnACellOfFlagFortyIsSkipped()
    {
        var f = new Fixture();
        RegionGrid.SetFlag(f.Map, 7, 6, RegionGrid.Flag40);

        f.Play(100, 100, [(0, 0), (16, 0)]);

        var points = f.Records().Where(p => p.X != 2112).ToArray();
        Assert.Equal([((short)100, (short)100)], points);
    }

    [Fact]
    public void FlagTwentyDoesNotLetACellOfFlagFortyThroughSinceItsAnswerIsNeverOne()
    {
        var f = new Fixture();
        RegionGrid.SetFlag(f.Map, 7, 6, (byte)(RegionGrid.Flag40 | RegionGrid.Flag20));

        f.Play(100, 100, [(16, 0)]);

        Assert.DoesNotContain(f.Records(), p => p.X == 116);
    }

    [Fact]
    public void APointBehindAWallOfTheLineFromTheOriginIsSkipped()
    {
        var f = new Fixture();
        // the line from the cell (6, 6) to (9, 6) crosses the cell (8, 6)
        RegionGrid.SetFlag(f.Map, 8, 6, RegionGrid.Flag80);

        f.Play(100, 100, [(0, 0), (48, 0), (16, 0)]);

        var points = f.Records().Where(p => p.X != 2112).ToArray();
        Assert.DoesNotContain(points, p => p.X == 148);
        Assert.Contains(points, p => p.X == 116);
    }

    [Fact]
    public void ARowWithBitFiveMarksFlagFortyOnTheCellOfEachRecord()
    {
        var f = new Fixture(0x24);

        f.Play(100, 100, [(0, 0), (32, 0)]);

        Assert.Equal(RegionGrid.Flag40, f.Map[6, 6] & RegionGrid.Flag40);
        Assert.Equal(RegionGrid.Flag40, f.Map[8, 6] & RegionGrid.Flag40);
        Assert.Equal(0, f.Map[7, 6]);
    }

    [Fact]
    public void ARowWithBitFourMarksFlagEightyOnTheCellOfEveryRecordOfTheObjectAfterThePoints()
    {
        var f = new Fixture(0x14);

        f.Play(100, 100, [(0, 0), (32, 0)]);

        Assert.Equal(RegionGrid.Flag80, f.Map[6, 6] & RegionGrid.Flag80);
        Assert.Equal(RegionGrid.Flag80, f.Map[8, 6] & RegionGrid.Flag80);
        // the object's own record, off the map at (2112, 2112) is the cell (132, 132), outside the region
        Assert.Equal(0, f.Map[7, 6]);
    }

    [Fact]
    public void ARowWithNeitherBitMarksNoCell()
    {
        var f = new Fixture(0x04);

        f.Play(100, 100, [(0, 0), (32, 0)]);

        Assert.All(f.Map.Bytes.ToArray(), cell => Assert.Equal(0, cell));
    }

    [Fact]
    public void TheContactPassOfAPointsRecordStartsTheVisualOfACreatureInReach()
    {
        var f = new Fixture();
        f.Rig.Creature(2, 200, 200);

        f.Play(200, 200, [(0, 0)]);

        Assert.Equal(["2 55 6 5"], f.Applied);
    }

    [Fact]
    public void TheViewIsRedrawnWhenTheCountPassesTheFramesAndTheCountStartsAgain()
    {
        var f = new Fixture();

        // frames 1: the points 0 and 1 count up, the point 2 redraws (the count 2 is above 1), the points 3 and 4 count up, the point 5 redraws
        f.Play(100, 100, [(0, 0), (1, 0), (2, 0), (3, 0), (4, 0), (5, 0), (6, 0)], frames: 1);

        Assert.Equal(["rectangles 40,24", "panels", "rectangles 40,24", "panels", "view", "release"], f.Log);
    }

    [Fact]
    public void TheInterfacePanelsAreDrawnOnlyWhenTheRedrawDidNotDrawThem()
    {
        var f = new Fixture();
        f.Hover.Answer = 1;

        f.Play(100, 100, [(0, 0), (1, 0), (2, 0)], frames: 1);

        Assert.Equal(["rectangles 40,24", "view", "release"], f.Log);
    }

    [Fact]
    public void AFramesLimitBelowZeroRedrawsAtEveryPoint()
    {
        var f = new Fixture();

        f.Play(100, 100, [(0, 0), (1, 0)], frames: -1);

        Assert.Equal(["rectangles 40,24", "panels", "rectangles 40,24", "panels", "view", "release"], f.Log);
    }

    [Fact]
    public void ASkippedPointDoesNotCountTowardTheRedraw()
    {
        var f = new Fixture();
        RegionGrid.SetFlag(f.Map, 7, 6, RegionGrid.Flag40);

        f.Play(100, 100, [(16, 0), (16, 0), (0, 0)], frames: 0);

        // only the third point is reachable; the count 0 is not above 0, so there is no redraw
        Assert.Equal(["view", "release"], f.Log);
    }
}
