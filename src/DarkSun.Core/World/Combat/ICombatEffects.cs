namespace DarkSun.Core.World.Combat;

/// <summary>A hit or spell landing on a target: the arguments of the effect engine's entry.</summary>
/// <param name="Target">the creature hit</param>
/// <param name="Attacker">the creature hitting</param>
/// <param name="Power">the power used, -1 for a weapon</param>
/// <param name="Flags">the weapon template's word with the magic bits 0x1000 / 0x2000 / 0x8000 for +1 / +2 / +3, or 0x0202 for a reflected blow</param>
/// <param name="DoubledDamage">twice the damage rolled</param>
/// <param name="Ranged">whether the attack came from a distance</param>
/// <param name="FlankBits">4 when the attack flanked the target</param>
/// <param name="Distance">the attack's distance in tiles</param>
/// <param name="Swing">the blow's number in the attack</param>
/// <param name="AttackerLevel">the attacker's first class level</param>
/// <param name="AttackerAllegiance">the attacker's allegiance byte</param>
public readonly record struct HitInfo(int Target, int Attacker, int Power, int Flags, int DoubledDamage, bool Ranged, int FlankBits,
    int Distance, int Swing, int AttackerLevel, int AttackerAllegiance);

/// <summary>A power cast: the twelve words of the dispatcher sub_7F9F5.</summary>
/// <param name="Source">the caster</param>
/// <param name="Target">the target actor, -1 for an area or list from the coordinates</param>
/// <param name="Descriptor">the descriptor index (0..195; 138..171 are the psionic powers 0..33)</param>
/// <param name="Level">the level byte (6 for a weapon's special power)</param>
/// <param name="Counter">the far repeat counter; null for a far null pointer</param>
/// <param name="Auxiliary">nonzero selects the direct cast</param>
/// <param name="Display">zero takes the original's branch without presentation</param>
// orig: the maintainers' notes (not published)
public readonly record struct CastRequest(int Source, int Target, int Descriptor, byte Level, int X1, int Y1, int X2, int Y2,
    DarkSun.Core.World.Powers.RepeatCounter? Counter, int Auxiliary, int Display);

/// <summary>
/// The hit and spell effect engine behind combat. The first implementation (<see cref="Powers.PowerEffects"/>) is the power engine and does what sub_62BBA
/// does with a hit's damage; the engine itself (overlays 179 and 183) is a later step.
/// </summary>
// orig: sub_80F98 exe 0x78BA8 (apply a hit; engine sub_81009 exe 0x78C19), sub_7F9F5 exe 0x772A5 (cast a power), sub_7EF53 exe 0x76803 (count an
// effect down / remove it), sub_8400D exe 0x7BC1D (heal), sub_7EEDC exe 0x7678C (an effect's strength), the power table kind of sub_846A1
public interface ICombatEffects
{
    /// <summary>Applies a hit's damage and effects to its target; <paramref name="damage"/> is the damage and may be changed. True when something happened.</summary>
    bool ApplyHit(in HitInfo hit, ref int damage);

    /// <summary>Casts a power; true when the dispatcher returns nonzero (another application of the power remains).</summary>
    bool CastPower(in CastRequest request);

    /// <summary>Counts an effect of a kind down on an actor and removes it when its count ends.</summary>
    void RemoveEffect(int actor, int kind);

    /// <summary>Heals an actor, up to its maximum hit points.</summary>
    void Heal(int actor, int amount);

    /// <summary>The summed strength (caster level) of the effects of a kind on an actor.</summary>
    int EffectStrength(int actor, int kind);

    /// <summary>The kind (low two bits of the power table's kind byte) of a power: 0 and 2 are melee kinds.</summary>
    int PowerKind(int power);
}
