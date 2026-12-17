using System.Text;

namespace DarkSun.Core.Frontend;

/// <summary>
/// What the text drawing routines do for a control's caption: the UI font is made the active font, a text is measured with it, and a text is drawn at a
/// point with one remapped ink colour. The host implements it over its font and canvas.
/// </summary>
// the routines it stands for (not ported): sub_1F145 exe 0x14545 (gfx_set_text_context), sub_38529 exe 0x2D929 (the text measure, ported as Font.TextWidth), sub_3F0C4 exe 0x344C4 (the printf-like text draw with the clip list)
public interface IGuiTextPainter
{
    /// <summary>Makes the resident GUI font (the font record at DS:246305) the active font.</summary>
    void SelectUiFont();

    /// <summary>The advance of a text in the active font: the sum of its glyph widths.</summary>
    int TextWidth(ReadOnlySpan<byte> text);

    /// <summary>
    /// Draws a text with its top left at a point, after setting two entries of the font's colour map: entry 0 to 0 (transparent) and entry
    /// <paramref name="inkIndex"/> to <paramref name="ink"/>.
    /// </summary>
    void DrawText(int x, int y, int inkIndex, short ink, ReadOnlySpan<byte> text);
}

public sealed partial class GuiControls
{
    /// <summary>The bytes of a caption in the control record.</summary>
    public const int CaptionLength = 24;

    /// <summary>
    /// The font colour-map entry that carries a caption's ink as the callers name it (the word at DS:3C02; the program image holds 0x00FD). The painter maps it to the entry the
    /// start-up stored (GuiTextPainter.CaptionInk: 0xFE, written by sub_6AA78 exe 0x61104 and sub_60CF5 exe 0x56856).
    /// </summary>
    // sub_389FA, sub_3A5F6, sub_37612 and sub_3C4ED push the word DS:3C02 (word_57162) as the %C entry
    public const int CaptionInkIndex = 0xFD;

    /// <summary>The draw-flags bit that says a control shows its caption.</summary>
    public const ushort CaptionFlag = 0x10;

    /// <summary>
    /// Stores a control's caption: the text is copied (with its terminator) into a local 80-byte buffer and the first 24 bytes of that buffer go to the record.
    /// A longer text keeps its first 24 characters; a shorter one keeps all of it.
    /// </summary>
    /// <param name="control">the control record of this window</param>
    /// <param name="text">the caption, one char per original byte</param>
    /// <returns>0 always</returns>
    // orig: sub_389AE exe 0x2DDAE matched; tests: GuiCaptionTests
    // C: the original copies the whole string into the 80-byte local first, so a text longer than 79 characters overruns that buffer; only the first 24 bytes
    // are kept either way.
    // DIVERGENCE: the bytes after the text's terminator inside the 24 are whatever the local buffer held (stack residue); here the caption ends at the terminator.
    // DIVERGENCE: the original takes the pointer to the control's drawing sub-record; here the record is found by reference in this window (another window's record throws).
    public int SetCaption(GuiControlRecord control, string text)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(text);
        var bytes = Encoding.Latin1.GetBytes(text);
        var length = Math.Min(bytes.Length, CaptionLength);
        var end = Array.IndexOf(bytes, (byte)0, 0, length);
        var index = IndexOfRecord(control);
        _controls[index] = control with { Caption = Encoding.Latin1.GetString(bytes, 0, end < 0 ? length : end) };
        return 0;
    }

    /// <summary>
    /// Reads a control's caption: the 24 bytes of the record go to a local buffer and the string in it is copied to the caller's destination.
    /// </summary>
    /// <param name="control">the control record of this window</param>
    /// <param name="text">the caption, up to its first NUL</param>
    /// <returns>0 always</returns>
    // orig: sub_38B11 exe 0x2DF11 matched; tests: GuiCaptionTests
    // DIVERGENCE: a caption that fills all 24 bytes has no terminator inside them; the original's string copy then runs on into the (uninitialised) rest of its
    // 80-byte local buffer, here the text is the 24 characters.
    public int GetCaption(GuiControlRecord control, out string text)
    {
        ArgumentNullException.ThrowIfNull(control);
        text = ShownCaption(control);
        return 0;
    }

    /// <summary>
    /// Draws a control's caption when its draw flags carry <see cref="CaptionFlag"/>: the UI font is selected, the caption (its 24 bytes, ended after the
    /// 24th) is measured, placed at the control's left edge plus 2 (flag 2 of the control's flags), against its right edge less 2 (flag 8) or centred between
    /// the edges, and drawn two rows below the top in the ink colour (GUI colour slot 5).
    /// </summary>
    /// <param name="control">the control record</param>
    /// <param name="colors">the GUI colours; slot 5 is the ink</param>
    /// <param name="painter">the text drawing routines</param>
    /// <returns>0 always</returns>
    // orig: sub_389FA exe 0x2DDFA matched; tests: GuiCaptionTests
    // C: x, the measured width and the sum are 16-bit ints; the centring is (right - left) >> 1 (arithmetic shift) minus width >> 1, so an odd span rounds
    // down on each half separately. The caption is copied to a local with a NUL put after the 24th byte, so the measure and the draw see the text up to its NUL.
    // The right edge is the record's inclusive edge, left + width - 1, as GetRectangle reads it.
    public int DrawCaption(GuiControlRecord control, GuiColors colors, IGuiTextPainter painter)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(painter);
        if ((control.DrawFlags & CaptionFlag) == 0)
        {
            return 0;
        }
        painter.SelectUiFont();
        var text = Encoding.Latin1.GetBytes(ShownCaption(control));
        var width = painter.TextWidth(text);
        int left = (short)control.Left;
        int right = (short)(control.Left + control.Width - 1);
        int x;
        if ((control.Flags & 2) != 0)
        {
            x = left + 2;
        }
        else if ((control.Flags & 8) != 0)
        {
            x = right - (width + 2);
        }
        else
        {
            x = left + ((short)(right - left) >> 1) - ((short)width >> 1);
        }
        painter.DrawText((short)x, (short)(control.Top + 2), CaptionInkIndex, colors[5], text);
        return 0;
    }

    // the 24 bytes of the record up to the first NUL (a record built by hand may hold more or a NUL inside)
    private static string ShownCaption(GuiControlRecord control)
    {
        var text = control.Caption.Length > CaptionLength ? control.Caption[..CaptionLength] : control.Caption;
        var nul = text.IndexOf((char)0);
        return nul < 0 ? text : text[..nul];
    }

    private int IndexOfRecord(GuiControlRecord control)
    {
        var index = _controls.FindIndex(c => ReferenceEquals(c, control));
        return index >= 0 ? index : throw new ArgumentException("The control is not one of this window's records.", nameof(control));
    }
}
