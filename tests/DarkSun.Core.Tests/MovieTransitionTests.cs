using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// The player's own transitions (MovieTransition): the pixel and block dissolves, the palette fade and cross-fade and the block copy, as the
/// symbolic assembly and the matched C read. The original has no captured case for any of them (NOT REPLAYABLE: the gap audit lists no case for
/// these offsets). Time passes one tick per keyboard poll unless a test says otherwise.
/// </summary>
public sealed class MovieTransitionTests
{
    private static int Op(int opcode, int words) => opcode << 8 | words * 2;

    private static CinemaKit Scripted(int opcode, params int[] operands) =>
        new CinemaKit().WithScript(new[] { Op(opcode, operands.Length + 1) }.Concat(operands).ToArray());

    private static (int, int, int) D(CinemaKit kit, int index) => (kit.Host.Dac[index].Item1, kit.Host.Dac[index].Item2, kit.Host.Dac[index].Item3);

    private static (int, int, int, int) W((int Index, byte R, byte G, byte B) w) => (w.Index, w.R, w.G, w.B);

    [Fact]
    public void TheConstantSuccessHandlerAnswersOne() => Assert.Equal(1, MovieTransition.Succeed());

    // ---- the pixel dissolve ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheDissolveCopiesEveryPixelButTheFirstFromTheHiddenToTheVisiblePageInShiftRegisterOrder()
    {
        var kit = Scripted(0x3C, 0);
        kit.Host.TicksPerPoll = 0;
        kit.Video.RecordPuts = true;
        Assert.Equal(1, kit.MovieTransition.Dissolve());
        // the 17-bit register visits 131071 values; 63999 of them are positions on the screen (the value 0, the pixel at (0, 0), is never visited)
        Assert.Equal(131071, kit.Host.Polls);
        Assert.Equal(63999, kit.Video.Puts.Count);
        Assert.Equal(63999, kit.Video.Puts.Select(p => (p.X, p.Y)).Distinct().Count());
        Assert.All(kit.Video.Puts, p => Assert.Equal((0, p.X * 1000 + p.Y), (p.Surface, p.Colour)));
        // the register 1, then 0x12000, 0x9000, 0x4800, ...: column = low 9 bits, row = value >> 9
        Assert.Equal([(1, 0), (0, 144), (0, 72), (0, 36)], kit.Video.Puts.Take(4).Select(p => (p.X, p.Y)));
        Assert.Equal(["flip"], kit.Log);
    }

    [Fact]
    public void TheDissolveReadsEachPixelFromThePageItCopiesFrom()
    {
        var kit = Scripted(0x3C, 0);
        kit.Host.TicksPerPoll = 0;
        kit.Video.RecordPuts = true;
        kit.Video.Pixels[(1, 1, 0)] = 77;
        kit.Video.Pixels[(0, 1, 0)] = 99;
        kit.MovieTransition.Dissolve();
        Assert.Equal((0, 1, 0, 77), kit.Video.Puts[0]);
    }

    [Fact]
    public void TheDissolveStoppedByTheKeyboardReportsAndDoesNotFlip()
    {
        var kit = Scripted(0x3C, 5);
        kit.Host.StopAfterPolls = 5;
        kit.Video.RecordPuts = true;
        Assert.Equal(0, kit.MovieTransition.Dissolve());
        Assert.Equal(0x12000Au, kit.Movie.LastError);
        Assert.Equal(5, kit.Video.Puts.Count);
        Assert.Empty(kit.Log);
    }

    [Fact]
    public void TheDissolveWaitsOutItsBudgetAfterTheFlip()
    {
        var kit = Scripted(0x3C, 3);
        kit.Host.TicksPerPoll = 0;
        kit.Host.StopAfterPolls = 131071;
        // time does not pass, so the wait loop polls until the keyboard stops it
        Assert.Equal(0, kit.MovieTransition.Dissolve());
        Assert.Equal(0x12000Au, kit.Movie.LastError);
        Assert.Equal(["flip"], kit.Log);
    }

