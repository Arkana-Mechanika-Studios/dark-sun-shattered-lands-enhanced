using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>
/// The display hold: a counter that keeps the display exchange from running while a batch of drawing is under way. Releasing the hold lets the exchange run again once the
/// counter is back at zero.
/// </summary>
/// <typeparam name="TBitmap">the host's bitmap type (the cursor's)</typeparam>
/// <param name="cursor">the software cursor, which holds the redraw word</param>
/// <param name="exchange">the display exchange, which holds the enable word</param>
// the original is sub_284FD (exe 0x1D8FD, replaced by the host, so it has no map row; matched C, the unpublished byte-exact C reconstruction): `if (force) DS:0BB8 = 0; if (DS:0BB8 > 0) DS:0BB8--; if (DS:0BB8 == 0) { ds_set_pair_38d2_3cd4();
// sub_3F3B7(); }`; the helper sets the redraw word DS:38D2 and the enable word DS:3CD4 to 1 and sub_3F3B7 is DisplayExchange.Present; the increment of the counter is the holder's
// (CharacterRoster, InventoryScreenDraw: not ported through this class yet); tests: DisplayHoldTests, PresentationEntryReplayTests (the recorded function entries)
// UNVERIFIED: the callers still reach the exchange through IGuiDisplay.Present; this class is the faithful sub_284FD they can be moved to
public sealed class DisplayHold<TBitmap>(GuiCursor<TBitmap> cursor, DisplayExchange<TBitmap> exchange)
    where TBitmap : class
{
    private readonly GuiCursor<TBitmap> _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
    private readonly DisplayExchange<TBitmap> _exchange = exchange ?? throw new ArgumentNullException(nameof(exchange));

    /// <summary>How many holds are open (DS:0BB8).</summary>
    public short Count { get; set; }

    /// <summary>Releases one hold (or all of them for a nonzero force) and, with none left, asks for a redraw and runs the display exchange.</summary>
    /// <param name="force">nonzero clears the counter first</param>
    public void Release(int force)
    {
        if ((short)force != 0)
        {
            Count = 0;
        }
        if (Count > 0)
        {
            Count--;
        }
        if (Count == 0)
        {
            _cursor.RedrawPending = 1;
            _exchange.Enabled = 1;
            _exchange.Present();
        }
    }
}
