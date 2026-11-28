using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The GUI control wrappers, drawing lists (sizes and failures) and the surface table's arena rules: the behaviour of the
/// matched C where the original has no case yet (marked UNVERIFIED in the code).
/// </summary>
public sealed class PrimitivesTests
{
    private sealed class Painter(bool initializeFails = false, bool drawFails = false) : IGuiControlPainter
    {
        public List<string> Calls { get; } = [];

        public bool Initialize(GuiControlRecord control)
        {
            Calls.Add($"init {control.Left},{control.Top}");
            return initializeFails;
        }

        public bool Draw(GuiControlRecord control, int mode)
        {
            Calls.Add($"draw {mode}");
            return drawFails;
        }
    }

    private static GuiControls Window() => new([
        new GuiControlRecord("APFM", 7, 1, 2, 30, 20, Status: 0x0F0F),
        new GuiControlRecord("BUTN", 7, 0, 0, 5, 5),
    ]);

    [Fact]
    public void ARecordListSizeIsSixteenBitArithmetic()
    {
        GuiLists.CreateRecordList(out var one, 1);
        GuiLists.CreateRecordList(out var three, 3);
        GuiLists.CreateRecordList(out var zero, 0);
        Assert.Equal(18u, one!.AllocatedBytes);
        Assert.Equal(46u, three!.AllocatedBytes);
        Assert.Equal(4u, zero!.AllocatedBytes);          // (0 - 1) * 14 + 18 wraps in 16 bits
        GuiLists.CreatePointList(out var points, 3);
        Assert.Equal(16u, points!.AllocatedBytes);
    }

    [Fact]
    public void AnAllocationFailureAnswersZeroWithANullList()
    {
        Assert.Equal(0, GuiLists.CreatePairList(out var pairs, 5, _ => false));
        Assert.Null(pairs);
        Assert.Equal(0, GuiLists.CreateRecordList(out var records, 5, _ => false));
        Assert.Null(records);
        Assert.Equal(0, GuiLists.CreatePointList(out var points, 5, _ => false));
        Assert.Null(points);
    }

    [Fact]
    public void ThePairSetterKeepsTheCountAsAHighWaterMark()
    {
        GuiLists.CreatePairList(out var pairs, 1);
        Assert.Equal(0, pairs!.Set(5, 9));
        Assert.Equal(6, pairs.Count);
        Assert.Equal(0, pairs.Set(2, 4));
        Assert.Equal(6, pairs.Count);
        Assert.Equal(-1, pairs.Set(64, 1));
        Assert.Equal((short)9, pairs[5].X);
    }

    [Fact]
    public void PlacingAControlSetsItsRectangleAndAnswersTheInitialiser()
    {
        var window = Window();
        var control = window.Find("APFM", 7)!;
        var painter = new Painter();
        Assert.Equal(0, window.Place(control, "handler", 40, 50, painter));
        Assert.Equal(["init 40,50"], painter.Calls);
        Assert.Equal(0, window.GetRectangle(7, out var rectangle));
        Assert.Equal(new GuiRectangle(40, 50, 69, 69), rectangle);
        Assert.Equal("handler", window.Find("APFM", 7)!.Callback);
        Assert.Equal(-1, window.Place(window.Find("APFM", 7)!, null, 0, 0, new Painter(initializeFails: true)));
        Assert.Equal(0, window.Find("APFM", 7)!.Left);        // the placement is kept when the initialiser fails
    }

    [Fact]
    public void DrawingUsesModeThreeAndMapsFailureToMinusOne()
    {
        var window = Window();
        var control = window.Find("APFM", 7)!;
        var good = new Painter();
        Assert.Equal(0, window.DrawControl(control, good));
        Assert.Equal(["draw 3"], good.Calls);
        Assert.Equal(-1, window.DrawControl(control, new Painter(drawFails: true)));
    }

    [Fact]
    public void AMissingAfpmControlZeroesTheRectangleAndAnswersMinusOne()
    {
        var window = Window();
        Assert.Equal(-1, window.GetRectangle(8, out var rectangle));
        Assert.Equal(default, rectangle);
        Assert.Equal(-1, window.SetUserData(8, 1));
        Assert.Equal(-1, window.ChangeStatus(8, 1, 1));
        Assert.Equal(-1, window.GetRectangle(2048, out _));
        Assert.Equal(0, window.SetUserData(7, 0xDEADBEEF));
        Assert.Equal(0xDEADBEEFu, window.Find("APFM", 7)!.UserData);
    }

    [Fact]
    public void StatusOperationsSetClearZeroOrLeave()
    {
        var window = Window();
        Assert.Equal(0, window.ChangeStatus(7, 0x00F0, 1));
        Assert.Equal((ushort)0x0FFF, window.Find("APFM", 7)!.Status);
        Assert.Equal(0, window.ChangeStatus(7, 0x000F, 2));
        Assert.Equal((ushort)0x0FF0, window.Find("APFM", 7)!.Status);
        Assert.Equal(0, window.ChangeStatus(7, 0, 9));          // unknown operation: preserved, still 0
        Assert.Equal((ushort)0x0FF0, window.Find("APFM", 7)!.Status);
        Assert.Equal(0, window.ChangeStatus(7, 1, 3));
        Assert.Equal((ushort)0, window.Find("APFM", 7)!.Status);
    }

    [Fact]
    public void AWordListIsThePairListsTwin()
    {
        Assert.Equal(0, WordList.Create(out var list, 3));
        Assert.Equal((64, 0), (list!.Capacity, list.Count));
        Assert.Equal(0, list.Set(4, -2));
        Assert.Equal(5, list.Count);
        Assert.Equal((short)-2, list[4]);
        Assert.Equal(-1, list.Set(64, 1));
        Assert.Equal(0, WordList.Create(out var none, 3, _ => false));
        Assert.Null(none);
    }

    [Fact]
    public void GuiColorsSetOneOfTenSlots()
    {
        var colors = new GuiColors();
        Assert.Equal(0, colors.Set(9, 77));
        Assert.Equal((short)77, colors[9]);
        Assert.Equal(0, colors.Set(10, 5));       // outside 0..9: nothing changes, still 0
        Assert.Equal(0, colors.Set(-1, 5));
        Assert.All(Enumerable.Range(0, 9), slot => Assert.Equal((short)0, colors[slot]));
    }

    // orig: sub_60CF5 sets the GUI colour slots at start-up: 0x12, 0x14, 0x18, 0x1D, 0x34, 0xFE, 0x1B, 0, 0x34 (slot 9 untouched)
    [Fact]
    public void TheStartUpColoursAreTheGamesOwn()
    {
        var colors = new GuiColors();
        colors.SetStartUp();
        Assert.Equal(new short[] { 0x12, 0x14, 0x18, 0x1D, 0x34, 0xFE, 0x1B, 0, 0x34, 0 }, Enumerable.Range(0, GuiColors.Count).Select(i => colors[i]));
    }
}
