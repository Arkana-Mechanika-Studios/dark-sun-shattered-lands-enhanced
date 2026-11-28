using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Frontend;

/// <summary>
/// Where the character creation reads and writes its two records: the 71-byte character record and the 58-byte combat record
/// (the scratch pair 38D4:0048 and 38D4:008F, and the party slot's copies). Offsets the combat code already names are those of
/// <see cref="CombatRecords"/>; the rest are named here once, by what the creation does with them.
/// </summary>
// the byte and word offsets the creation code of overlays 167 / 168 uses
public static class CreationRecordLayout
{
    // ---- the character record

    /// <summary>The experience points (a long).</summary>
    public const int Experience = 0;

    /// <summary>The character's base hit points (a word); the creation clamps it to the classes' range.</summary>
    public const int BaseHitPoints = 8;

    /// <summary>The highest hit points (a word); the creation zeroes it before it adds the classes' hit points up.</summary>
    public const int MaximumHitPoints = 10;

    /// <summary>The base psionic points (a word).</summary>
    public const int BasePsionicPoints = 12;

    /// <summary>The race (<see cref="CombatRecords.Race"/>), the creation's last race: the one the thirteenth picture shows.</summary>
    public const int LastRace = (int)Characters.Race.ThriKreen;

    /// <summary>The race whose hit points the creation doubles (the half-giant).</summary>
    public const int HalfGiantRace = (int)Characters.Race.HalfGiant;

    /// <summary>The gender byte: 1 male, 2 female.</summary>
    public const int Gender = 25;

    /// <summary>The alignment byte (1..9; 5 is the new character's).</summary>
    public const int Alignment = 26;

    /// <summary>The six ability scores of the character record (the combat record keeps its own at <see cref="CombatRecords.Abilities"/>).</summary>
    public const int Abilities = 27;

    /// <summary>The base armour class (a signed byte; 10 for a new character, 5 for a thri-kreen); the creation copies it to <see cref="CombatArmorClass"/>.</summary>
    public const int BaseArmorClass = CombatRecords.BaseArmorClass;

    /// <summary>The base movement (a byte); the creation sets it with the combat record's <see cref="CombatRecords.Movement"/>: 15 for a thri-kreen, 12 for the others.</summary>
    public const int BaseMovement = 40;

    /// <summary>The highest level each of the three classes has reached (three bytes).</summary>
    public const int HighestLevels = 63;

    // ---- the combat record

    /// <summary>The creation picture (a word, 0..13; race and gender follow from it).</summary>
    public const int Picture = 0x18;

    /// <summary>The combat record's armour class, the byte the character's <see cref="BaseArmorClass"/> is copied to.</summary>
    // orig: the +0x1A of the finish routine sub_6FCEC; the combatant record keeps its armour class there (CombatantRecord +26)
    public const int CombatArmorClass = 0x1A;

    /// <summary>The first of the three equipment links (words): the three hands, 9999 when empty.</summary>
    public const int HandLinks = 8;

    /// <summary>The constitution score of the combat record (<see cref="CombatRecords.Abilities"/> + 2).</summary>
    public const int Constitution = CombatRecords.Abilities + 2;

    /// <summary>The intelligence score of the combat record.</summary>
    public const int Intelligence = CombatRecords.Abilities + 3;

    /// <summary>The wisdom score of the combat record.</summary>
    public const int Wisdom = CombatRecords.Abilities + 4;
}

/// <summary>
/// The classes the creation screen offers, as the class bytes of the scratch character record hold them (the party record keeps the
/// game's own class ids, which the creation maps through a table of the executable).
/// </summary>
// the class ids ToggleClass takes (1 cleric .. 8 thief; the button order of the window)
public enum CreationClass : sbyte
{
    None = 0,
    Cleric = 1,
    Druid = 2,
    Fighter = 3,
    Gladiator = 4,
    Preserver = 5,
    Psionicist = 6,
    Ranger = 7,
    Thief = 8,
}
