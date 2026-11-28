namespace DarkSun.Core.World;

/// <summary>
/// The kinds of effect record (the byte at +6 of an effect, also the bit a creature's condition bitmap sets for it) that the rules act on.
/// Each member is named by the game's own word for the kind (the text in the table of <c>EffectKindTable</c>, checked by letters against the
/// executable in <c>GameNameTableTests</c>); the summary says what the code does with the kind (what it tests, clears or grants).
/// </summary>
// UNCERTAIN: the summaries come from the rules' behaviour only, and some do not match the game's word for the kind (the code that tests kind 0x12, the
// game's name for a fear ward, reflects one power; kind 0x27, named for a protection, spreads fear): the behaviour was read off the code, the names off the table, and
// neither is corrected by the other here. The members were named after their behaviour until 2026-11-21 (Poison for the game's Acid, Revive for Poisoned,
// Immobilised for Paralyzed, Hold for kind 0x40 ...)
// The kinds of the table the game leaves unnamed (an empty name, no icon): 6, 27 and 54; kind 45 has a name and no icon; the table's last record
// (kind 74) is zeros. No member is named for them
public enum EffectKind : byte
{
    /// <summary>Damage over time (the game calls it acid): 2d4 damage at the start of each of its turns, one charge removed at the end of each; rest clears it.</summary>
    Acid = 0x01,

    /// <summary>Caps the armor class at 6 (when kind 56 is not held); a power that reaches its target removes it.</summary>
    ImprovedAC = 0x02,

    /// <summary>Forbids casting: the cast bit of the action word is cleared and a spell use is refused. One of the four kinds (with 10, 11 and 17) that set a party member's flag bits 5 and 6.</summary>
    Berserk = 0x03,

    /// <summary>One better armor class (the adjustment goes down by one).</summary>
    Biofeedback = 0x04,

    /// <summary>+1 to the creature's attack rolls (and to its saving-throw sum); a new effect of the kind or of <see cref="Cursed"/> cancels the other.</summary>
    Blessed = 0x07,

    /// <summary>Hampered: the creature has 2 less initiative and 4 worse armor class, its long-range uses of a power are refused and its trap skills are penalised (the skill 5 one excepted); as an attacker it counts as having its target at its mercy.</summary>
    Blind = 0x08,

    /// <summary>Charmed: the creature takes its source's allegiance and gives its own character's back when the effect goes.</summary>
    Charmed = 0x0A,

    /// <summary>One of the four kinds (with 3, 10 and 17) that set a party member's flag bits 5 and 6; every trap skill is penalised under it. Its role beyond that is not shown by the code.</summary>
    Confused = 0x0B,

    /// <summary>-1 to the creature's attack rolls; cancels and is cancelled by <see cref="Blessed"/>.</summary>
    Cursed = 0x0C,

    /// <summary>A wasting condition: each periodic tick damages the creature (by its counter plus 8, over 10) instead of healing it; power 147 moves it from the target to its caster, and rest leaves a derived strength at or below the base alone while it is held.</summary>
    Diseased = 0x0D,

    /// <summary>Lets the party past a trap (the trap check's bypass).</summary>
    DetectTraps = 0x0E,

    /// <summary>Scales the creature's melee damage and its skill 6 by (100 + 10 times the strength of the effect) per cent, its skill 4 by the inverse.</summary>
    Enlarged = 0x10,

    /// <summary>Forbids attacks (both attack bits of the action word) and casting; a new effect of the kind refuses itself while one is held. One of the four kinds (with 3, 10 and 11) that set a party member's flag bits 5 and 6.</summary>
    Afraid = 0x11,

    /// <summary>Reflects one incoming power back at its source (as <see cref="PowerId.ReflectedBack"/>) and goes.</summary>
    CloakOfFear = 0x12,

    /// <summary>Sets the intelligence and wisdom to 3 (the attribute recalculation).</summary>
    Feeblemind = 0x13,

    /// <summary>Reflects a melee attack back; it also halves the damage of the masks covered by bits 2 and 4.</summary>
    FireShield = 0x14,

    /// <summary>With kind 29, makes the creature immune to a power whose condition is <see cref="Slowed"/> or <see cref="Paralyzed"/> (the resistance gate rejects it); a new effect of kind 51 is refused under kind 21.</summary>
    FreeAction = 0x15,

    /// <summary>Hasted: the faster speed class, and +2 to the initiative.</summary>
    Hasted = 0x16,

    /// <summary>Invisible; a melee attack drops it.</summary>
    Invisible = 0x17,

    /// <summary>The second invisibility.</summary>
    InvisToUndead = 0x18,

    /// <summary>Deflects an incoming power with a 75% chance (the effect is then used up and the target queues a cast on itself).</summary>
    MirrorImages = 0x19,

    /// <summary>The same immunity as kind 21 (see <see cref="FreeAction"/>).</summary>
    ProtParalysis = 0x1D,

    /// <summary>The contest effect the cast wrappers look for the owner of.</summary>
    SynapticStatic = 0x1E,

