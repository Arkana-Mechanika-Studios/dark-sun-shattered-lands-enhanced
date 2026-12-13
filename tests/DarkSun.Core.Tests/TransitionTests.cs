using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// The screen transition effects (Transition): the rectangles and spans the wipe routines copy and the edge tables the builders fill, as the symbolic
/// assembly and the matched C read. The original has no captured case for any of them (NOT REPLAYABLE: the gap audit lists no case for these offsets).
/// </summary>
public sealed class TransitionTests
{
    private sealed class Video : ITransitionVideo
    {
        private readonly Dictionary<int, (int Parent, ScreenRect? Area)> _surfaces = [];
        private int _next = 100;

        public List<string> Log { get; } = [];
        public List<(int Source, int Destination, ScreenRect? Area)> Copies { get; } = [];
        public Func<int, ScreenRect, bool> Fits { get; set; } = (_, _) => true;
        public Dictionary<(int Surface, int X, int Y), int> Pixels { get; } = [];
        public List<(int Surface, int X, int Y, int Colour)> Puts { get; } = [];

        public int CreateSubSurface(int parent, ScreenRect area)
        {
            if (!Fits(parent, area))
            {
                Log.Add($"create {parent} {area.Left},{area.Top},{area.Right},{area.Bottom} -> -1");
                return -1;
            }
            var handle = _next++;
            _surfaces[handle] = (parent, area);
            Log.Add($"create {parent} {area.Left},{area.Top},{area.Right},{area.Bottom} -> {handle}");
            return handle;
        }

        public void CopySurface(int source, int destination)
        {
            var from = _surfaces.GetValueOrDefault(source, (source, null));
            var to = _surfaces.GetValueOrDefault(destination, (destination, null));
            Assert.Equal(from.Item2, to.Item2);
            Copies.Add((from.Item1, to.Item1, from.Item2));
            Log.Add($"copy {source} {destination}");
        }

        public void ReleaseSurface(int surface) => Log.Add($"release {surface}");

        public int CreateSurface(ScreenRect area) => throw new NotSupportedException();

        public void SetSurfaceLeft(int surface, short value) => throw new NotSupportedException();

        public void SetSurfaceRight(int surface, short value) => throw new NotSupportedException();

        public void SetSurfaceTop(int surface, short value) => throw new NotSupportedException();

        public void SetSurfaceBottom(int surface, short value) => throw new NotSupportedException();

        public int GetPixel(int surface, int x, int y) => Pixels.GetValueOrDefault((surface, x, y), x * 1000 + y);

        public void PutPixel(int surface, int x, int y, int colour) => Puts.Add((surface, x, y, colour));
    }

    private sealed class Tracer(params (short X, short Y)[] points) : ILineTracer
    {
        public List<(int X1, int Y1, int X2, int Y2, int Capacity)> Requests { get; } = [];
        public bool Nothing { get; set; }

        public IReadOnlyList<(short X, short Y)>? Trace(int x1, int y1, int x2, int y2, int capacityBytes)
        {
            Requests.Add((x1, y1, x2, y2, capacityBytes));
            return Nothing ? null : points;
        }
    }

    private static (TransitionState State, Video Video, Transition Transition) Effects(Tracer? tracer = null)
    {
        var state = new TransitionState();
        var video = new Video();
        return (state, video, new Transition(state, video, tracer ?? new Tracer()));
    }

    private static ScreenRect R(int left, int top, int right, int bottom) => new((short)left, (short)top, (short)right, (short)bottom);

    private static (int Left, int Right) Edge(EdgeTable table, int row) => (table.Left(row), table.Right(row));

    private static EdgeTable Table(params (int Row, int Left, int Right)[] rows)
    {
        var table = new EdgeTable();
        foreach (var (row, left, right) in rows)
        {
            table.Set(row, (short)left, (short)right);
        }
        return table;
    }

    [Theory]
    [InlineData(-5, 0x13F, 0)]
    [InlineData(0, 0x13F, 0)]
    [InlineData(100, 0x13F, 100)]
    [InlineData(0x13F, 0x13F, 0x13F)]
    [InlineData(0x140, 0x13F, 0x13F)]
    [InlineData(0x7FFF, 0xC7, 0xC7)]
    [InlineData(-0x8000, 0xC7, 0)]
    public void AWordIsLimitedToZeroAndTheMaximum(int value, int maximum, int expected)
    {
        var word = (short)value;
        Transition.Clamp(ref word, maximum);
        Assert.Equal(expected, word);
    }

