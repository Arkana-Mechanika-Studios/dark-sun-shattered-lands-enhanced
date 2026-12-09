using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>The line of the character sheets that shows a character's experience and, in brackets, what the next level needs.</summary>
/// <param name="tables">the executable's class tables (the experience thresholds are in the segment 38F0)</param>
// orig: overlay 170 sub_712C9 exe 0x67CD9 (symbolic TASM, read against the disassembly); tests: ExperienceLineTests
public sealed class ExperienceLine(CreationTables tables)
{
    /// <summary>The size of the text buffer in characters, the terminator included.</summary>
    public const int Limit = 0x50;

    /// <summary>The label of the line.</summary>
    // orig: the string at DS:10EB
    public const string Label = "EXP: ";

    private const string Open = " (";
    private const string Close = ")";
    private const string Trail = " ";
    private const int ClassCount = 3;
    private const byte NoLevel = 9;
    private const int ThresholdTable = 0x27C;
    private const int ClassRow = 0x28;
    private const int ThresholdScale = 100;

    /// <summary>Whether the line keeps the label's last character (<see cref="GameplayMode.Fixed"/>; see <see cref="CreationSheet.Labelled"/>).</summary>
    // C: the host sets it from the game's mode; Classic by default
    public GameplayMode Mode { get => ModeSource?.Invoke() ?? _mode; set => _mode = value; }

    /// <summary>Where <see cref="Mode"/> comes from when set: the running game's mode (the host sets it); otherwise the value set last.</summary>
    public Func<GameplayMode>? ModeSource { get; set; }

    private GameplayMode _mode;

    private readonly CreationTables _tables = tables ?? throw new ArgumentNullException(nameof(tables));

    /// <summary>Draws the line in a window.</summary>
    /// <param name="window">the window (the first argument, a far pointer)</param>
    /// <param name="character">the character record of 71 bytes (the second argument, a far pointer)</param>
    /// <param name="x">the text's left, in window coordinates</param>
    /// <param name="y">the text's top, in window coordinates</param>
    // orig: sub_712C9 exe 0x67CD9 (window, record, x, y): the text of <see cref="Text"/>, then window_format_text(window, x, y, DS:10D2 "%C%C%C%s", 0, 0xFE00FF, DS:326E,
    // 0x14, DS:3270, text), the very call sub_29C30 makes (IWindowCanvas.DrawText) with the interface mode's text colour and shade
    // DIVERGENCE: the original builds the text in the buffer at 3931:004B, which sub_6EC37 also uses and which stays behind; the text is a value here
    public void Draw(IWindowCanvas window, ReadOnlySpan<byte> character, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.DrawText(Text(character), x, y, window.TextColor, window.ShadeColor);
    }

    /// <summary>
    /// The text of the line: the label with the experience, then, when some class has a next level, its threshold in brackets, then a space. The threshold is the
    /// smallest one that is not 0 among the character's classes; only the first class counts for a human (the race, the byte +0x18).
    /// </summary>
    /// <param name="character">the character record of 71 bytes: the experience (a long) at +0, the classes at +0x21 and the levels at +0x24, three bytes each</param>
    // orig: sub_712C9 exe 0x67CD9: sub_6EC37(DS:10EB, the long at +0); for each of the three slots in turn, unless the level byte is 9 or the class (a signed byte) is 0,
    // the threshold is 100 times the word at 38F0:027C + 0x28 * class + 2 * level (a signed byte); the threshold kept is the first one, then each smaller one that is
    // not 0; the loop ends after a slot when the byte +0x18 (the race) is 1, a human. A threshold not 0 is written by _ltoa as " (", the number and ")" appended by sub_2D2EB with the limit
    // 0x50; the space DS:10EF is appended in any case
    // C: the class and the level are signed bytes and the index is a 16-bit word (cx * 0x28 + level * 2 wraps); the thresholds are compared as signed longs, and a word
    // times 100 never reaches the sign; the first slot's threshold is kept even when it is 0, so a later one of any size replaces it
    // UNCERTAIN: that the word at 38F0:027C + 0x28 * class + 2 * level is the experience (in hundreds) the next level needs is read from the use of the table by
    // CharacterCreation.SetStartingLevels (the threshold of level 3 is the word 0x280, the level 2 index 0x27E)
    public string Text(ReadOnlySpan<byte> character)
    {
        var text = CreationSheet.Labelled(Label, BinaryPrimitives.ReadInt32LittleEndian(character), Mode == GameplayMode.Fixed);
        var next = NextLevel(character);
        if (next != 0)
        {
            text = BoundedText.Append(text, Open, Limit);
            text = BoundedText.Append(text, next.ToString(System.Globalization.CultureInfo.InvariantCulture), Limit);
            text = BoundedText.Append(text, Close, Limit);
        }
        return BoundedText.Append(text, Trail, Limit);
    }

    private int NextLevel(ReadOnlySpan<byte> character)
    {
        var next = 0;
        for (var slot = 0; slot < ClassCount; slot++)
        {
            if (character[CombatRecords.ClassLevels + slot] != NoLevel && (sbyte)character[CombatRecords.ClassIds + slot] is var cls and not 0)
            {
                var level = (sbyte)character[CombatRecords.ClassLevels + slot];
                var offset = unchecked((short)(cls * ClassRow + level * 2)) + ThresholdTable;
                var threshold = _tables.Word(CreationTables.Races, offset) * ThresholdScale;
                if (next == 0 || (threshold < next && threshold != 0))
                {
                    next = threshold;
                }
            }
            if (character[CombatRecords.Race] == (byte)Race.Human)
            {
                break;
            }
        }
        return next;
    }
}
