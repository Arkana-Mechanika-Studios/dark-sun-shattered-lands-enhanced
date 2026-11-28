using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>The numbers of the character sheet: the six ability scores, the hit points and psionic points as current over maximum, and the armour class.</summary>
// orig: overlay 167: sub_6EBB8 exe 0x65168, sub_6E6BB exe 0x64C6B, sub_6E73D exe 0x64CED, sub_6E7C0 exe 0x64D70 (matched C); the formats are DS:0E5A ("%d/%d"),
// DS:0E60 ("AC: %2d") and the label DS:0E10; tests: CharacterSheetTests
public sealed class SheetNumbers(PartsData data)
{
    private const int Format = 0xE11;
    private const int EmptyLabel = 0xE10;
    private const int Fraction = 0xE5A;
    private const int ArmourFormat = 0xE60;
    private const int PositionX = 0xF62;
    private const int PositionY = 0xF64;
    private const int Abilities = 6;
    private const int RowHeight = 7;
    private const int RowOffset = -2;
    private const int ScoreOffset = 34;
    // the sheet shows the character's base hit points and base psionic points as the maximum
    private const int MaximumHitPoints = CreationRecordLayout.BaseHitPoints;
    private const int MaximumPsionicPoints = CreationRecordLayout.BasePsionicPoints;

    private readonly PartsData _data = data ?? throw new ArgumentNullException(nameof(data));

    /// <summary>
    /// Writes the six ability scores of the creation sheet after the page behind them is restored: one row for each, the score as a number of two characters
    /// (a space before a score below ten), at the place the executable names.
    /// </summary>
    /// <param name="window">the creation window</param>
    /// <param name="combat">the scratch combat record (58 bytes), whose bytes +34..+39 are the scores</param>
    /// <param name="restoreBackground">copies the page behind the scores over the working page</param>
    // orig: sub_6EBB8 exe 0x65168 (no arguments; the window DS:11A4 and the scratch combat record DS:119C): sub_2D163 (the working page copied back from the clean
    // one; replaced.csv), then for i = 0 to 5 window_format_text at (DS:0F62, DS:0F64 + 7 * i - 2) with the format DS:0E11 of CreationSheet.Labelled (DS:0E10, the
    // signed byte +34 + i of the combat record)
    // C: the score is a signed byte sign-extended to a long; the row is a 16-bit int
    // DIVERGENCE: the window and the record are the caller's; the page copy sub_2D163 is the caller's delegate (the host's canvas copy)
    public void AbilityRows(IWindowCanvas window, ReadOnlySpan<byte> combat, Action restoreBackground) =>
        AbilityRows(window, combat, restoreBackground, _data.Word(PositionX), _data.Word(PositionY));

    /// <summary>The same with the position the caller keeps in the globals DS:0F62 (x) and DS:0F64 (y) when the function runs.</summary>
    /// <param name="window">the creation window</param>
    /// <param name="combat">the scratch combat record (58 bytes), whose bytes +34..+39 are the scores</param>
    /// <param name="restoreBackground">copies the page behind the scores over the working page</param>
    /// <param name="x">the word DS:0F62 (the executable's data holds only its initial value; the sheet code stores the live one)</param>
    /// <param name="y">the word DS:0F64</param>
    // orig: sub_6EBB8 exe 0x65168; tests: VerificationFollowupReplayTests (oracle/contracts/unverified/verification-followup.json ability-global-0..3: position (10, 20),
    // rows at y 18, 25, ..., 53; ability-erratum.json withdrew the four sheet-io.json ability rows, which did not bind these globals)
    public void AbilityRows(IWindowCanvas window, ReadOnlySpan<byte> combat, Action restoreBackground, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(restoreBackground);
        restoreBackground();
        for (var row = 0; row < Abilities; row++)
        {
            var rowY = (short)(y + row * RowHeight + RowOffset);
            var text = CreationSheet.Labelled(_data.Text(EmptyLabel), (sbyte)combat[ScoreOffset + row]);
            Draw(window, (short)x, rowY, GuiColor.Transparent, text);
        }
    }

