namespace DarkSun.Core.Frontend;

/// <summary>
/// The display hold: a run of window changes raises the hold counter so that the screen is shown once, when the last of them lets go.
/// </summary>
/// <param name="display">the display exchange (the host's present)</param>
// orig: the hold counter DS:0BB8, raised by ds_clear_pair_and_increment_0bb8 and let go by sub_284FD exe 0x1D8FD; tests: DifferentialPresentTests
public sealed class DisplayHold(IGuiDisplay display)
{
    /// <summary>The hold counter (DS:0BB8): above 0 the display is held.</summary>
    public short Count { get; set; }

    /// <summary>The redraw word the drawing routines set (DS:38D2), set to 1 before the exchange.</summary>
    public short RedrawPending { get; set; }

    /// <summary>The second exchange flag (DS:3CD4), set to 1 before the exchange.</summary>
    public short ExchangeEnabled { get; set; }

    /// <summary>
    /// Lets go of one hold (or of every hold with <paramref name="reset"/>); when none is left the exchange flags are set and the display is exchanged.
    /// </summary>
    /// <param name="reset">nonzero clears the counter first</param>
    // orig: sub_284FD exe 0x1D8FD matched: a nonzero argument clears DS:0BB8; a counter above 0 (signed) is counted down; at 0 ds_set_pair_38d2_3cd4 (DS:38D2 and DS:3CD4
    // set to 1) and the display exchange sub_3F3B7 (the host's present, replaced.csv); a negative counter holds the display for ever
    public void Release(ushort reset)
    {
        if (reset != 0)
        {
            Count = 0;
        }
        if (Count > 0)
        {
            Count--;
        }
        if (Count != 0)
        {
            return;
        }
        RedrawPending = 1;
        ExchangeEnabled = 1;
        display.Present();
    }
}
