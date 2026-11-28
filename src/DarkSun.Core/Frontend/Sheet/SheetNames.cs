using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The names the character sheet writes from the executable's text tables: the gender and the race, the alignment, and the six ability labels.
/// </summary>
// orig: overlay 167: sub_6E5A7 exe 0x64B57 (matched C), sub_6E648 exe 0x64BF8 (matched C), sub_6EB6F exe 0x6511F (matched C); the tables are far pointers in the
// data segment (DS:0EA6, DS:0EAE, DS:0F06, DS:0EF2); tests: CharacterSheetTests
public sealed class SheetNames(PartsData data)
{
    private const int Format = 0xE11;
    private const int GenderTable = 0xEA6;
    private const int RaceTable = 0xEAE;
    private const int AbilityTable = 0xEF2;
    private const int AlignmentTable = 0xF06;
    private const int GenderByte = 25;
    private const int AlignmentByte = 26;
    private const int Abilities = 6;
    private const int RowHeight = 7;
    private const int CharacterWidth = 6;

    private readonly PartsData _data = data ?? throw new ArgumentNullException(nameof(data));

    /// <summary>
    /// Writes the gender of a character and, to the right of it, the race: the second name starts after the width of the first one's characters (6 pixels
    /// each) and one more.
    /// </summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="character">the character record (71 bytes): the race at +24, the gender at +25</param>
    /// <param name="x">the left edge of the gender, in window coordinates</param>
    /// <param name="y">the top of the line</param>
    // orig: sub_6E5A7 exe 0x64B57 (window, record, x, y): the gender is the entry of the signed byte +25 of the table DS:0EA6 (entries 1 and 2: MALE and FEMALE), the
    // race the entry of the signed byte +24 of DS:0EAE (the entries 1 to 8: HUMAN to THRI-KREEN; its entry 0 is the gender table's entry 2); the offset of the race is
    // (_strlen of the gender's near pointer + 1) * 6; each is drawn by window_format_text with the format DS:0E11 and the sheet colours
    // C: the index is a signed byte shifted left twice into a 16-bit offset, and the tables are not range checked; the x of the race is a 16-bit int
    // C: the length is taken of the near half of the gender pointer, the text drawn is the full far pointer
    // UNCERTAIN: the names (gender and race) are from the strings the tables point at, not from a traced caller
    public void GenderAndRace(IWindowCanvas window, ReadOnlySpan<byte> character, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(window);
        var gender = Entry(GenderTable, (sbyte)character[GenderByte]);
        var shift = (short)((gender.Near.Length + 1) * CharacterWidth);
        Draw(window, x, y, gender.Far);
        Draw(window, (short)(x + shift), y, Entry(RaceTable, (sbyte)character[CombatRecords.Race]).Far);
    }

    /// <summary>Writes the alignment of a character.</summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="character">the character record: the alignment is the signed byte at +26 (1 to 9, lawful good to chaotic evil)</param>
    /// <param name="x">the left edge, in window coordinates</param>
    /// <param name="y">the top of the line</param>
    // orig: sub_6E648 exe 0x64BF8 (window, record, x, y): window_format_text of the entry of the signed byte +26 in the table DS:0F06, with the format DS:0E11
    // C: the index is not range checked
    public void Alignment(IWindowCanvas window, ReadOnlySpan<byte> character, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(window);
        Draw(window, x, y, Entry(AlignmentTable, (sbyte)character[AlignmentByte]).Far);
    }

    /// <summary>Writes the six ability labels, one under the other.</summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="x">the left edge, in window coordinates</param>
    /// <param name="y">the top of the first label; each is 7 pixels lower than the one before</param>
    // orig: sub_6EB6F exe 0x6511F (window, x, y): for i = 0 to 5 window_format_text at (x, y + 7 * i) of the far pointer DS:0EF2 + 4 * i (STR: DEX: CON: INT: WIS: CHR:)
    public void AbilityLabels(IWindowCanvas window, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(window);
        for (var row = 0; row < Abilities; row++)
        {
            Draw(window, x, (short)(y + row * RowHeight), Entry(AbilityTable, row).Far);
        }
    }

    // the entry of a table of far pointers (the offset word, then the segment word): the text at the near offset, and the text the full pointer names, which is
    // nothing for a pointer whose segment is 0
    // DIVERGENCE: the original draws what lies at address 0:0 for a null pointer; here nothing
    private (string Near, string Far) Entry(int table, int index)
    {
        var at = (ushort)(table + (short)(index << 2));
        var near = _data.Text(_data.Word(at));
        return (near, _data.Word(at + 2) == 0 ? "" : near);
    }

    private void Draw(IWindowCanvas window, int x, int y, string text) =>
        window.FormatText(x, y, _data.Text(Format), 0, GuiColor.Transparent, GuiColor.Font, window.TextColor, GuiColor.FontShade, window.ShadeColor, text);
}