    /// <summary>Halves the creature's resistance percentage.</summary>
    LowResistance = 0x1F,

    /// <summary>Adds 75 to the creature's resistance percentage against the powers of the flags 0x26.</summary>
    MindBar = 0x20,

    /// <summary>The creature cannot attack: each new round clears the attack bit of its action word.</summary>
    CantAttack = 0x21,

    /// <summary>Immobile: the speed class 0, no actions (the turn ends at once); combat's end clears it, and a failed save against the power that heals or curses (108) gives it.</summary>
    Paralyzed = 0x22,

    /// <summary>The revive effect rest clears.</summary>
    Poisoned = 0x23,

    /// <summary>Halves the damage of a mask that is covered by bit 4 alone (with kinds 20, 40 and 41 it widens the covered bits).</summary>
    ProtCold = 0x24,

    /// <summary>Takes all the damage from a mask that has none of the bits 0x287 (-647 as a signed word) set.</summary>
    ProtEnergy = 0x25,

    /// <summary>Halves the damage of a mask covered by bit 2.</summary>
    ProtFire = 0x28,

    /// <summary>Halves the damage of a mask covered by bit 0x80.</summary>
    ProtLightning = 0x29,

    /// <summary>Spreads fear: at the end of its turn the creature's fear effect is spread round it (not ported: the turn-effect link).</summary>
    ProtEvil10 = 0x27,

    /// <summary>Reflects an incoming power (of the flag and reach the gate tests) back at its source.</summary>
    GazeReflection = 0x2B,

    /// <summary>Reflects one incoming power of a group 1 to 3 power with no visual back at its source, then is used up.</summary>
    SpellTurning = 0x2C,

    /// <summary>Slowed: the slower speed class, -2 to the initiative; the opposite of <see cref="Hasted"/>.</summary>
    Slowed = 0x2F,

    /// <summary>Any attack with a damage mask removes it; held, it rejects an attack of the damage kinds 0x38 outright.</summary>
    Stoneskin = 0x30,

    /// <summary>Forbids casting (the same refusal as <see cref="Berserk"/>, without the party flag bits).</summary>
    NoSpellUse = 0x32,

    /// <summary>Forbids movement (the move bit of the action word, the category 6 uses); a new effect of the kind clears the move bit at once. The speed class table gives it the fifth class.</summary>
    Stuck = 0x33,

    /// <summary>Rejects one attack of the damage kinds 0x38, and goes.</summary>
    Ironskin = 0x35,

    /// <summary>Armor class cap: the creature with it has its armor class capped at 4 (an armor class above 4 becomes 4); it also adds 3 to a target's saving-throw sum (not for a category 1 power).</summary>
    SpiritArmor = 0x38,

    /// <summary>Armor class cap of 6 less the effect's strength divided by 4; it also adds 1 to a target's saving-throw sum.</summary>
    Barkskin = 0x39,

    /// <summary>Two better armor class (the adjustment goes down by 2).</summary>
    Displacement = 0x3A,

    /// <summary>Armor class cap of 10 less the effect's strength.</summary>
    FleshArmor = 0x3B,

    /// <summary>Caps the sum of armor class and adjustment at 5 less a third of the effect's strength above 5 (plus the adjustment as it stood).</summary>
    MagicalVestments = 0x3C,

    /// <summary>The creature's first hand weapon rolls at least 1d10.</summary>
    AnimalAffinity = 0x3D,

    /// <summary>The creature's first hand weapon rolls 2d4.</summary>
    BodyWeaponry = 0x3E,

    /// <summary>Raises the strength to at least 24 (the attribute recalculation).</summary>
    StrengthEnhanced = 0x3F,

    /// <summary>
    /// The receiver of the strength-sharing power (157): its auxiliary byte is added to the strength (kinds 0x40 to 0x44 all do, see
    /// <c>AttributeRecalculation</c>). The AI's power book keeps the power up while its source holds the link.
    /// </summary>
    StrengthBorrowed = 0x40,

    /// <summary>The giver's side of the strength-sharing power (157), carrying minus twice the strength given; removing it ends the receiver's <see cref="StrengthBorrowed"/> effect.</summary>
    StrengthLent = 0x41,

    /// <summary>A strength modifier (the auxiliary byte, signed, is added): power 148 gives it.</summary>
    AdrenalinControl = 0x42,

    /// <summary>A strength modifier (the auxiliary byte, signed, is added): powers 23 and 147 give it, with 1d6.</summary>
    Strength = 0x43,

    /// <summary>A strength modifier (the auxiliary byte, signed, is added): powers 3, 172 and 183 give it, with a negative auxiliary.</summary>
    Weakened = 0x44,

    /// <summary>Temporary hit points (the auxiliary byte is how many); each removal renews it one charge less, for 600.</summary>
    ExtraHitpoints = 0x45,

    /// <summary>An effect whose bonus or penalty depends on whether its source has the owner's allegiance (+1 if so, -1 if not): the hit roll, the save and the defence look for it.</summary>
    Prayer = 0x49,
}
