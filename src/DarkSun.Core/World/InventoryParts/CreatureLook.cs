using System.Text;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The look window of a creature (the object action window's look case): the hit-point bar, the name, the class and level line, the attack lines and then up to four rows
/// of what ails the creature.
/// </summary>
/// <param name="world">the world whose records, effects and texts the window shows</param>
/// <param name="sliders">the bar the hit points are drawn with</param>
// orig: overlay 162 sub_69B2C exe 0x5FBEC (symbolic assembly read against the disassembly); the callees are sub_7B256 (SliderBar.Draw), sub_29C30 (IWindowCanvas.DrawText),
// sub_2D532 (PrintfFormatter), sub_7B39C (AttackLines.Draw) and sub_7AB60 (the stub 4272:008E, ConditionList.Nth); tests: CreatureLookTests
public sealed class CreatureLook(GameWorld world, SliderBar sliders)
{
    /// <summary>The columns and rows the window's lines start at.</summary>
    public const int Left = 6;
    public const int NameY = 0x10;
    public const int ClassY = 0x17;
    public const int AttackY = 0x1E;

    /// <summary>The rows a line may take (the attack lines and the rows of conditions share them).</summary>
    public const int Rows = 4;

    /// <summary>The height in pixels of one text row of the creature's look panel; a row's top is its number times this.</summary>
    public const int RowHeight = 7;

    /// <summary>The colours of the text: the foreground and the shade.</summary>
    public const int Foreground = 0x1F;
    public const int Shade = 0x11;

    private const int BarX = 5;
    private const int BarY = 5;
    private const int CharacterMaximumHitPoints = 8;
    private const int FirstRaceFormat = 0x87E;
    private const int OtherRaceFormat = 0x885;
    private const int StatusNames = 0x11DC;
    private const int FirstRow = 2;
    private const byte StatusWithConditions = (byte)CombatStatus.Okay;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly SliderBar _sliders = sliders ?? throw new ArgumentNullException(nameof(sliders));

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Draws the window of a creature: the bar of its hit points against its base hit points, its name, a line of its race and first class level, its attack lines, and then, in the
    /// rows left of four, its conditions one to a row (a creature whose status is not 1 shows the name of its status in each row instead).
    /// </summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="handle">the creature's handle</param>
    // orig: sub_69B2C exe 0x5FBEC asm (a0 the window, a6 the handle): the combat record is the pool's record of the catalog entry (3972:0C37 + 3 * handle) and the character record that
    // of its word +4; sub_7B256(window, 5, 5, the character's word +8, the combat record's word 0); the name (+0x28) at (6, 0x10) in the colours 0x1F and 0x11; the format DS:087E
    // when the character's byte +0x18 is 0 (else DS:0885) with the signed byte +0x24 at (6, 0x17); sub_7B39C(window, handle, 6, 0x1E, 0x1F, 0x11) gives the rows drawn; then while the
    // row is below 4: a status other than 1 with no condition looked at yet draws the name of the status (the table DS:11DC, four bytes an entry) and goes to the next row without
    // asking for a condition; else sub_7AB60(handle, the place, 0) gives the next condition and the place moves on, and a condition draws its name (the table 3F8D:FFFA + 6 * kind)
    // at the row (rows + 2) * 7 + 0x10; the row moves on in every case
    // C: the number of rows is a signed word; the kind is an unsigned byte; a status other than 1 shows its name in every remaining row because the place stays at 0 for it
    // DIVERGENCE: the name of a condition kind the effect screen's table does not have is the empty text
    public void Draw(IWindowCanvas window, int handle)
    {
        ArgumentNullException.ThrowIfNull(window);
        var records = _world.CombatRecords;
        var combat = records.CombatantOf(handle);
        var character = records.CharacterOf(handle);
        _sliders.Draw(window, BarX, BarY, CombatRecords.Word(character, CharacterMaximumHitPoints), CombatRecords.Word(combat, CombatRecords.HitPoints));
        window.DrawText(Name(combat), Left, NameY, Foreground, Shade);
        var format = character[CombatRecords.Race] == 0 ? FirstRaceFormat : OtherRaceFormat;
        window.DrawText(PrintfFormatter.Format(Data.Text(format), (short)(sbyte)character[CombatRecords.ClassLevels]), Left, ClassY, Foreground, Shade);
        var row = (short)_world.AttackLines.Draw(window, handle, Left, AttackY, Foreground, Shade);
        var place = 0;
        for (; row < Rows; row++)
        {
            var y = (row + FirstRow) * RowHeight + NameY;
            if (combat[CombatRecords.Status] != StatusWithConditions && place == 0)
            {
                window.DrawText(Data.Text(Data.Word(StatusNames + (combat[CombatRecords.Status] << 2))), Left, y, Foreground, Shade);
                continue;
            }
            var kind = ConditionList.Nth(_world.Effects?.Table, Flags, (short)handle, (short)place++, false);
            if (kind != 0)
            {
                window.DrawText(_world.EffectScreen.KindEntry(kind).Name ?? string.Empty, Left, y, Foreground, Shade);
            }
        }
    }

    private EffectKindFlags Flags =>
        _world.EffectScreen.KindFlags ?? throw new InvalidOperationException("The effect kind table is not set (EffectScreen.KindFlags).");

    private static string Name(ReadOnlySpan<byte> combat)
    {
        var name = combat.Slice(CombatRecords.NameOffset, CombatRecords.NameFieldLength);
        var end = name.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? name : name[..end]);
    }
}
