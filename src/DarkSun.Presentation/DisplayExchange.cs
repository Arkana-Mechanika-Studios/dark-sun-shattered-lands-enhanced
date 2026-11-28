using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>
/// The display exchange: what the drawing routines asked to have shown is brought to the page the player sees. The highlight is taken off the screen, the page is flipped
/// by the host, the shown page's pixels (the picture the flip brought forward) are copied onto the work page when a copy is pending, and the software cursor is taken off and
/// put back around it.
/// </summary>
/// <typeparam name="TBitmap">the host's bitmap type (the cursor's)</typeparam>
/// <param name="context">the drawing context, which holds the pending-copy word</param>
/// <param name="cursor">the software cursor, which holds the pages, the flipping word and the redraw word</param>
/// <param name="highlight">the text highlight, which is removed before the exchange</param>
/// <param name="pageCopy">the whole-page copy</param>
/// <param name="flipPages">the host's page flip (replaced.csv: sub_1F014 is the host's present of the page the player sees)</param>
// orig: sub_3F3B7 exe 0x347B7 matched; the callees are sub_3D610 (GuiEboxHighlight.Remove), sub_39AF0 / sub_3988F (GuiCursor.DrawOnPage / Erase), sub_1F014 (the page
// flip, the host's), sub_3F5F8 (SurfacePageCopy.Copy), sub_39B1B / sub_3964D (GuiCursor.EraseOnPage / Draw); tests: DisplayExchangeTests
public sealed class DisplayExchange<TBitmap>(DrawContext context, GuiCursor<TBitmap> cursor, GuiEboxHighlight highlight, SurfacePageCopy pageCopy, Action flipPages) : IGuiDisplay
    where TBitmap : class
{
    private readonly DrawContext _context = context ?? throw new ArgumentNullException(nameof(context));
    private readonly GuiCursor<TBitmap> _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
    private readonly GuiEboxHighlight _highlight = highlight ?? throw new ArgumentNullException(nameof(highlight));
    private readonly SurfacePageCopy _pageCopy = pageCopy ?? throw new ArgumentNullException(nameof(pageCopy));
    private readonly Action _flipPages = flipPages ?? throw new ArgumentNullException(nameof(flipPages));

    /// <summary>Whether the exchange may run; while it is zero nothing is shown.</summary>
    // orig: word DS:3CD4 (state_4356_3CD4)
    // UNCERTAIN: the name; only the test of sub_3F3B7 was read. The cell is not written by any routine ported so far
    public short Enabled { get; set; } = 1;

    /// <summary>
    /// Shows what was drawn. Nothing happens unless a redraw was asked for, the shown page and the work page differ and the exchange is enabled. Then the highlight is removed
    /// from its box, the cursor is put on the work page (when the display flips between two pages) or taken off the screen, the pages are flipped, the shown page is copied
    /// onto the work page when the pending-copy word is set, the redraw word is cleared and the cursor is taken off the work page or drawn again.
    /// </summary>
    // orig: sub_3F3B7 exe 0x347B7 matched: DS:38D2, DS:3CD0 against DS:3CD2 and DS:3CD4 are tested in that order; sub_3D610 takes the box at DS:67747D; DS:3C4A decides the cursor
    // calls; sub_1F014 is called with -1; DS:A2DC decides the copy sub_3F5F8 (DS:3CD0, DS:3CD2): its first argument is the source, so the shown page is copied onto the work page
    // C: the pages are signed words compared for difference only
    // DIVERGENCE: the pages are read from the cursor, which holds the same cells (DS:3CD0 and DS:3CD2) as the drawing context
    public void Present()
    {
        if (_cursor.RedrawPending == 0 || _cursor.ShownPage == _cursor.WorkPage || Enabled == 0)
        {
            return;
        }
        _highlight.Remove(_highlight.Box);
        if (_cursor.PageFlipping != 0)
        {
            _cursor.DrawOnPage(_cursor.WorkPage);
        }
        else
        {
            _cursor.Erase();
        }
        _flipPages();
        if (_context.PendingFlag != 0)
        {
            _pageCopy.Copy(_cursor.ShownPage, _cursor.WorkPage);
        }
        _cursor.RedrawPending = 0;
        if (_cursor.PageFlipping != 0)
        {
            _cursor.EraseOnPage(_cursor.WorkPage);
            return;
        }
        _cursor.Draw();
    }
}
