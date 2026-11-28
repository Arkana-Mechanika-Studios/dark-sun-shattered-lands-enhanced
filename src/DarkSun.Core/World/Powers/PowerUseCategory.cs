namespace DarkSun.Core.World.Powers;

/// <summary>The categories of use <see cref="PowerEngine.MayUse"/> tells apart, by the conditions that forbid them.</summary>
// orig: the jump table of sub_83081 at exe 0x7AD7C (UNCERTAIN: the names come from the conditions each case tests; the original's callers pass the numbers)
public enum PowerUseCategory : short
{
    /// <summary>A hand-to-hand attack: forbidden while attacks are (<see cref="EffectKind.CantAttack"/>, <see cref="EffectKind.Afraid"/>).</summary>
    Attack = 0,

    /// <summary>Tested like <see cref="Attack"/>.</summary>
    AttackToo = 1,

    /// <summary>A ranged attack: as <see cref="Attack"/>, and forbidden while <see cref="EffectKind.Blind"/>.</summary>
    RangedAttack = 2,

    /// <summary>Never allowed.</summary>
    Never = 3,

    /// <summary>Casting a spell: forbidden while casting is, or the mind is fixed at three.</summary>
    Casting = 4,

    /// <summary>Using a given power: forbidden with no power, for a long-range one while hampered, for a melee one while attacks are forbidden, and for three region-limited ones outside the listed regions.</summary>
    Power = 5,

    /// <summary>Moving: forbidden while <see cref="EffectKind.Stuck"/> holds.</summary>
    Movement = 6,
}
