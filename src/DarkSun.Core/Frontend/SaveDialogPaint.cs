using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>The paint callback of the load and save dialog: its backdrop picture at the window's corner.</summary>
// orig: sub_7CDFD exe 0x7450D (matched C, overlay 178): the callback the opener sub_7CE1D registers with sub_36C07 (the dword at +0xFD of the window
// record, which sub_364D8 calls before it draws the controls; see GuiOpenWindow.BeforeControlsCallback). The matched C names it save_dialog_cleanup; what it does is
// draw. tests: SaveDialogPaintTests
public sealed class SaveDialogPaint(PieceBitmaps pieces)
{
    /// <summary>The picture of the interface table the dialog's backdrop is.</summary>
    public const int Backdrop = 0x11;

    private readonly PieceBitmaps _pieces = pieces ?? throw new ArgumentNullException(nameof(pieces));

    /// <summary>Draws the backdrop at the window's corner.</summary>
    /// <param name="windowX">the word at +150 of the window's record</param>
    /// <param name="windowY">the word at +152</param>
    /// <returns>0 always</returns>
    // orig: sub_7CDFD exe 0x7450D: sub_7BC93(0x11, the word at +150, the word at +152, 0) = PieceBitmaps.Draw
    // UNCERTAIN: the two words at +150 and +152 are taken to be the window's origin, as in PieceBitmaps.DrawWindowBackground.
    public int Paint(int windowX, int windowY)
    {
        _pieces.Draw(Backdrop, windowX, windowY, 0);
        return 0;
    }
}