    [Fact]
    public void TheConstantSuccessHandlerAnswersOne() => Assert.Equal(1, Transition.Succeed());

    [Fact]
    public void ARectangleOfPixelsIsCopiedRowByRowToTheHiddenPage()
    {
        var (_, video, transition) = Effects();
        video.Pixels[(0, 11, 5)] = 77;
        transition.CopyPixels(0, 10, 5, 12, 6);
        Assert.Equal(
            [(1, 10, 5, 10005), (1, 11, 5, 77), (1, 12, 5, 12005), (1, 10, 6, 10006), (1, 11, 6, 11006), (1, 12, 6, 12006)],
            video.Puts);
    }

    [Theory]
    [InlineData(5, 0, 4, 3)]
    [InlineData(0, 5, 3, 4)]
    public void AnEmptyRectangleOfPixelsCopiesNothing(int left, int top, int right, int bottom)
    {
        var (_, video, transition) = Effects();
        transition.CopyPixels(0, left, top, right, bottom);
        Assert.Empty(video.Puts);
    }

    [Fact]
    public void ARectangleCopyMakesTwoSubSurfacesCopiesThemAndReleasesTheDestinationFirst()
    {
        var (_, video, transition) = Effects();
        transition.CopyRectangle(0, 1, R(10, 20, 30, 40));
        Assert.Equal(
            ["create 0 10,20,30,40 -> 100", "create 1 10,20,30,40 -> 101", "copy 100 101", "release 101", "release 100"],
            video.Log);
        Assert.Equal([(0, 1, (ScreenRect?)R(10, 20, 30, 40))], video.Copies);
    }

    [Fact]
    public void ARectangleOutsideEitherSurfaceCopiesTheWholeSurfaceAndReleasesWhatWasMade()
    {
        var (_, video, transition) = Effects();
        video.Fits = (parent, _) => parent == 0;               // the destination refuses
        transition.CopyRectangle(0, 1, R(0, 0, 400, 10));
        Assert.Equal(["create 0 0,0,400,10 -> 100", "create 1 0,0,400,10 -> -1", "copy 0 1", "release 100"], video.Log);
        video.Log.Clear();
        video.Fits = (parent, _) => parent == 1;               // the source refuses
        transition.CopyRectangle(0, 1, R(0, 0, 400, 10));
        Assert.Equal(["create 0 0,0,400,10 -> -1", "create 1 0,0,400,10 -> 101", "copy 0 1", "release 101"], video.Log);
    }

    [Fact]
    public void TwoRectanglesAreMadeInTheOriginalsOrderAndReleasedInReverse()
    {
        var (_, video, transition) = Effects();
        transition.CopyTwoRectangles(0, 1, R(1, 2, 3, 4), R(5, 6, 7, 8));
        Assert.Equal(
            [
                "create 0 1,2,3,4 -> 100", "create 1 1,2,3,4 -> 101", "create 0 5,6,7,8 -> 102", "create 1 5,6,7,8 -> 103",
                "copy 100 101", "copy 102 103", "release 103", "release 102", "release 101", "release 100",
            ],
            video.Log);
    }

    [Fact]
    public void TwoRectanglesWithOneOutsideCopyTheWholeSurfaceAndLeakTheOthers()
    {
        var (_, video, transition) = Effects();
        video.Fits = (_, area) => area.Left != 5;
        transition.CopyTwoRectangles(0, 1, R(1, 2, 3, 4), R(5, 6, 7, 8));
        Assert.Equal(
            [
                "create 0 1,2,3,4 -> 100", "create 1 1,2,3,4 -> 101", "create 0 5,6,7,8 -> -1", "create 1 5,6,7,8 -> -1", "copy 0 1",
            ],
            video.Log);
    }

