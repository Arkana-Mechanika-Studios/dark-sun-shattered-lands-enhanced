using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The party screen window's helpers (overlay 191 sub_8943D, sub_89479, sub_894DA and overlay 198 sub_90BDC), from their matched C. The original has no
/// captured case for them.
/// </summary>
public sealed class ScreenWindowTests
{
    private const int Left = 40;
    private const int Top = 30;

    private static (GameWorld World, RecordingPartyPresentation Draws) Rig()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        var draws = new RecordingPartyPresentation();
        world.PartyPresentation = draws;
        world.ScreenWindow.Left = Left;
        world.ScreenWindow.Top = Top;
        return (world, draws);
    }

    // two list icons at (12, 7) and (62, 7), 20 by 20 pixels
    private static GuiControls Icons() => new(Enumerable.Range(0, 2)
        .Select(i => new GuiControlRecord("APFM", ScreenWindow.FirstListControl + i, 12 + 50 * i, 7, 20, 20)));

    [Fact]
    public void TheRectangleOfAControlIsTheOneAtTheBasePlusTheOffset()
    {
        var window = Icons();
        Assert.Equal(new GuiRectangle(62, 7, 81, 26), ScreenWindow.ControlRectangle(window, 1, ScreenWindow.FirstListControl));
        Assert.Equal(new GuiRectangle(62, 7, 81, 26), ScreenWindow.ControlRectangle(window, ScreenWindow.FirstListControl, 1));
    }

    [Fact]
    public void AControlTheWindowDoesNotHaveGivesTheZeroRectangle()
    {
        Assert.Equal(default, ScreenWindow.ControlRectangle(Icons(), 5, ScreenWindow.FirstListControl));
        Assert.Equal(default, ScreenWindow.ControlRectangle(null, 0, ScreenWindow.FirstListControl));
    }

    [Fact]
    public void TheControlNumberIsTheSixteenBitSumTakenAsUnsigned()
    {
        // 0xFFFF + 0x2BCD wraps to 0x2BCC
        var window = new GuiControls([new GuiControlRecord("APFM", 0x2BCC, 3, 4, 5, 6)]);
        Assert.Equal(new GuiRectangle(3, 4, 7, 9), ScreenWindow.ControlRectangle(window, 0xFFFF, ScreenWindow.FirstListControl));
        Assert.Equal(new GuiRectangle(3, 4, 7, 9), ScreenWindow.ControlRectangle(window, -1, ScreenWindow.FirstListControl));
    }

    [Fact]
    public void ADrawInMode0IsAtTheWindowCornerPlusThePoint()
    {
        var (world, draws) = Rig();
        world.ScreenWindow.DrawPresented(ScreenWindow.AtPoint, "icon", 5, 6, 2);
        world.ScreenWindow.DrawQuietly(ScreenWindow.AtPoint, "icon", 5, 6, 2);
        Assert.Equal([$"draw icon {Left + 5} {Top + 6} 2 shown", $"draw icon {Left + 5} {Top + 6} 2 quiet"], draws.Calls);
    }

    [Fact]
    public void ADrawInMode1IsOnePixelFurtherRightAndDown()
    {
        var (world, draws) = Rig();
        world.ScreenWindow.DrawPresented(ScreenWindow.OnePixelIn, "icon", 5, 6, 0);
        world.ScreenWindow.DrawQuietly(ScreenWindow.OnePixelIn, "icon", 5, 6, 3);
        Assert.Equal([$"draw icon {Left + 6} {Top + 7} 0 shown", $"draw icon {Left + 6} {Top + 7} 3 quiet"], draws.Calls);
    }

    [Fact]
    public void AnyOtherModeDrawsNothing()
    {
        var (world, draws) = Rig();
        foreach (byte mode in new byte[] { 2, 3, 0x80, 0xFF })
        {
            world.ScreenWindow.DrawPresented(mode, "icon", 5, 6, 0);
            world.ScreenWindow.DrawQuietly(mode, "icon", 5, 6, 0);
        }
        Assert.Empty(draws.Calls);
    }

    [Fact]
    public void ThePointIsASixteenBitSum()
    {
        var (world, draws) = Rig();
        world.ScreenWindow.Left = 32767;
        world.ScreenWindow.DrawPresented(ScreenWindow.AtPoint, "icon", 1, 0, 0);
        Assert.Equal([$"draw icon -32768 {Top} 0 shown"], draws.Calls);
    }

    [Fact]
    public void ADrawWithoutABitmapIsHandedToThePresentationAsIs()
    {
        var (world, draws) = Rig();
        world.ScreenWindow.DrawQuietly(ScreenWindow.AtPoint, null, 0, 0, 0);
        Assert.Equal([$"draw  {Left} {Top} 0 quiet"], draws.Calls);
    }

    [Fact]
    public void AListIconIsDrawnAtItsControlsCorner()
    {
        var (world, draws) = Rig();
        world.ScreenWindow.Controls = Icons();

        world.ScreenWindow.DrawListIcon(ScreenWindow.AtPoint, "frame", 1, 2, present: false);
        world.ScreenWindow.DrawListIcon(ScreenWindow.OnePixelIn, "icon", 1, 0, present: true);
        world.ScreenWindow.DrawListIcon(ScreenWindow.OnePixelIn, "icon", 0, 0, present: true);

        Assert.Equal(
        [
            $"draw frame {Left + 62} {Top + 7} 2 quiet",
            $"draw icon {Left + 63} {Top + 8} 0 shown",
            $"draw icon {Left + 13} {Top + 8} 0 shown",
        ], draws.Calls);
    }

    [Fact]
    public void AListIconWithNoSuchControlOrNoWindowIsDrawnAtTheWindowCorner()
    {
        var (world, draws) = Rig();
        world.ScreenWindow.DrawListIcon(ScreenWindow.AtPoint, "icon", 0, 0, present: true);
        world.ScreenWindow.Controls = Icons();
        world.ScreenWindow.DrawListIcon(ScreenWindow.AtPoint, "icon", 9, 0, present: true);
        Assert.Equal([$"draw icon {Left} {Top} 0 shown", $"draw icon {Left} {Top} 0 shown"], draws.Calls);
    }

    [Fact]
    public void TheWorldHoldsOneWindow()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        Assert.Same(world.ScreenWindow, world.ScreenWindow);
        Assert.Same(world, world.ScreenWindow.World);
    }
}
