namespace DarkSun.Core.World.Powers;

/// <summary>
/// The power (descriptor) numbers the engine's dispatch acts on by number. The names say what the dispatch does for the power, not what the
/// game calls it; a power with no member here has no branch of its own in the dispatch. Where several numbers share one effect the name
/// carries the number.
/// </summary>
// orig: the descriptor numbers of the dispatch's tables
public enum PowerId : short
{
    /// <summary>Secondary table: strength modifier -1 (an unsaved target), recalculate the target.</summary>
    StrengthPenalty3 = 3,

    /// <summary>Removes the target's invisibility.</summary>
    RemoveInvisibility = 16,

    /// <summary>Removes the target's slowed effect, and its immobilised effect unless it has the revive effect.</summary>
    FreeMovement20 = 20,

    /// <summary>Strength modifier of 1d6 (effect 0x43) on the target.</summary>
    StrengthBonus23 = 23,

    /// <summary>Removes each effect the target has (but the exempt ones) by a roll against the caster's level.</summary>
    DispelByChance26 = 26,

    /// <summary>Halves a slowed target's moves, doubles (to a cap) a hasted one's.</summary>
    ChangeMovement29 = 29,

    /// <summary>As 29.</summary>
    ChangeMovement37 = 37,

    /// <summary>Level/2 d6 of damage to the target and temporary hit points to the source.</summary>
    SiphonLevelDice = 39,

    /// <summary>Kills a target of race 14 on a roll.</summary>
    SlayRace14At60 = 60,

    /// <summary>Secondary table: recalculates the target's attributes only.</summary>
    RecalculateTarget62 = 62,

    /// <summary>Heals 1d8.</summary>
    HealD8 = 71,

    /// <summary>The power a reflecting target (effect 18) casts back at the source, at level 6.</summary>
    ReflectedBack = 78,

    /// <summary>Gives the source a temporary item (condition 72).</summary>
    GrantItem79 = 79,

    /// <summary>Gives the target 1d8 temporary hit points.</summary>
    TemporaryHitPointsD8 = 80,

    /// <summary>Gives the source a temporary item (condition 70).</summary>
    GrantItem85 = 85,

    /// <summary>Gives the source a temporary item (condition 71).</summary>
    GrantItem89 = 89,

    /// <summary>As 26.</summary>
    DispelByChance98 = 98,

    /// <summary>Raises the target's strength to its character's base value.</summary>
    RaiseStrengthToBase = 103,

    /// <summary>As 20.</summary>
    FreeMovement105 = 105,

    /// <summary>As 60.</summary>
    SlayRace14At107 = 107,

    /// <summary>Heals an ally by 2d6; an enemy who fails the save is immobilised.</summary>
    HealOrCurse = 108,

    /// <summary>Heals 2d8+1.</summary>
    Heal2D8Plus1 = 112,

    /// <summary>As 20.</summary>
    FreeMovement117 = 117,

    /// <summary>Heals 3d8+3.</summary>
    Heal3D8Plus3 = 127,

    /// <summary>Gives the target effect 50 for 60.</summary>
    Effect50For60 = 132,

    /// <summary>Raises a dead target to 1 hit point, or disintegrates it.</summary>
    RaiseDead = 135,

    /// <summary>Secondary table: 1000 damage to an unsaved target.</summary>
    Damage1000 = 136,

    /// <summary>Queues power 195, then wears out an item of the target.</summary>
    QueueFollowUpAndWearItem = 138,

    /// <summary>Secondary table: 10000 damage to an unsaved target.</summary>
    Damage10000 = 139,

    /// <summary>As 39 with 1d6.</summary>
    SiphonD6 = 146,

    /// <summary>Moves effect 13 from the target to the source, then as 23.</summary>
    TakeCondition13AndStrengthBonus = 147,

    /// <summary>Strength modifier of 1d6 (effect 0x42) on the target.</summary>
    StrengthBonus148 = 148,

    /// <summary>Heals 2.</summary>
    HealTwo = 151,

    /// <summary>Recalculates the target's attributes only.</summary>
    RecalculateTarget153 = 153,

    /// <summary>Moves hit points from the source to the target.</summary>
    DrainToHeal = 156,

    /// <summary>Gives the target strength taken from the source.</summary>
    ShareStrength = 157,

    /// <summary>Takes an unsaved target down to 20% of its base hit points.</summary>
    HalveToTwentyPercent = 169,

    /// <summary>Strength modifier -1 on the target.</summary>
    StrengthPenalty172 = 172,

    /// <summary>Removes a piece of the target's armour on a roll.</summary>
    CorrodeArmor178 = 178,

    /// <summary>Secondary table: strength modifier -5 (an unsaved target).</summary>
    StrengthPenalty183 = 183,

    /// <summary>As 178.</summary>
    CorrodeArmor186 = 186,

    /// <summary>Removes a weapon of the target on a roll.</summary>
    CorrodeWeapon = 187,

    /// <summary>A race-9, level-adjusted roll that kills.</summary>
    DeathCheck = 190,

    /// <summary>Removes the effects in a fixed list from the target.</summary>
    RemoveListedConditions = 194,

    /// <summary>The power 138 queues.</summary>
    FollowUpOf138 = 195,
}
