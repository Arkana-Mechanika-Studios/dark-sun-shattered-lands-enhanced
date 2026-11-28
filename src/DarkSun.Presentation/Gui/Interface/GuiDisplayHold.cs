using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui.Interface;

/// <summary>
/// The display hold the openers of the in-game interface take around a window opening: the software cursor is taken off the page and neither drawn nor erased until the release, which
/// draws it again.
/// </summary>
/// <typeparam name="TBitmap">the host's bitmap type (the cursor's; the stack's is <see cref="GuiBitmap"/>)</typeparam>
/// <param name="cursor">the stack's software cursor, which holds the lock words and draws and erases itself</param>
// orig: sub_2849C exe 0x1D89C (Hold, matched seg_1587/sub_2849c.c) and sub_284BD exe 0x1D8BD (Release, matched seg_1587/sub_284bd.c); the counter is the byte DS:0BBA, the lock words
// DS:3C46 (no drawing) and DS:3C48 (no erasing) and the flip word DS:3C4A; the callees are sub_3988F (GuiCursor.Erase) and sub_3964D (GuiCursor.Draw); tests: GuiDisplayHoldTests
// DIVERGENCE: replaced.csv gave both to the host ("the host presents whole frames"); the SDL host presents the page it has drawn, but the cursor must not be drawn into the page while a window
// opens (the pixels it saves would be the half-drawn window's), so the stack runs the originals over its cursor. The flip word DS:3C4A is set to 1 as the original does at the release; the stack
// draws on one page that is also the shown page, so the flip never takes place
public sealed class GuiDisplayHold<TBitmap>(GuiCursor<TBitmap> cursor)
    where TBitmap : class
{
    private readonly GuiCursor<TBitmap> _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));

    /// <summary>The hold counter: 0 when the cursor is free, 1 while it is held.</summary>
    // orig: byte DS:0BBA (state_4356_0BBA)
    public sbyte Count { get; private set; }

    /// <summary>
    /// Holds the cursor when it is free: the cursor is erased, drawing and erasing are locked and the counter becomes 1. A cursor already held stays so (the counter does not count
    /// nested holds).
    /// </summary>
    // orig: sub_2849C: DS:0BBA other than 0 returns; sub_3988F; DS:3C46 = DS:3C48 = 1; DS:0BBA++
    public void Hold()
    {
        if (Count != 0)
        {
            return;
        }
        _cursor.Erase();
        _cursor.DrawLocked = 1;
        _cursor.EraseLocked = 1;
        Count++;
    }

    /// <summary>
    /// Lets the cursor go: the counter is cleared (with <paramref name="force"/>) or taken down by one (never below 0), and when it is 0 the flip word is set, the locks are cleared and the
    /// cursor is drawn.
    /// </summary>
    /// <param name="force">nonzero to clear the counter whatever it holds</param>
    // orig: sub_284BD (force): a nonzero argument stores 0 in DS:0BBA, else it is decremented and a negative result is stored as 0; with DS:0BBA other than 0 it returns; DS:3C4A = 1,
    // DS:3C46 = DS:3C48 = 0, sub_3964D
    public void Release(bool force)
    {
        Count = force ? (sbyte)0 : (sbyte)(Count - 1);
        if (Count < 0)
        {
            Count = 0;
        }
        if (Count != 0)
        {
            return;
        }
        _cursor.PageFlipping = 1;
        _cursor.DrawLocked = 0;
        _cursor.EraseLocked = 0;
        _cursor.Draw();
    }

    /// <summary>Runs an opener with the cursor held and releases it after (unless the opener released it already, at its cursor selection), as the interface's openers do.</summary>
    /// <param name="open">the opener</param>
    public void Around(Action open)
    {
        ArgumentNullException.ThrowIfNull(open);
        Hold();
        try
        {
            open();
        }
        finally
        {
            if (Count != 0)
            {
                Release(true);
            }
        }
    }
}