    [Fact]
    public void FourRectanglesAreMadeInTheOriginalsOrderAndReleasedInReverse()
    {
        var (_, video, transition) = Effects();
        transition.CopyFourRectangles(0, 1, R(1, 1, 1, 1), R(2, 2, 2, 2), R(3, 3, 3, 3), R(4, 4, 4, 4));
        Assert.Equal(
            [
                "create 0 1,1,1,1 -> 100", "create 1 1,1,1,1 -> 101", "create 0 2,2,2,2 -> 102", "create 1 2,2,2,2 -> 103",
                "create 0 3,3,3,3 -> 104", "create 1 3,3,3,3 -> 105", "create 0 4,4,4,4 -> 106", "create 1 4,4,4,4 -> 107",
                "copy 100 101", "copy 102 103", "copy 104 105", "copy 106 107",
                "release 107", "release 106", "release 105", "release 104", "release 103", "release 102", "release 101", "release 100",
            ],
            video.Log);
    }

    [Fact]
    public void FourRectanglesWithTheLastOutsideCopyTheWholeSurface()
    {
        var (_, video, transition) = Effects();
        video.Fits = (_, area) => area.Left != 4;
        transition.CopyFourRectangles(0, 1, R(1, 1, 1, 1), R(2, 2, 2, 2), R(3, 3, 3, 3), R(4, 4, 4, 4));
        Assert.Equal("copy 0 1", video.Log[^1]);
        Assert.DoesNotContain(video.Log, line => line.StartsWith("release", StringComparison.Ordinal));
        Assert.Equal(9, video.Log.Count);
    }

    // The wipe rectangle: the current rectangle is (10, 20, 300, 180), the previous one (5, 15, 290, 170) unless a test says otherwise.
    private static (TransitionState State, Video Video, Transition Transition) Wipe(ScreenRect current, ScreenRect previous)
    {
        var effects = Effects();
        effects.State.Current = current;
        effects.State.Previous = previous;
        return effects;
    }

    [Theory]
    [InlineData(-1, 15, 290, 170)]
    [InlineData(5, -1, 290, 170)]
    [InlineData(5, 15, -1, 170)]
    // the original's tests of these three edges jump to the swap before the copy, as an unset bottom does (differential cine-v1-1)
    public void AWipeStepWithAnUnsetPreviousEdgeCopiesTheWholeCurrentRectangleSwappedForTheUpwardSlides(int left, int top, int right, int bottom)
    {
        var (state, video, transition) = Wipe(R(10, 20, 300, 180), R(left, top, right, bottom));
        transition.UpdateWipeRectangle(4);
        Assert.Equal([(0, 1, (ScreenRect?)R(10, 20, 300, 180))], video.Copies);
        Assert.Equal(R(10, 20, 300, 180), state.Previous);
        state.Previous = R(left, top, right, bottom);
        video.Copies.Clear();
        transition.UpdateWipeRectangle(2);
        Assert.Equal([(0, 1, (ScreenRect?)R(10, 180, 300, 20))], video.Copies);
    }

    [Fact]
    public void AWipeStepWithAnUnsetPreviousBottomCopiesTheWholeCurrentRectangleSwappedForTheUpwardSlides()
    {
        var (state, video, transition) = Wipe(R(10, 20, 300, 180), R(5, 15, 290, -1));
        transition.UpdateWipeRectangle(4);
        Assert.Equal([(0, 1, (ScreenRect?)R(10, 20, 300, 180))], video.Copies);
        Assert.Equal(R(10, 20, 300, 180), state.Previous);
        video.Copies.Clear();
        transition.UpdateWipeRectangle(2);
        Assert.Equal([(0, 1, (ScreenRect?)R(10, 180, 300, 20))], video.Copies);
        video.Copies.Clear();
        transition.UpdateWipeRectangle(5);
        Assert.Equal(R(10, 180, 300, 20), video.Copies[0].Area);
    }

    [Theory]
    [InlineData(4, 5, 20, 300, 170)]       // left from the previous (current left > 0), bottom from the previous (current bottom < 199)
    [InlineData(3, 10, 15, 290, 180)]      // right from the previous (current right < 319), top from the previous (current top > 0)
    [InlineData(2, 5, 170, 300, 20)]       // left from the previous, bottom from the previous (current bottom > 0), then top and bottom swapped
    [InlineData(5, 10, 180, 290, 15)]      // right from the previous, top from the previous (current top < 199), then swapped
    public void AWipeStepTakesTheEdgesThatHaveMovedFromThePreviousRectangle(int direction, int left, int top, int right, int bottom)
    {
        var (state, video, transition) = Wipe(R(10, 20, 300, 180), R(5, 15, 290, 170));
        transition.UpdateWipeRectangle((byte)direction);
        Assert.Equal([(0, 1, (ScreenRect?)R(left, top, right, bottom))], video.Copies);
        Assert.Equal(R(10, 20, 300, 180), state.Previous);
    }