    // ---- the block dissolve ----------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheBlockDissolveCopiesEveryBlockButTheFirstFromAKeptPictureThroughTheHiddenPage()
    {
        var kit = Scripted(0x3D, 64, 40, 0);
        kit.Host.TicksPerPoll = 0;
        Assert.Equal(1, kit.MovieTransition.BlockDissolve());
        Assert.Equal(["create 0,0,319,199 -> 2", "copy 1 2", "copy 0 1"], kit.Log.Take(3));
        // 5 columns of 64 and 5 rows of 40: the 15-bit register visits every position but the first, once each
        Assert.Equal(32767, kit.Host.Polls);
        var blocks = kit.Log.Where(l => l.StartsWith("sub 2 ", StringComparison.Ordinal)).ToList();
        Assert.Equal(24, blocks.Count);
        Assert.Equal(24, blocks.Distinct().Count());
        Assert.DoesNotContain(blocks, b => b.StartsWith("sub 2 0,0,63,39", StringComparison.Ordinal));
        Assert.Contains(blocks, b => b.StartsWith("sub 2 256,160,319,199", StringComparison.Ordinal));
        Assert.Equal(25, kit.Log.Count(l => l == "flip"));
        Assert.Equal(["copy 2 1", "flip", "release 2"], kit.Log.TakeLast(3));
    }

    [Fact]
    public void TheBlockDissolveOfTheFirstRegisterValuesFollowsTheRegister()
    {
        var kit = Scripted(0x3D, 64, 40, 0);
        kit.Host.TicksPerPoll = 0;
        kit.Host.StopAfterPolls = 200;
        // the register: 1, 0x6000, 0x3000, 0x1800, 0xC00, 0x600, 0x300, 0x180, ... : (column, row) = (low byte, high byte)
        Assert.Equal(0, kit.MovieTransition.BlockDissolve());
        var blocks = kit.Log.Where(l => l.StartsWith("sub 2 ", StringComparison.Ordinal)).Select(l => l[6..l.IndexOf(" ->", StringComparison.Ordinal)]).ToList();
        // register 1 is column 1, row 0: the block (64, 0)-(127, 39); the others of the first values are off the 5 x 5 grid until the register has shrunk
        Assert.Equal("64,0,127,39", blocks[0]);
    }

    [Fact]
    public void TheBlockDissolveCopiesEachBlockTwiceWithAFlipBetween()
    {
        var kit = Scripted(0x3D, 160, 100, 0);
        kit.Host.TicksPerPoll = 0;
        Assert.Equal(1, kit.MovieTransition.BlockDissolve());
        // two columns and two rows: register 1 is column 1 row 0: the block (160, 0)-(319, 99), copied from the kept picture (2) to the hidden page (1)
        Assert.Equal(
            ["sub 2 160,0,319,99 -> 3", "sub 1 160,0,319,99 -> 4", "copy 3 4", "release 4", "release 3", "flip", "sub 0 160,0,319,99 -> 5", "sub 1 160,0,319,99 -> 6", "copy 5 6", "release 6", "release 5"],
            kit.Log.Skip(3).Take(11));
    }

    [Fact]
    public void TheBlockDissolveCannotMakeItsSurface()
    {
        var kit = Scripted(0x3D, 64, 40, 3);
        kit.Video.FailCreate = _ => true;
        Assert.Equal(0, kit.MovieTransition.BlockDissolve());
        Assert.Equal(0x13000Cu, kit.Movie.LastError);
        Assert.Equal(["create 0,0,319,199 -> -1"], kit.Log);
    }

    [Fact]
    public void TheBlockDissolveStoppedByTheKeyboardGivesTheSurfaceBack()
    {
        var kit = Scripted(0x3D, 64, 40, 3);
        kit.Host.StopAfterPolls = 3;
        Assert.Equal(0, kit.MovieTransition.BlockDissolve());
        Assert.Equal(0x13000Au, kit.Movie.LastError);
        Assert.Equal("release 2", kit.Log[^1]);
    }

    [Fact]
    public void TheBlockDissolveOfBlocksWiderThanTheScreenCopiesNothingButStillRunsTheRegister()
    {
        var kit = Scripted(0x3D, 400, 300, 0);
        kit.Host.TicksPerPoll = 0;
        Assert.Equal(1, kit.MovieTransition.BlockDissolve());
        Assert.Equal(32767, kit.Host.Polls);
        Assert.Equal(["flip"], kit.Log.Where(l => l == "flip").ToList());
    }

    [Fact]
    public void TheBlockDissolveOfZeroSizedBlocksDividesByZero()
    {
        var kit = Scripted(0x3D, 0, 40, 3);
        Assert.Throws<DivideByZeroException>(() => kit.MovieTransition.BlockDissolve());
    }

