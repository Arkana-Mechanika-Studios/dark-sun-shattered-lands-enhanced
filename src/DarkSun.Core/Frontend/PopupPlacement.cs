using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Frontend;

/// <summary>Where a popup window goes on the 200-line screen.</summary>
public static class PopupPlacement
{
    /// <summary>The line (the screen's last) that a popup's centred bottom must stay below; a popup reaching it is moved up to top = 199 - height.</summary>
    private const int ScreenLimit = 199;


    /// <summary>
    /// The left edge of a popup beside a point: <c>x + offset</c> (to the right of it), but <c>x - width</c> (to the left of it) when <c>x + offset + width</c> would pass the
    /// screen's width of 320.
    /// </summary>
    /// <param name="x">the point's column (the first argument)</param>
    /// <param name="offset">how far to the right of the point the popup starts (the second argument)</param>
    /// <param name="width">the popup's width (the third argument)</param>
    /// <returns>the popup's left column (a signed word)</returns>
    // orig: sub_6C296 exe 0x62746 matched (the horizontal counterpart of sub_6C2B7); tests: PopupPlacementTests
    // Verified against generated original calls (differential gui-v1-20, 4,165 cases). C: every sum is a 16-bit signed word and the test is a signed compare; the flip does not test that the left side fits.
    public static int Horizontal(int x, int offset, int width)
    {
        short column = (short)x, gap = (short)offset, popupWidth = (short)width;
        return (short)((short)(column + gap + popupWidth) > Screen320.Width ? column - popupWidth : column + gap);
    }

    /// <summary>
    /// The top line of a popup centred on a span: <c>anchor + span / 2 - popup / 2</c>, but 0 when that would start above the screen and
    /// <c>199 - popup</c> when the popup's centred bottom (<c>anchor + popup / 2 + span / 2</c>) reaches line 199.
    /// </summary>
    /// <param name="anchor">the span's top line (the first argument)</param>
    /// <param name="span">the span's height (the second argument)</param>
    /// <param name="popup">the popup's height (the third argument)</param>
    /// <returns>the popup's top line (a signed word)</returns>
    // orig: sub_6C2B7 exe 0x62767 asm (the vertical counterpart of sub_6C296); tests: PopupPlacementTests
    // C: both halves divide toward zero (cwd; sub; sar), not floor; every sum is a 16-bit signed word, except the first test against 0, which the jge after the add makes
    // on the unwrapped sum (differential gui-v1-20: 513 of 4,165 generated inputs differed before this); the screen test is a signed compare of the wrapped word.
    // C: which argument is the span and which the popup is read from the clamps (199 - third keeps the popup on the screen); the callers push them in the original's
    // order with cited constants.
    public static int Vertical(int anchor, int span, int popup)
    {
        short top = (short)anchor, spanHeight = (short)span, popupHeight = (short)popup;
        // add dx,ax; jge: the jump tests SF == OF after the add, so the sum of the two words is compared to zero unwrapped (a wrapped short would lose the overflow flag)
        var displaced = (short)(top - Half(popupHeight));
        if (displaced + Half(spanHeight) < 0)
        {
            return 0;
        }
        var bottom = (short)((short)(top + Half(popupHeight)) + Half(spanHeight));
        if (bottom >= ScreenLimit)
        {
            return (short)(ScreenLimit - popupHeight);
        }
        return (short)(top + Half(spanHeight) - Half(popupHeight));
    }

    // cwd; sub ax,dx; sar ax,1: a signed halving that rounds toward zero
    private static int Half(short value) => (value + (value < 0 ? 1 : 0)) >> 1;
}