    [Fact]
    public void AWipeStepKeepsTheCurrentEdgesThatSitOnTheScreenBorder()
    {
        var (_, video, transition) = Wipe(R(0, 0, 319, 199), R(5, 15, 290, 170));
        transition.UpdateWipeRectangle(4);                       // left is 0 (not > 0), bottom is 199 (not < 199)
        Assert.Equal(R(0, 0, 319, 199), video.Copies[0].Area);
        video.Copies.Clear();
        transition.UpdateWipeRectangle(3);                       // right is 319 (not < 319), top is 0 (not > 0)
        Assert.Equal(R(0, 0, 319, 199), video.Copies[0].Area);
    }

    [Fact]
    public void AWipeStepWithAnotherDirectionAndACompletePreviousRectangleDoesNothing()
    {
        var (state, video, transition) = Wipe(R(10, 20, 300, 180), R(5, 15, 290, 170));
        transition.UpdateWipeRectangle(7);
        Assert.Empty(video.Log);
        Assert.Equal(R(5, 15, 290, 170), state.Previous);
    }

    [Fact]
    public void AnotherDirectionWithAnUnsetPreviousBottomCopiesTheCurrentRectangleUnchanged()
    {
        var (state, video, transition) = Wipe(R(10, 20, 300, 180), R(5, 15, 290, -1));
        transition.UpdateWipeRectangle(0);
        Assert.Equal(R(10, 20, 300, 180), video.Copies[0].Area);
        Assert.Equal(R(10, 20, 300, 180), state.Previous);
    }

    [Theory]
    [InlineData(2, 290, 15, 300, 170, 5, 170, 300, 180)]
    [InlineData(3, 10, 20, 5, 170, 10, 170, 300, 180)]
    [InlineData(4, 10, 20, 300, 15, 290, 15, 300, 180)]
    [InlineData(5, 10, 20, 290, 15, 10, 15, 5, 180)]
    public void ACornerSlideCopiesTheTwoStripsOutsideTheOldRectangle(int direction, int l1, int t1, int r1, int b1, int l2, int t2, int r2, int b2)
    {
        var (_, video, transition) = Effects();
        Assert.Equal(1, transition.CopyExposedCorner((byte)direction, 0, 1, R(10, 20, 300, 180), R(5, 15, 290, 170)));
        // the second strip is created after the first (the log lists the creations in the order of the original)
        Assert.Equal(
            [$"create 0 {l1},{t1},{r1},{b1} -> 100", $"create 1 {l1},{t1},{r1},{b1} -> 101", $"create 0 {l2},{t2},{r2},{b2} -> 102", $"create 1 {l2},{t2},{r2},{b2} -> 103"],
            video.Log.Take(4));
    }

    [Fact]
    public void ACornerSlideWithAnUnsetOldRectangleCopiesTheWholeNewOneAndAnotherDirectionCopiesNothing()
    {
        var (_, video, transition) = Effects();
        Assert.Equal(1, transition.CopyExposedCorner(3, 0, 1, R(10, 20, 300, 180), R(5, -1, 290, 170)));
        Assert.Equal(R(10, 20, 300, 180), video.Copies[0].Area);
        video.Log.Clear();
        Assert.Equal(1, transition.CopyExposedCorner(9, 0, 1, R(10, 20, 300, 180), R(5, 15, 290, 170)));
        Assert.Empty(video.Log);
    }

    private static string[] Creations(Video video, int parent) =>
        video.Log.Where(line => line.StartsWith($"create {parent} ", StringComparison.Ordinal)).Select(line => line[(line.IndexOf(' ', 7) + 1)..line.IndexOf(" ->", StringComparison.Ordinal)]).ToArray();

    [Fact]
    public void ABandsStepInDirectionOneCopiesTheFourBandsAroundTheOldRectangle()
    {
        var (_, video, transition) = Effects();
        transition.CopyExposedBands(1, 0, 1, R(10, 20, 300, 180), R(40, 50, 250, 150));
        Assert.Equal(["10,20,300,50", "10,150,300,180", "10,50,40,150", "250,50,300,150"], Creations(video, 0));
    }

