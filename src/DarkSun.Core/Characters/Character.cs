namespace DarkSun.Core.Characters;

/// <summary>
/// A character's race (the byte +24 of the character record, <c>CombatRecords.Race</c>). The playable races 1..8 are in the order of the original's race
/// names (the far-pointer table at DS:0EB2: human, dwarf, elf, half-elf, half-giant, halfling, mul, thri-kreen); higher values are creatures' races, which
/// the rules test by number (9, 14).
/// </summary>
// The order is confirmed by the rules: races 2 and 6 get the saving-throw bonus of Constitution * 2 / 7 (CharacterRules), AD&D's dwarf and halfling bonus;
// race 8 has eight hit dice and its own starting equipment (the thri-kreen).
public enum Race : byte
{
    None = 0,
    Human = 1,
    Dwarf = 2,
    Elf = 3,
    HalfElf = 4,
    HalfGiant = 5,
    Halfling = 6,
    Mul = 7,
    ThriKreen = 8,
}

/// <summary>UNCERTAIN: 1 male, 2 female (the premade characters' names; creation gives (index &amp; 1) + 1).</summary>
public enum Gender : byte
{
    None = 0,
    Male = 1,
    Female = 2,
}

/// <summary>
/// The engine's class ids (the class slots of a character), not the 1..8 creation choices.
/// UNCERTAIN: the names are matched to the premade party and the creation screens, not to a table in the code; the four cleric, druid and ranger ids are elemental-sphere variants whose
/// order is not established, so they are numbered, not named.
/// </summary>
public enum CharacterClass : sbyte
{
    None = 0,
    Cleric1 = 1, Cleric2 = 2, Cleric3 = 3, Cleric4 = 4,
    Druid1 = 5, Druid2 = 6, Druid3 = 7, Druid4 = 8,
    Fighter = 9,
    Gladiator = 10,
    Preserver = 11,
    Psionicist = 12,
    Ranger1 = 13, Ranger2 = 14, Ranger3 = 15, Ranger4 = 16,
    Thief = 17,
    GenericMage = 18,
    GenericCleric = 19,
    GenericPsionic = 20,
}

/// <summary>The six ability scores. UNCERTAIN: the order STR DEX CON INT WIS CHA is matched to the premade party's values, not to code.</summary>
public readonly record struct Abilities(byte Strength, byte Dexterity, byte Constitution, byte Intelligence,
    byte Wisdom, byte Charisma);

/// <summary>One of a character's (up to) three classes, its level and the highest level it has reached.</summary>
public readonly record struct ClassLevel(CharacterClass Class, byte Level, byte HighestLevel);

/// <summary>One attack form: how many, and the damage dice (Count x Dice d Sides + Bonus).</summary>
public readonly record struct Attack(byte Count, byte Dice, byte Sides, sbyte Bonus);

/// <summary>
/// A character's lasting sheet: experience, base hit and psionic points, race, abilities, classes and the
/// derived combat base values. The fight-time state (current HP, name, items in hand) is <see cref="Combatant"/>.
/// UNCERTAIN: only BaseHitPoints is confirmed from the original's code; the other field meanings are named from saved data and the game's screens.
/// </summary>
public sealed record Character
{
    /// <summary>The experience points the character has now.</summary>
    public uint Experience { get; init; }
    public uint HighestExperience { get; init; }
    public ushort BaseHitPoints { get; init; }
    public ushort HighestHitPoints { get; init; }
    public ushort BasePsionicPoints { get; init; }

    /// <summary>The id word at +14 of the character record (not the combatant's external id, <see cref="Combatant.Id"/>); its meaning is not established beyond the saved word.</summary>
    public ushort Id { get; init; }

    /// <summary>The classes this character may take (a bit mask; its encoding is not established).</summary>
    public ushort LegalClasses { get; init; }


    /// <summary>The character's race.</summary>
    public Race Race { get; init; }

    /// <summary>The character's gender.</summary>
    public Gender Gender { get; init; }
    public byte Alignment { get; init; }

    /// <summary>The character's ability scores.</summary>
    public Abilities Abilities { get; init; }

    /// <summary>Always three slots; unused ones have class None.</summary>
    public IReadOnlyList<ClassLevel> Classes { get; init; } = [];

    public sbyte BaseArmorClass { get; init; }
    public byte BaseMovement { get; init; }
    public byte MagicResistance { get; init; }
    public byte Blows { get; init; }

    /// <summary>Always three attack forms.</summary>
    public IReadOnlyList<Attack> Attacks { get; init; } = [];

    /// <summary>Always five saving-throw values.</summary>
    public IReadOnlyList<byte> SavingThrows { get; init; } = [];

    public byte Allegiance { get; init; }
    public byte Size { get; init; }
    public byte SpellGroup { get; init; }
    public byte PsionicGroup { get; init; }
    public ushort SoundEffect { get; init; }
    public ushort AttackSound { get; init; }
}