    [Fact]
    public void TheBlockDissolveWaitsOutItsBudgetAndCountsLateTicks()
    {
        var kit = Scripted(0x3D, 160, 100, 2);
        Assert.Equal(1, kit.MovieTransition.BlockDissolve());
        Assert.True(kit.State.Late);
        Assert.Equal((ushort)(32767 - 2), kit.State.StillLateTicks);
    }

    // ---- the block copy --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ACopyOfAnAreaMakesTwoSubSurfacesCopiesThemAndReleasesTheDestinationFirst()
    {
        var kit = new CinemaKit();
        kit.MovieTransition.CopyArea(2, 1, 10, 20, 5, 4);
        Assert.Equal(["sub 2 10,20,14,23 -> 2", "sub 1 10,20,14,23 -> 3", "copy 2 3", "release 3", "release 2"], kit.Log);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ACopyOfAnAreaThatDoesNotFitCopiesTheWholeSurfaceAndLeaksTheOtherSubSurface(int failing)
    {
        var kit = new CinemaKit();
        kit.Video.FailSub = n => n == failing;
        kit.MovieTransition.CopyArea(2, 1, 10, 20, 5, 4);
        Assert.Equal("copy 2 1", kit.Log[^1]);
        Assert.DoesNotContain(kit.Log, l => l.StartsWith("release", StringComparison.Ordinal));
    }

    [Fact]
    public void TheEdgesOfACopiedAreaAreSixteenBitWords()
    {
        var kit = new CinemaKit();
        kit.MovieTransition.CopyArea(2, 1, 32767, 0, 2, 1);
        Assert.Equal("sub 2 32767,0,-32768,0 -> 2", kit.Log[0]);
    }

    // ---- the palette fade ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheFadeMovesTheColoursOfTheRangeOneStepAPassTowardTheTargetInSixBits()
    {
        var kit = Scripted(0x3F, 2, 4, 12, 0, 4, 0);
        kit.Host.TicksPerPoll = 0;
        kit.Host.Dac[3] = (5, 2, 0);
        Assert.Equal(1, kit.MovieTransition.PaletteFade());
        // target (12 >> 2, 0 >> 2, 4 >> 2) = (3, 0, 1)
        Assert.Equal((3, 0, 1), D(kit, 2));
        Assert.Equal((3, 0, 1), D(kit, 3));
        Assert.Equal((3, 0, 1), D(kit, 4));
        Assert.Equal((0, 0, 0), D(kit, 1));
        Assert.Equal((0, 0, 0), D(kit, 5));
        // the colours 2 and 4 need three passes to go up from 0 to 3 (the colour 3 only two, to come down from 5); each pass writes the three colours
        Assert.Equal(3, kit.Host.Polls);
        Assert.Equal(9, kit.Host.DacWrites.Count);
        Assert.Equal((2, 1, 0, 1), W(kit.Host.DacWrites[0]));
    }

    [Fact]
    public void TheFadeTakesTheRangeInEitherOrderAndLimitsItTo255()
    {
        var swapped = Scripted(0x3F, 4, 2, 4, 4, 4, 0);
        swapped.Host.TicksPerPoll = 0;
        swapped.MovieTransition.PaletteFade();
        Assert.Equal([2, 3, 4], swapped.Host.DacWrites.Select(w => w.Index).Distinct().Order());
        var wide = Scripted(0x3F, 250, 0x1234, 4, 4, 4, 0);
        wide.Host.TicksPerPoll = 0;
        wide.MovieTransition.PaletteFade();
        Assert.Equal(Enumerable.Range(250, 6), wide.Host.DacWrites.Select(w => w.Index).Distinct().Order());
    }

    [Fact]
    public void TheFadeOfAColourAlreadyAtTheTargetStillWritesItOnce()
    {
        var kit = Scripted(0x3F, 7, 7, 0, 0, 0, 0);
        kit.Host.TicksPerPoll = 0;
        Assert.Equal(1, kit.MovieTransition.PaletteFade());
        Assert.Single(kit.Host.DacWrites);
        Assert.Equal(1, kit.Host.Polls);
    }

    [Fact]
    public void TheFadeToATargetAboveAByteCountsUpThroughTheWrapUntilTheKeyboardStopsIt()
    {
        var kit = Scripted(0x3F, 0, 0, 1024, 0, 0, 0);
        kit.Host.TicksPerPoll = 0;
        kit.Host.StopAfterPolls = 257;
        Assert.Equal(0, kit.MovieTransition.PaletteFade());
        Assert.Equal(0x15000Au, kit.Movie.LastError);
        // 257 passes: the red reached 255, wrapped to 0 and came back up to 1
        Assert.Equal((1, 0, 0), D(kit, 0));
    }

    [Fact]
    public void TheFadeWaitsOutItsBudgetAndCountsLateTicks()
    {
        var kit = Scripted(0x3F, 0, 0, 12, 0, 0, 1);
        Assert.Equal(1, kit.MovieTransition.PaletteFade());
        Assert.True(kit.State.Late);
        Assert.Equal((ushort)(3 - 1), kit.State.StillLateTicks);
    }

    // ---- the palette cross-fade ------------------------------------------------------------------------------------------------------

    private static byte[] Target(params (int Index, int R, int G, int B)[] colours)
    {
        var palette = new byte[768];
        foreach (var (index, r, g, b) in colours)
        {
            palette[index * 3] = (byte)r;
            palette[index * 3 + 1] = (byte)g;
            palette[index * 3 + 2] = (byte)b;
        }
        return palette;
    }

    [Fact]
    public void TheCrossFadeMovesEveryComponentHalfWayToTheTargetEachPassAndLandsOnItExactly()
    {
        var kit = Scripted(0x40, 5, 0);
        kit.Host.TicksPerPoll = 0;
        kit.Host.Palettes[5] = Target((0, 10, 20, 30));
        Assert.Equal(1, kit.MovieTransition.PaletteCrossFade());
        Assert.Equal((10, 20, 30), D(kit, 0));
        // 0 -> 5 -> 7 -> 8 -> 9 -> 10 (5 passes); 0 -> 15 -> 22 -> 26 -> 28 -> 29 -> 30 (6 passes): the passes needed are the most of the three
        Assert.Equal(6, kit.Host.Polls);
        Assert.Equal(6 * 256, kit.Host.DacWrites.Count);
        var first = kit.Host.DacWrites.First(w => w.Index == 0);
        Assert.Equal((0, 5, 10, 15), W(first));
        var second = kit.Host.DacWrites.Where(w => w.Index == 0).Skip(1).First();
        Assert.Equal((0, 7, 15, 22), W(second));
    }

    [Fact]
    public void TheCrossFadeAlsoMovesColoursDownward()
    {
        var kit = Scripted(0x40, 5, 0);
        kit.Host.TicksPerPoll = 0;
        kit.Host.Palettes[5] = new byte[768];
        kit.Host.Dac[9] = (40, 0, 3);
        Assert.Equal(1, kit.MovieTransition.PaletteCrossFade());
        Assert.Equal((0, 0, 0), D(kit, 9));
        var steps = kit.Host.DacWrites.Where(w => w.Index == 9).Select(w => (int)w.R).ToList();
        Assert.Equal([20, 10, 5, 2, 1, 0], steps);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(767)]
    [InlineData(769)]
    public void ACrossFadeToAPaletteOfTheWrongSizeReports0x37000F(int size)
    {
        var kit = Scripted(0x40, 5, 0);
        kit.Host.Palettes[5] = new byte[size];
        Assert.Equal(0, kit.MovieTransition.PaletteCrossFade());
        Assert.Equal(0x37000Fu, kit.Movie.LastError);
        Assert.Empty(kit.Host.DacWrites);
    }

    [Fact]
    public void ACrossFadeToAMissingPaletteReports0x37000F()
    {
        var kit = Scripted(0x40, 6, 0);
        Assert.Equal(0, kit.MovieTransition.PaletteCrossFade());
        Assert.Equal(0x37000Fu, kit.Movie.LastError);
    }

    [Fact]
    public void ACrossFadeStoppedByTheKeyboardReports0x37000A()
    {
        var kit = Scripted(0x40, 5, 0);
        kit.Host.Palettes[5] = Target((0, 10, 20, 30));
        kit.Host.StopAfterPolls = 2;
        Assert.Equal(0, kit.MovieTransition.PaletteCrossFade());
        Assert.Equal(0x37000Au, kit.Movie.LastError);
        Assert.Equal(2 * 256, kit.Host.DacWrites.Count);
    }

    [Fact]
    public void ACrossFadeToThePaletteItAlreadyHasStillWritesItOncePerColour()
    {
        var kit = Scripted(0x40, 5, 0);
        kit.Host.TicksPerPoll = 0;
        kit.Host.Palettes[5] = new byte[768];
        Assert.Equal(1, kit.MovieTransition.PaletteCrossFade());
        Assert.Equal(256, kit.Host.DacWrites.Count);
    }
}
