namespace DarkSun.Core.Frontend;

/// <summary>
/// Two small pieces of the character sheet the creation and statistics screens draw: the text of a label with a number, and the square bullets beside the six
/// ability rows.
/// </summary>
// orig: overlay 167: sub_6EC37 exe 0x651E7 (matched C), sub_6EA3F exe 0x64FEF (matched C); tests: CreationSheetTests
public static class CreationSheet
{
    private const int TextLimit = 0x50;
    private const string Pad = " ";
    private const int Rows = 6;
    private const int RowHeight = 7;
    private const int BulletSize = 3;
    private const int ShadowInk = 0x1F;

    /// <summary>
    /// A label and a number: the label (at most 80 characters) without its last character, a space when the number is below ten as an unsigned value, and the
    /// number in decimal, the whole within 79 characters.
    /// </summary>
    /// <param name="label">the label text (a string of the data segment)</param>
    /// <param name="value">the number (a long; the ability rows pass a score)</param>
    // orig: sub_6EC37 exe 0x651E7 (label, value): strlen limited to 80 and copied to the buffer DS:49E63F; _ltoa of the value in radix 10; a value that is below 10
    // as an unsigned long first gets the pad string DS:0E6C (one space) appended by sub_2D2EB (exe 0x226EB: nothing when the text is already at the limit, the
    // append cut so the text stays below the limit), then the number the same way; the result is the buffer
    // C: the compare with ten is unsigned, so a negative number gets no pad; the label is cut at 80 characters and then nothing more fits
    // BUG: the label is copied to 3931:004B
    // (_mechanic_item_49e63f) but the terminator is written at 3931:004A + length (_mechanic_item_e17f53), one byte early, so it replaces the label's last character
    // (a label of one character becomes empty); kept, as the original shows it (differential oracle, contracts/differential/inventory-creation-v1-23,
    // 4,080 cases; the unpublished C reconstruction's symbol tables)
    /// <param name="fixedMode">the Fixed mode (<see cref="GameplayMode.Fixed"/>): the label keeps its last character</param>
    public static string Labelled(string label, int value, bool fixedMode = false)
    {
        ArgumentNullException.ThrowIfNull(label);
        var copied = Math.Min(label.Length, TextLimit);
        // FIX(sub_6EC37-label-terminator): the terminator is written after the label, which keeps its last character
        var text = fixedMode ? label[..copied] : copied > 0 ? label[..(copied - 1)] : string.Empty;
        if ((uint)value < 10)
        {
            text = Append(text, Pad);
        }
        return Append(text, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    // the bounded strcat sub_2D2EB exe 0x226EB (destination, source, limit), a platform helper the host replaces; the same rule as a local helper
    private static string Append(string text, string extra)
    {
        if (text.Length >= TextLimit)
        {
            return text;
        }
        return text.Length + extra.Length < TextLimit ? text + extra : text + extra[..(TextLimit - text.Length - 1)];
    }

    /// <summary>The bullets of the six ability rows: for each row a square of 4 by 4 in the ink and its shadow, 7 rows apart.</summary>
    /// <param name="x">the first square's left edge</param>
    /// <param name="y">the first row's top edge</param>
    /// <param name="shadow">the shadow's offset from the square (the screens pass 1)</param>
    /// <param name="ink">the square's colour (DS:3270)</param>
    /// <param name="fill">fills a rectangle of the creation window: left, top, right, bottom, colour</param>
    // orig: sub_6EA3F exe 0x64FEF (x, y, offset): for i = 0 to 5 window_fill_rect (DS:11A4, x, y + 7 * i, x + 3, y + 7 * i + 3, DS:3270) and the same rectangle
    // moved by the offset in both directions in colour 0x1F; the shadow is drawn after the square
    // C: the coordinates are 16-bit words
    // DIVERGENCE: window_fill_rect (sub_3B85C exe 0x30C5C) is the caller's fill
    public static void Bullets(short x, short y, short shadow, short ink, Action<short, short, short, short, short> fill)
    {
        ArgumentNullException.ThrowIfNull(fill);
        for (var row = 0; row < Rows; row++)
        {
            var top = (short)(y + RowHeight * row);
            fill(x, top, (short)(x + BulletSize), (short)(top + BulletSize), ink);
            var shadowTop = (short)(y + shadow + RowHeight * row);
            fill((short)(x + shadow), shadowTop, (short)(x + shadow + BulletSize), (short)(shadowTop + BulletSize), ShadowInk);
        }
    }
}