    [Fact]
    public void ABandsStepInDirectionZeroSplitsAroundTheNewRectangleOrTheOldOneOrTheWholeScreen()
    {
        var (_, video, transition) = Effects();
        transition.CopyExposedBands(0, 0, 1, R(10, 20, 300, 180), R(40, 50, 250, 150));
        Assert.Equal(["40,50,250,20", "40,180,250,150", "40,20,10,180", "300,20,250,180"], Creations(video, 0));
        video.Log.Clear();
        transition.CopyExposedBands(0, 0, 1, R(10, 20, 300, 180), R(40, -1, 250, 150));
        Assert.Equal(["0,0,319,20", "0,180,319,199", "0,20,10,180", "300,20,319,180"], Creations(video, 0));
    }

    [Fact]
    public void ABandsStepThatReachesPastTheTopAndBottomCopiesTwoSideStrips()
    {
        var (_, video, transition) = Effects();
        transition.CopyExposedBands(1, 0, 1, R(10, -5, 300, 205), R(40, 50, 250, 150));
        Assert.Equal(["40,0,10,199", "300,0,250,199"], Creations(video, 0));
        video.Log.Clear();
        transition.CopyExposedBands(0, 0, 1, R(10, -5, 300, 205), R(40, -1, 250, 150));       // direction 0 tests this before the unset old edge
        Assert.Equal(["40,0,10,199", "300,0,250,199"], Creations(video, 0));
    }

    [Fact]
    public void ABandsStepInDirectionOneWithAnUnsetOldRectangleCopiesTheWholeNewOneAndOtherDirectionsNothing()
    {
        var (_, video, transition) = Effects();
        Assert.Equal(1, transition.CopyExposedBands(1, 0, 1, R(10, 20, 300, 180), R(-1, 50, 250, 150)));
        Assert.Equal([R(10, 20, 300, 180)], video.Copies.Select(c => c.Area!.Value));
        video.Log.Clear();
        Assert.Equal(1, transition.CopyExposedBands(2, 0, 1, R(10, 20, 300, 180), R(40, 50, 250, 150)));
        Assert.Empty(video.Log);
    }

    [Fact]
    public void RowEdgesInDirectionOneCopyTheNewSpanTheOutsideOfAnUnchangedRowOrTheTwoEdgeSpans()
    {
        var (_, video, transition) = Effects();
        var edges = Table((0, 10, 20), (1, 30, 40), (2, 50, 60), (3, 70, 80));
        var old = Table((1, 30, 40), (2, 55, 65), (3, -1, 90));
        Assert.Equal(1, transition.CopyExposedRows(0, 1, edges, old));
        // row 0: old unset -> its span; row 1: unchanged -> outside; row 2: moved -> two spans; row 3: old left unset -> its span; others unset: skipped
        var rows = video.Puts.Select(p => (p.Y, p.X)).GroupBy(p => p.Y).ToDictionary(g => g.Key, g => (g.Min(p => p.X), g.Max(p => p.X), g.Count()));
        Assert.Equal((10, 20, 11), rows[0]);
        Assert.Equal((0, 319, 31 + 280), rows[1]);
        Assert.Equal((50, 55, 6), rows[2]);                // 50 .. 55; the span 65 .. 60 is empty
        Assert.Equal((70, 80, 11), rows[3]);
        Assert.Equal([0, 1, 2, 3], rows.Keys.Order());
    }

    [Fact]
    public void RowEdgesInDirectionZeroCopyTheOutsideOfTheNewSpanTheOldSpanOrTheTwoEdgeSpans()
    {
        var (_, video, transition) = Effects();
        var edges = Table((0, 10, 20), (1, 30, 40), (2, 50, 60), (3, 0, 319));
        var old = Table((1, 30, 40), (2, 55, 65), (3, 1, 2));
        Assert.Equal(1, transition.CopyExposedRows(0, 0, edges, old));
        var rows = video.Puts.Select(p => (p.Y, p.X)).GroupBy(p => p.Y).ToDictionary(g => g.Key, g => (g.Min(p => p.X), g.Max(p => p.X), g.Count()));
        Assert.Equal((0, 319, 11 + 300), rows[0]);       // old unset: 0..10 and 20..319
        Assert.Equal((30, 40, 11), rows[1]);             // unchanged: the old span
        Assert.Equal((60, 65, 6), rows[2]);              // moved: 55 .. 50 is empty, 60 .. 65 is not
        Assert.False(rows.ContainsKey(3));               // the new span already fills the row
        Assert.Equal((-1, 319, 321), rows[4]);           // C: a row with no edges at all is copied whole, from x = -1
    }