    /// <summary>Writes a character's hit points as "current/maximum", centred on a point.</summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="character">the character record: the maximum at +8</param>
    /// <param name="combat">the combat record: the current hit points at +0</param>
    /// <param name="centre">the middle of the text, in window coordinates</param>
    /// <param name="y">the top of the text</param>
    /// <param name="transparent">the font colour that is left transparent (the word DS:1A58, 0xFF while a sheet is open)</param>
    // orig: sub_6E6BB exe 0x64C6B (window, record, combat record, x, y): sub_2D532 of DS:0E5A with the words combat +0 and record +8, x - the width of the text / 2
    // (sub_295F1), at least 1, then window_format_text with the format DS:0E11 and the colour words 0, DS:1A58 (a byte), 0xFE, DS:326E, 0x14, DS:3270
    // C: the width is halved as an int; the centre and the result are 16-bit ints
    public void HitPoints(IWindowCanvas window, ReadOnlySpan<byte> character, ReadOnlySpan<byte> combat, int centre, int y, byte transparent) =>
        Centred(window, CombatRecords.HitPoints, combat, MaximumHitPoints, character, centre, y, transparent);

    /// <summary>Writes a character's psionic points as "current/maximum", centred on a point.</summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="character">the character record: the maximum at +12</param>
    /// <param name="combat">the combat record: the current psionic points at +2</param>
    /// <param name="centre">the middle of the text, in window coordinates</param>
    /// <param name="y">the top of the text</param>
    /// <param name="transparent">the font colour that is left transparent (the word DS:1A58)</param>
    // orig: sub_6E73D exe 0x64CED: sub_6E6BB with the words combat +2 and record +12
    public void PsionicPoints(IWindowCanvas window, ReadOnlySpan<byte> character, ReadOnlySpan<byte> combat, int centre, int y, byte transparent) =>
        Centred(window, CombatRecords.PsionicPoints, combat, MaximumPsionicPoints, character, centre, y, transparent);

    /// <summary>Writes the armour class as "AC: " and a number of at least two characters.</summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="armourClass">the armour class</param>
    /// <param name="x">the left edge, in window coordinates</param>
    /// <param name="y">the top of the text</param>
    // orig: sub_6E7C0 exe 0x64D70 (window, number, x, y): sub_2D532 of the format DS:0E60 into an 80-byte buffer, window_format_text with the format DS:0E11 and the
    // colour words 0, 0xFF, 0xFE, DS:326E, 0x14, DS:3270
    // C: the number is a 16-bit int
    public void ArmourClass(IWindowCanvas window, int armourClass, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(window);
        Draw(window, x, y, GuiColor.Transparent, PrintfFormatter.Format(_data.Text(ArmourFormat), (short)armourClass));
    }

    private void Centred(IWindowCanvas window, int currentAt, ReadOnlySpan<byte> combat, int maximumAt, ReadOnlySpan<byte> character, int centre, int y, byte transparent)
    {
        ArgumentNullException.ThrowIfNull(window);
        var text = PrintfFormatter.Format(_data.Text(Fraction), WordAt(combat, currentAt), WordAt(character, maximumAt));
        var x = (short)(centre - window.TextWidth(text) / 2);
        if (x < 1)
        {
            x = 1;
        }
        Draw(window, x, y, transparent, text);
    }

    private static short WordAt(ReadOnlySpan<byte> record, int at) => (short)(record[at] | record[at + 1] << 8);

    private void Draw(IWindowCanvas window, int x, int y, int transparent, string text) =>
        window.FormatText(x, y, _data.Text(Format), 0, transparent, GuiColor.Font, window.TextColor, GuiColor.FontShade, window.ShadeColor, text);
}
