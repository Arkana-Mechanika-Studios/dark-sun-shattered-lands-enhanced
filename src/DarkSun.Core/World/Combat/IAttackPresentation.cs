namespace DarkSun.Core.World.Combat;

/// <summary>The attack as the player sees it: the attacker's swing or shot, and the missile that flies.</summary>
// orig: sub_89730 exe 0x81C90 (mechanical asm, overlay 192) and its animation helpers; the attack sound is played by the resolver
public interface IAttackPresentation
{
    /// <summary>An attacker swings at (distance 1) or shoots at a target; <paramref name="itemId"/> is the negated id of the weapon, 0 for none.</summary>
    void Swing(int attacker, int target, int direction, int distance, int itemId);
}

/// <summary>Shows nothing.</summary>
// DIVERGENCE: the default; the swing animation and the missile of a ranged attack are the host's
public sealed class NullAttackPresentation : IAttackPresentation
{
    public static NullAttackPresentation Instance { get; } = new();

    public void Swing(int attacker, int target, int direction, int distance, int itemId)
    {
    }
}
