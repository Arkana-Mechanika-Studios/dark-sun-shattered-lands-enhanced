using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.Text;

namespace DarkSun.Core.World.Inventory;

/// <summary>The rows that describe an item in a window: its name, and for a weapon its damage.</summary>
// orig: overlay 176 sub_7B55F exe 0x7286F (named symbolic assembly, read against it; the shared tails of the overlay are at link 2BA6 = the damage row and
// 2CDA = the end); tests: InterfaceRowsTests
public sealed class ItemRows(GameWorld world)
{
    private const int RowHeight = 7;
    private const int EnchantedNameFormat = 0x1D3E;

    /// <summary>The world whose records are read.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private CombatRecords Records => World.CombatRecords;

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Draws the rows of an item: its name (with its enchantment in front when it has one) and its damage. The damage row is left out only for an actor
    /// that is a creature (a handle of 4 or more with a combat record); for a party member and for no actor it is drawn.
    /// </summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="item">the item record's pool index</param>
    /// <param name="x">the left edge of the rows, in window coordinates</param>
    /// <param name="y">the top of the first row; each row is 7 pixels high</param>
    /// <param name="foreground">the text colour</param>
    /// <param name="background">the shade colour</param>
    /// <param name="actor">the handle of the actor the rows are for; 0x270F or more for none (the template's own blows and damage are shown)</param>
    /// <returns>the number of rows drawn: 0 for an item whose template is out of range, otherwise the name row (when it has a name) and the damage row</returns>
    // orig: sub_7B55F exe 0x7286F: the actor's combat record (the catalog index of the handle, DS:1665) is taken when the handle is below 0x270F; the item's
    // template (+10) at 0x270F or more ends it with no rows; a name (+18) below 0x270F is drawn by sub_29C30, as "%+d %Fs" (DS:1D3E: the enchantment byte
    // +20, the name of the name pool DS:166D) when the byte is not 0; an actor of 4 or more with a combat record ends it; the damage row is sub_7B7A1 over
    // the template's blows byte +11 (or the character record's byte +42 when its range byte +10 is 1 or less and the actor has a record), dice +13, sides
    // +12 and the bonus: template byte +14, plus the item's byte +20, plus the strength bonus sub_6898D of the actor (only with the character's blows),
    // plus the size modifier sub_68B09(item, template)
    // C: the pool indices are not range-checked; the range, blows, dice, sides, bonus and enchantment bytes are signed chars
    public int Draw(IWindowCanvas window, int item, int x, int y, int foreground, int background, int actor)
    {
        ArgumentNullException.ThrowIfNull(window);
        var hasCombat = (ushort)actor < ObjectStore.NoObject;
        var record = Records.Item(item);
        var template = (ushort)CombatRecords.Word(record, CombatRecords.ItemType);
        var nameId = (ushort)CombatRecords.Word(record, CombatRecords.ItemName);
        var rows = 0;
        if (template >= ObjectStore.NoObject)
        {
            return rows;
        }
        if (nameId < ObjectStore.NoObject)
        {
            var name = GameText.CString(Records.Name(nameId));
            var enchantment = (sbyte)record[CombatRecords.ItemEnchant];
            window.DrawText(enchantment != 0 ? PrintfFormatter.Format(Data.Text(EnchantedNameFormat), enchantment, name) : name, x, y, foreground, background);
            y += RowHeight;
            rows++;
        }
        if ((short)actor >= PartyRoster.Size && hasCombat)
        {
            return rows;
        }
        var type = Records.Template(template);
        var withCharacter = (sbyte)type[CombatRecords.TypeRange] <= 1 && hasCombat;
        var bonus = (short)((sbyte)type[CombatRecords.TypeDamageBonus] + (sbyte)record[CombatRecords.ItemEnchant]);
        int blows;
        if (withCharacter)
        {
            bonus = (short)(bonus + CombatStats.StrengthDamage(World.Objects, actor));
            blows = (sbyte)Records.CharacterOf(actor)[CombatRecords.Blows];
        }
        else
        {
            blows = (sbyte)type[CombatRecords.TypeRate];
        }
        bonus = (short)(bonus + CombatStats.DamageSizeModifier(World.Objects, item, template));
        if (hasCombat && World.Fixed)
        {
            blows = DiceText.ShownBlows(blows, CombatStats.SpeedClass(World, actor), true);
        }
        window.DrawText(DiceText.Format(Data, blows, (sbyte)type[CombatRecords.TypeDice], (sbyte)type[CombatRecords.TypeSides], bonus, World.Fixed), x, y, foreground,
            background);
        return rows + 1;
    }
}
