namespace DarkSun.Presentation.Tests;

/// <summary>The host side of the hover highlight: the three calls sub_28D26 makes of the panels and the host's redraw.</summary>
public sealed class HoverRedrawTests
{
    [Fact]
    public void TheViewRedrawIsTheHostsAndItsAnswerIsPassedOn()
    {
        var rig = new NamePlateTests.Rig();
        var seen = new List<(int, int)>();
        var hover = new HoverRedraw(rig.Panels, rig.Draw, (x, y) =>
        {
            seen.Add((x, y));
            return 7;
        });

        Assert.Equal(7, hover.RedrawView(96, 48));
        Assert.Equal([(96, 48)], seen);
    }

    [Fact]
    public void ThePanelsAreDrawnOnPageOneAndTheOtherPage()
    {
        var rig = new NamePlateTests.Rig();
        rig.Panels.PartyMode = 0;
        rig.Frame.Draw(0, 1, 0);                              // the frame 1 (the colours 6 and 7) is the one last shown
        var hover = new HoverRedraw(rig.Panels, rig.Draw, (_, _) => 0);

        hover.DrawPanels();

        Assert.Equal(6, rig.Page1.Pixels[10 * 320 + 10]);
        Assert.Equal(6, rig.Page0.Pixels[10 * 320 + 10]);
    }

    [Fact]
    public void TheSavedBackgroundIsPutBackOnPageOne()
    {
        var rig = new NamePlateTests.Rig();
        rig.Panels.PartyMode = 0;
        var saved = (short)rig.Surfaces.Create(0, 0, 28, 16);
        var canvas = new IndexedCanvas(29, 17);
        Array.Fill(canvas.Pixels, (byte)200);
        Array.Fill(canvas.Covered, true);
        rig.Canvases.Attach((ushort)saved, canvas);
        rig.Panels.FrameBackground = saved;
        var hover = new HoverRedraw(rig.Panels, rig.Draw, (_, _) => 0);

        hover.RestorePanels();

        Assert.Equal(200, rig.Page1.Pixels[10 * 320 + 10]);
        Assert.False(rig.Page0.Covered[10 * 320 + 10]);
    }
}
