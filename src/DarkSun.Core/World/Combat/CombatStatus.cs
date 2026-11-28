namespace DarkSun.Core.World.Combat;

/// <summary>
/// The status byte of a combat record (<see cref="CombatRecords.Status"/>, +28), named in the game's own words: the status line under a portrait shows the
/// word of this table for every status but <see cref="Okay"/>, which shows the creature's first condition instead.
/// </summary>
// orig: the far-pointer table DS:11DC (four bytes an entry) that sub_7AA7B (StatusText) and the creature look read; the meanings follow the damage rules of
// DamageApplier (hit points at or below 0: OutCold, ten below 0: Dead, 10000 damage or more: Gone)
public enum CombatStatus : byte
{
    /// <summary>A party slot whose character is still being made.</summary>
    New = 0,

    /// <summary>In condition: acts normally.</summary>
    Okay = 1,

    /// <summary>Stunned: cannot act; resting or healing makes it <see cref="Okay"/> again.</summary>
    Stunned = 2,

    /// <summary>Out cold (unconscious): the hit points fell to 0 or below; resting or healing makes it <see cref="Okay"/> again.</summary>
    OutCold = 3,

    /// <summary>Dying.</summary>
    Dying = 4,

    /// <summary>Dead: the hit points fell ten below 0.</summary>
    Dead = 5,

    /// <summary>Animated (raised as undead).</summary>
    Animated = 6,

    /// <summary>Petrified (turned to stone).</summary>
    Petrified = 7,

    /// <summary>Gone: destroyed outright (10000 damage or more, or disintegrated); resting cannot bring it back.</summary>
    Gone = 8,
}
