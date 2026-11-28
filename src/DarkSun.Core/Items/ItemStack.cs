using DarkSun.Core.Objects;

namespace DarkSun.Core.Items;

/// <summary>
/// An item in the item pool: a definition with its quantity, value and charges, linked into a pack.
/// </summary>
// The fields mirror the saved 21-byte item record. The game rules (CombatRecords) read the same bytes under the names that say what they are; where the
// names here differ (Charges, Special, Bonus) they are kept because the lockstep and persistence recordings use them as JSON keys, and each summary says
// what the byte really is (settled 2026-11-21 from the rules' reads).
public sealed record ItemStack
{
    /// <summary>The item's external id (stored negated in the record).</summary>
    public short Id { get; init; }

    /// <summary>How many of the item the stack holds.</summary>
    public ushort Quantity { get; init; }

    /// <summary>The next stack of the same pack (-1: last).</summary>
    public short Next { get; init; }

    /// <summary>The item's value (the price it trades at).</summary>
    public ushort Value { get; init; }

    /// <summary>The pack the stack belongs to. UNCERTAIN: named from saved data, not traced in code.</summary>
    public short Pack { get; init; }

    /// <summary>The row of the item base-stat table, or <see cref="NoDefinition"/>.</summary>
    public short ItemIndex { get; init; }

    /// <summary>
    /// The item index of items without a base-stat row (10 of the 1,350 installed item records).
    /// UNCERTAIN: how the engine treats it is not yet traced.
    /// </summary>
    public const short NoDefinition = ObjectStore.NoObject;

    /// <summary>
    /// The word at +14 as saved. It is two bytes the rules read apart: +14 is the item's use counter, which an attack clears and each use counts down
    /// (<c>CombatRecords.ItemCooldown</c>), and +15 is the item's special power plus one, which also resets the counter (<c>CombatRecords.ItemSpecial</c>).
    /// </summary>
    public ushort Charges { get; init; }

    /// <summary>
    /// The byte at +16: the item's class byte (<c>CombatRecords.ItemPriorityByte</c>), which sizes the container a dying creature's loot goes into and which a
    /// dropped item keeps; not a special property.
    /// </summary>
    public byte Special { get; init; }

    /// <summary>The equipment cell the item sits in (item record byte 17, <c>RecordPools.ItemSlotByte</c>).</summary>
    public byte Slot { get; init; }

    /// <summary>The index of the item's name in the name table.</summary>
    public byte NameIndex { get; init; }

    /// <summary>
    /// The byte at +19: the high byte of the item's name index, which the rules read as a word at +18 (<c>CombatRecords.ItemName</c>; <see cref="NameIndex"/>
    /// is its low byte). It is NOT the enchantment bonus: that is the byte at +20 (<c>CombatRecords.ItemEnchant</c>, the item record's <c>Enchantment</c>).
    /// </summary>
    public sbyte Bonus { get; init; }
}
