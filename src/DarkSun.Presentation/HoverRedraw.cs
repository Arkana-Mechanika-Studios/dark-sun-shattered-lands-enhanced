using DarkSun.Core.World;

namespace DarkSun.Presentation;

/// <summary>The host side of the hover highlight: the interface panels' background and drawing, and the host's redraw of the view.</summary>
/// <param name="panels">the interface panels, whose saved background is put back</param>
/// <param name="draw">the interface panels drawn together</param>
/// <param name="redrawView">the host's redraw of the view's changed rectangles; answers nonzero when it drew the panels itself</param>
/// <param name="page">the surface the panels sit on: 1 in the original (the work page); the GUI stack draws the world on its one page, surface 0</param>
// orig: sub_299CD exe 0x1EDCD (InterfacePanels.RestoreBackground), sub_2F51A exe 0x2491A (the host's redraw, replaced.csv) and sub_29908 exe 0x1ED08 (InterfacePanelDraw.Draw) as
// sub_28D26 exe 0x1E126 (HoverHighlight) calls them; tests: HoverRedrawTests
public sealed class HoverRedraw(InterfacePanels panels, InterfacePanelDraw draw, Func<int, int, int> redrawView, short page = 1) : IHoverHost
{
    private readonly short _page = page;
    private readonly InterfacePanels _panels = panels ?? throw new ArgumentNullException(nameof(panels));
    private readonly InterfacePanelDraw _draw = draw ?? throw new ArgumentNullException(nameof(draw));
    private readonly Func<int, int, int> _redrawView = redrawView ?? throw new ArgumentNullException(nameof(redrawView));

    /// <inheritdoc />
    // orig: sub_299CD(1, 0L): the page 1 and the view offset (0, 0)
    public void RestorePanels() => _panels.RestoreBackground(_page, 0, 0);

    /// <inheritdoc />
    public int RedrawView(int viewX, int viewY) => _redrawView(viewX, viewY);

    /// <inheritdoc />
    // orig: sub_29908(0x10001L): the page 1 and both pages
    public void DrawPanels() => _draw.Draw(_page, 1);
}
