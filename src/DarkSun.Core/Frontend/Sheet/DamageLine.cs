using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>The line of the statistics sheet that tells what the selected character hits for: "DAM: 1*2D6+3".</summary>
// orig: overlay 167: sub_6E809 exe 0x64DB9 (named symbolic assembly, read against it); the texts are DS:0E68 ("DAM: "), DS:0E6E (".5"), DS:0E71 ("*"), DS:0E73 ("D"),
// DS:0E75 ("+") and the format DS:0E11; tests: DamageLineTests
public sealed class DamageLine(GameWorld world)
{
    private const int Format = 0xE11;
    private const int Label = 0xE68;
    private const int HalfBlow = 0xE6E;
    private const int Times = 0xE71;
    private const int DiceMark = 0xE73;
    private const int Plus = 0xE75;
    private const int PartLimit = 0x14;
    private const int LineLimit = 0x50;
    private const int NoWeapon = -2;
    private const int MeleeDistance = 1;
    private const int TemplateSides = 0xC;
    private const int TemplateDice = 0xD;
    private const int TemplateBonus = 0xE;

    /// <summary>The world whose records are read.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private CombatRecords Records => World.CombatRecords;

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Writes the damage of the selected character: the blows (in whole blows, ".5" for a half one) and a star, the dice, a "D", the sides, a "+" and the damage
    /// bonus with the strength bonus. The weapon is the first melee weapon the character holds, whose template gives the dice and sides and whose enchantment adds
    /// to the bonus; with no melee weapon the attack of the character's first attack slot is told.
    /// </summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="x">the left edge of the line, in window coordinates</param>
    /// <param name="y">the top of the line</param>
    // orig: sub_6E809 exe 0x64DB9 (window, x, y): the selected actor 3931:025B; sub_2BACD (its list), the text DS:0E68 copied to the line buffer 3931:004B,
    // sub_6362A (-2, the list, 1) the first melee weapon; none (0xFFFF): 42AB:007A (sub_83A5C, the actor, 0) answers the blows, dice, sides and bonus; else the blows are
    // the signed byte +42 of the actor's character record, the dice and sides the signed bytes +13 and +12 of the item's template, and the bonus the template's signed +14
    // plus the item's signed +20. The parts are built in a work buffer with _itoa and the bounded strcat sub_2D2EB: the blows halved (an int division, toward zero),
    // ".5" when the low bit is set, "*" (limit 0x14) then added to the line (limit 0x50); the dice and "D"; the sides and "+"; the bonus plus the strength damage
    // sub_6898D; then window_format_text with the format DS:0E11 and the colour words 0, 0xFF, 0xFE, DS:326E, 0x14, DS:3270
    // C: the blows are halved as a signed int, but the half-blow test is the low bit of the two's complement value; the dice, sides and bonus are signed bytes
    public void Draw(IWindowCanvas window, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(window);
        var actor = World.Inventory.State.SelectedActor;
        var list = new AttackList();
        list.Collect(World, actor);
        var line = Data.Text(Label);
        int blows, dice, sides, bonus;
        var found = (ushort)list.NextWeapon(Records, NoWeapon, MeleeDistance, out _);
        if (found == 0xFFFF)
        {
            (blows, dice, sides, bonus) = World.Rules.WeaponDice(actor, 0);
        }
        else
        {
            var item = Records.Item(list.Index(found));
            var type = CombatRecords.Word(item, CombatRecords.ItemType);
            var template = Records.Template(type);
            blows = (sbyte)Records.Character(actor)[CombatRecords.Blows];
            dice = (sbyte)template[TemplateDice];
            sides = (sbyte)template[TemplateSides];
            bonus = (sbyte)template[TemplateBonus] + (sbyte)item[CombatRecords.ItemEnchant]
                + MaterialPenalty(CombatStats.DamageSizeModifier(World.Objects, list.Index(found), type), World.Fixed);
        }
        if (World.Fixed)
        {
            blows = DiceText.ShownBlows(blows, CombatStats.SpeedClass(World, actor), true);
        }
        var part = Number(blows / 2);
        if ((blows & 1) == 1)
        {
            part = BoundedText.Append(part, Data.Text(HalfBlow), PartLimit);
        }
        line = BoundedText.Append(line, BoundedText.Append(part, Data.Text(Times), PartLimit), LineLimit);
        line = BoundedText.Append(line, BoundedText.Append(Number(dice), Data.Text(DiceMark), PartLimit), LineLimit);
        line = BoundedText.Append(line, BoundedText.Append(Number(sides), Data.Text(Plus), PartLimit), LineLimit);
        line = BoundedText.Append(line, Number(CombatStats.StrengthDamage(World.Objects, actor) + bonus), LineLimit);
        window.FormatText(x, y, Data.Text(Format), 0, GuiColor.Transparent, GuiColor.Font, window.TextColor, GuiColor.FontShade, window.ShadeColor, line);
    }

    /// <summary>The part of the weapon's material (the damage adjustment of an unenchanted weapon of a weak class, sub_68B09) the line adds to the bonus.</summary>
    // BUG: the line leaves out the damage adjustment of a weapon of a weak material, which the attack and the inventory line both apply
    internal static int MaterialPenalty(int adjustment, bool fixedMode) =>
        // FIX(view-character-dam-material): the adjustment is added, as the attack adds it
        fixedMode ? adjustment : 0;

    // _itoa (value, buffer, 10) of a 16-bit int
    private static string Number(int value) => ((short)value).ToString(System.Globalization.CultureInfo.InvariantCulture);
}