    [Fact]
    public void RowEdgesWithAnotherDirectionCopyNothing()
    {
        var (_, video, transition) = Effects();
        Assert.Equal(1, transition.CopyExposedRows(0, 7, Table((0, 10, 20)), new EdgeTable()));
        Assert.Empty(video.Puts);
    }

    [Fact]
    public void SpanEdgesForTheVerticalSlidesCopyFromTheOldLeftEdgeToTheNewOne()
    {
        var (_, video, transition) = Effects();
        var edges = Table((0, 10, 20), (1, 30, 5), (2, 40, 0), (3, -1, 7), (4, 50, 60));
        var old = Table((0, 4, 0), (1, -1, 0), (2, -1, 0), (3, -1, 0));
        Assert.Equal(1, transition.CopyExposedSpans(0, 2, edges, old));
        var rows = video.Puts.Select(p => (p.Y, p.X)).GroupBy(p => p.Y).ToDictionary(g => g.Key, g => (g.Min(p => p.X), g.Max(p => p.X)));
        Assert.Equal((4, 10), rows[0]);                  // old left 4 -> new left 10
        Assert.Equal((0, 30), rows[1]);                  // old unset, new right word 5 (not 0), new left set: 0 .. new left
        Assert.False(rows.ContainsKey(2));               // old unset and the new right word is 0: skipped
        Assert.False(rows.ContainsKey(3));               // old unset and the new left is unset: skipped
        Assert.Equal((0, 50), rows[4]);                  // old left unset (the table default): new right 60, new left 50: copied
        Assert.Equal([0, 1, 4], rows.Keys.Order());
    }

    [Fact]
    public void SpanEdgesForTheHorizontalSlidesCopyFromTheNewLeftEdge()
    {
        var (_, video, transition) = Effects();
        var edges = Table((0, 10, 20), (1, 0, 5), (2, -1, 5), (3, 30, 40));
        var old = Table((0, 25, 0), (1, -1, 0), (2, 4, 0), (3, -1, 0));
        Assert.Equal(1, transition.CopyExposedSpans(0, 3, edges, old));
        var rows = video.Puts.Select(p => (p.Y, p.X)).GroupBy(p => p.Y).ToDictionary(g => g.Key, g => (g.Min(p => p.X), g.Max(p => p.X)));
        Assert.Equal((10, 25), rows[0]);                 // old left 25: new left .. old left
        Assert.False(rows.ContainsKey(1));               // old unset and the new left is 0: skipped
        Assert.False(rows.ContainsKey(2));               // old set, the new left unset: skipped
        Assert.Equal((30, 319), rows[3]);                // old unset: new left .. the right edge of the screen
    }

    [Fact]
    public void SpanEdgesWithAnotherDirectionCopyNothing()
    {
        var (_, video, transition) = Effects();
        Assert.Equal(1, transition.CopyExposedSpans(0, 6, Table((0, 10, 20)), new EdgeTable()));
        Assert.Empty(video.Puts);
    }

    [Fact]
    public void BandsWithAnUnsetOldRowCopyThatRowsBandAndStopThere()
    {
        var (_, video, transition) = Effects();
        var edges = Table((0, 10, 20), (1, 30, 40), (2, 50, 60));
        var old = Table((0, 1, 2), (2, 3, 4));                   // row 1 is unset in the old table
        transition.CopyBands(0x0B, 0, 1, edges, old, 2);
        Assert.Equal(["0,30,319,40"], Creations(video, 0));
    }

    [Fact]
    public void BandsWithEveryOldRowSetCopyTheBandsBetweenTheEdgesOfSuccessiveRows()
    {
        var (_, video, transition) = Effects();
        var edges = Table((0, 10, 20), (1, 11, 21), (2, 12, 22));
        var old = Table((0, 1, 2), (1, 3, 4), (2, 5, 6));
        transition.CopyBands(0x0B, 0, 1, edges, old, 2);
        Assert.Equal(["0,2,319,20", "0,11,319,3", "0,4,319,21", "0,12,319,5"], Creations(video, 0));
        video.Log.Clear();
        transition.CopyBands(0x0A, 0, 1, edges, old, 2);
        Assert.Equal(["2,0,20,199", "11,0,3,199", "4,0,21,199", "12,0,5,199"], Creations(video, 0));
    }

