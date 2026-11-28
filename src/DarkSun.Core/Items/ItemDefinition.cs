namespace DarkSun.Core.Items;

/// <summary>
/// An item kind's base stats (a row of the IT1R table): how it is used, its damage and weight, where it is worn, and
/// who may use it. Instances (<see cref="ItemStack"/>) point at a row through their ItemIndex.
/// UNCERTAIN: the field meanings are named from the rewrite's verified uses (combat, shops, equipping) and saved data; unused fields are not confirmed from the original's code.
/// </summary>
public sealed record ItemDefinition
{
    /// <summary>Bits: 0x01 melee, 0x02 missile, 0x04 shield, 0x08 ammunition, 0x10 thrown.</summary>
    public ushort EquipClass { get; init; }

    /// <summary>Bits: 0x08 blunt, 0x10 slashing, 0x20 piercing (magic weapons add others).</summary>
    public ushort DamageType { get; init; }

    /// <summary>Tenths of a pound.</summary>
    public ushort Weight { get; init; }

    /// <summary>The template's class byte: its low nibble is the material the details window names, bits 0x10 and 0x20 mark an item too big to carry.</summary>
    public byte Material { get; init; }

    /// <summary>The slot class: which equipment cells the item fits (template byte 9).</summary>
    public byte Slot { get; init; }

    /// <summary>The weapon's range.</summary>
    public byte Range { get; init; }

    /// <summary>The attacks per round the weapon gives.</summary>
    public byte Attacks { get; init; }

    /// <summary>The sides of each damage die.</summary>
    public byte DieSides { get; init; }

    /// <summary>The number of damage dice.</summary>
    public byte DiceCount { get; init; }

    /// <summary>The damage or enchantment bonus.</summary>
    public sbyte Bonus { get; init; }

    /// <summary>Bits: 0x02 missile, 0x40 two-handed, 0x80 armour.</summary>
    public byte Flags { get; init; }

    /// <summary>The classes that may use it (the mask behind [UseableBy]).</summary>
    public ushort LegalClasses { get; init; }

    /// <summary>The armour class the item gives before any bonus.</summary>
    public sbyte BaseArmorClass { get; init; }
}
