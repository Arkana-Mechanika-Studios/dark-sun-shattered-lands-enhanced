namespace DarkSun.Core.Characters;

/// <summary>
/// A character's state in play: name, current hit and psionic points, current abilities and armour class,
/// the items in hand, and its place in combat. The lasting sheet is <see cref="Character"/>.
/// UNCERTAIN: only HitPoints and Flags are confirmed from the original's code; the other field meanings are named from saved data and the game's screens.
/// </summary>
public sealed record Combatant
{
    /// <summary>The name the character is shown by.</summary>
    public string Name { get; init; } = "";

    /// <summary>The hit points the combatant has now.</summary>
    public short HitPoints { get; init; }
    public short PsionicPoints { get; init; }

    /// <summary>The index of the combatant's lasting sheet (<see cref="Character"/>).</summary>
    public short CharacterIndex { get; init; }

    /// <summary>The combatant's external id (the word at +6 of its record): the number the party roster and the object store name it by. Not the id word of <see cref="Character.Id"/>.</summary>
    public short Id { get; init; }

    /// <summary>Item pool indices (-1: none).</summary>
    public short ReadyItem { get; init; }
    public short Weapon { get; init; }
    public short Pack { get; init; }

    public byte SpecialAttack { get; init; }
    public byte SpecialDefense { get; init; }
    public short Icon { get; init; }
    public sbyte ArmorClass { get; init; }
    public byte Movement { get; init; }
    public byte Status { get; init; }
    public byte Allegiance { get; init; }
    public sbyte Thac0 { get; init; }
    public byte Priority { get; init; }
    public byte Flags { get; init; }
    public Abilities Abilities { get; init; }
}