    [Fact]
    public void BandsWithTheLastRowAtOneStillCopyTheFirstAndTheLastBand()
    {
        var (_, video, transition) = Effects();
        var edges = Table((0, 10, 20), (1, 11, 21));
        var old = Table((0, 1, 2), (1, 3, 4));
        transition.CopyBands(0x0B, 0, 1, edges, old, 1);
        Assert.Equal(["0,2,319,20", "0,11,319,3"], Creations(video, 0));
    }

    [Fact]
    public void BandsWithAnotherDirectionCopyNothingAndACountOfZeroCopiesTheTwoClosingBands()
    {
        var (_, video, transition) = Effects();
        transition.CopyBands(0x0C, 0, 1, new EdgeTable(), new EdgeTable(), 5);
        Assert.Empty(video.Log);
        transition.CopyBands(0x0B, 0, 1, Table((0, 10, 20)), Table((0, 1, 2)), 0);
        Assert.Equal(["0,2,319,20", "0,10,319,1"], Creations(video, 0));
    }

    [Fact]
    public void ASlideEdgeIsTracedFromTheScreenEdgeAndWrittenAsLeftEdges()
    {
        var tracer = new Tracer((0, 60), (5, 59), (10, 58), (400, 57), (15, 70), (20, 0));
        var (state, video, transition) = Effects(tracer);
        state.ExtentY = 60;
        state.ExtentX = 20;
        var table = new EdgeTable();
        Assert.Equal(1, transition.BuildSlideEdge(2, table));
        Assert.Equal([(0, 60, 20, 0, 0xBD0)], tracer.Requests);
        Assert.Equal((short)0, table.Left(60));                  // the start point
        Assert.Equal((short)5, table.Left(59));
        Assert.Equal((short)10, table.Left(58));
        Assert.Equal((short)0x140, table.Left(57));              // x limited to 0x140
        Assert.Equal((short)15, table.Left(70));
        Assert.Equal((short)20, table.Left(0));                  // the last point ends the walk
        Assert.Equal(R(0, 60, 20, 0), state.Current);
        Assert.Empty(video.Log);
    }

    [Theory]
    [InlineData(3, 299, 0, 319, 60)]
    [InlineData(4, 0, 139, 20, 199)]
    [InlineData(5, 299, 199, 319, 139)]
    public void ASlideEdgeStartsAtTheCornerOfItsDirection(int direction, int x0, int y0, int x1, int y1)
    {
        var tracer = new Tracer(((short)x0, (short)y0), ((short)x1, (short)y1));
        var (state, _, transition) = Effects(tracer);
        state.ExtentY = 60;
        state.ExtentX = 20;
        Assert.Equal(1, transition.BuildSlideEdge((byte)direction, new EdgeTable()));
        Assert.Equal([(x0, y0, x1, y1, 0xBD0)], tracer.Requests);
    }

    [Fact]
    public void ASlideEdgeStopsAtTheEndPointWhenTheWalkIsOffTheScreenAndLimitsTheRectangle()
    {
        var tracer = new Tracer((0, 250), (3, 300), (7, 260));
        var (state, _, transition) = Effects(tracer);
        state.ExtentY = 100;
        state.ExtentX = 7;
        var table = new EdgeTable();
        // direction 4: from (0, 199 - 100 = 99) to (7, 199); the walk's end point is (7, 199) and never reached, so every point is used
        Assert.Equal(1, transition.BuildSlideEdge(4, table));
        Assert.Equal(R(0, 99, 7, 199), state.Current);
        Assert.Equal((short)0, table.Left(99));                   // the first write is the start point (x 0, y 99)
        Assert.Equal((short)-1, table.Left(199));                 // rows past 199 are not written, and the end point is never reached
    }

