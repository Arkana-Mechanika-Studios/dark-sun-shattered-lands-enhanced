using DarkSun.Core.Characters;
using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.Game;

/// <summary>A party member: which character it is, its state in play, its sheet, and where it stands.</summary>
public sealed record PartyMember(int CharacterIndex, Combatant Combatant, Character Character, Position Position);

/// <summary>A position on the region, in the coordinates the game stores for visible objects.</summary>
public readonly record struct Position(ushort X, ushort Y);

/// <summary>An occupied item-pool slot.</summary>
/// <param name="Enchantment">the item record's last byte (+20): the item's enchantment bonus (<c>CombatRecords.ItemEnchant</c>)</param>
public sealed record PoolItem(int Slot, ItemStack Item, byte Enchantment);

/// <summary>
/// The game's state between moves: the current region, the four party members, the item pool and the script engine's
/// variables. Grows subsystem by subsystem.
/// </summary>
public sealed record GameState(int Region, IReadOnlyList<PartyMember> Party, IReadOnlyList<PoolItem> Items,
    ScriptVariables Variables)
{
    /// <summary>The number of party members (<see cref="PartyRoster.Size"/>).</summary>
    public const int PartySize = PartyRoster.Size;
    /// <summary>The number of records in the item pool.</summary>
    public const int ItemPoolSize = 400;
}
