namespace DarkSun.Core.Items;

/// <summary>The bits of the item template's second flag byte (template +15, <c>CombatRecords.TypeFlags2</c>) that the inventory screens read.</summary>
// orig: the tests of template byte +15 in sub_7860B-era inventory code, the object menu's flag builder sub_69761 and the item details panel
public static class ItemTemplateFlags
{
    /// <summary>The item is counted: its record has a quantity (coins, arrows, potions in a stack) that multiplies its value.</summary>
    public const int Quantity = 2;

    /// <summary>The item is a container (a bag or a box): it holds other items and cannot be put in another of its kind.</summary>
    public const int Container = 8;

    /// <summary>The item needs both hands.</summary>
    public const int TwoHanded = 0x40;

    /// <summary>The item is armour (the details panel shows its armour class line).</summary>
    // UNCERTAIN: the details panel names this bit Armor; the object menu reads the same bit while deciding the menu's flags
    public const int Armor = 0x80;
}