    [Fact]
    public void ASlideEdgeFailsForAnotherDirectionOrWhenTheGeneratorHasNothing()
    {
        var tracer = new Tracer { Nothing = true };
        var (state, _, transition) = Effects(tracer);
        Assert.Equal(0, transition.BuildSlideEdge(6, new EdgeTable()));
        Assert.Empty(tracer.Requests);
        state.ExtentY = 10;
        state.ExtentX = 20;
        Assert.Equal(0, transition.BuildSlideEdge(2, new EdgeTable()));
        Assert.Equal(R(0, 10, 20, 0), state.Current);            // the rectangle is written before the walk
    }

    [Fact]
    public void ASlideEdgeLimitsTheCurrentRectangleToTheScreen()
    {
        var tracer = new Tracer((0, 0));
        var (state, _, transition) = Effects(tracer);
        state.ExtentY = unchecked((short)-5);
        state.ExtentX = 500;
        Assert.Equal(1, transition.BuildSlideEdge(2, new EdgeTable()));    // (0, -5) to (500, 0)
        Assert.Equal(R(0, 0, 0x140, 0), state.Current);
        state.ExtentY = 0;
        state.ExtentX = 0;
        Assert.Equal(1, transition.BuildSlideEdge(4, new EdgeTable()));    // (0, 199) to (0, 199)
        Assert.Equal(R(0, 199, 0, 199), state.Current);
    }

    [Fact]
    public void TheIrisEdgeMirrorsEveryPointOfTheQuarterIntoFourRows()
    {
        // a quarter of an ellipse of horizontal extent 4 and vertical extent 2 around (159, 99)
        var tracer = new Tracer((155, 99), (157, 98), (159, 97));
        var (state, _, transition) = Effects(tracer);
        state.ExtentX = 4;
        state.ExtentY = 2;
        state.Size = 189;
        var table = new EdgeTable();
        Assert.Equal(1, transition.BuildIrisEdge(table));
        Assert.Equal([(155, 99, 159, 97, 32)], tracer.Requests);
        Assert.Equal((155, 163), Edge(table, 99));               // the middle row, written twice
        Assert.Equal((157, 161), Edge(table, 98));
        Assert.Equal((157, 161), Edge(table, 100));
        Assert.Equal((159, 159), Edge(table, 97));
        Assert.Equal((159, 159), Edge(table, 101));
        Assert.Equal((short)-1, table.Left(96));
        Assert.Equal((94, 94), ((int)state.OctantX, (int)state.OctantY));
    }

    [Fact]
    public void TheIrisEdgeLimitsEveryWordToTheScreenAndSkipsPointsAboveAndBelowIt()
    {
        var tracer = new Tracer((-20, 10), (-10, -5), (10, -3), (159, -1));
        var (state, _, transition) = Effects(tracer);
        state.ExtentX = 180;
        state.ExtentY = 100;
        state.Size = -3;
        var table = new EdgeTable();
        Assert.Equal(1, transition.BuildIrisEdge(table));
        Assert.Equal((0, 319), Edge(table, 99));                 // the middle row: 159 - 180 and 159 + 180 limited
        Assert.Equal((0, 319), Edge(table, 10));                 // (-20, 10): left limited to 0, right = 338 limited to 319
        Assert.Equal((0, 319), Edge(table, 188));                // its mirror row: 198 - 10
        // (-10, -5) and (10, -3): the top row is negative and the mirror row (203, 201) is past 200, so they are skipped;
        // (159, -1): the mirror row is 199, so it is written, its top row limited to 0, and it ends the walk
        Assert.Equal((159, 159), Edge(table, 0));
        Assert.Equal((159, 159), Edge(table, 199));
        Assert.Equal((short)-1, table.Left(5));
        Assert.Equal((-1, -1), ((int)state.OctantX, (int)state.OctantY));       // -3 / 2 truncates toward zero
    }

    [Fact]
    public void TheIrisEdgeFailsWhenTheGeneratorHasNothing()
    {
        var tracer = new Tracer { Nothing = true };
        var (state, _, transition) = Effects(tracer);
        state.ExtentX = 8;
        state.ExtentY = 3;
        state.Size = 40;
        var table = new EdgeTable();
        Assert.Equal(0, transition.BuildIrisEdge(table));
        Assert.Equal([(151, 99, 159, 96, 64)], tracer.Requests);
        Assert.Equal((short)-1, table.Left(99));
        Assert.Equal((0, 0), ((int)state.OctantX, (int)state.OctantY));
    }
}
