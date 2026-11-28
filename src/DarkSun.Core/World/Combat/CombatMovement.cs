using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Combat;

/// <summary>The combat movement of the actors: the step along the route, its arrival test, the animation hook and the party placement.</summary>
public sealed class CombatMovement
{
    /// <summary>Attack on arrival: (attacker, target, distance).</summary>
    // orig: sub_28BF2 exe 0x1DFF2 (AttackResolver.Attack)
    public Action<int, int, int> Attack { get; set; }

    public CombatMovement(GameWorld world)
    {
        Attack = (attacker, target, distance) => world.Attacks.Attack(attacker, target, distance);
        Arrival = new CombatArrival(world, (attacker, target, distance) => Attack(attacker, target, distance));
        Walker = new CombatWalk(world, Arrival);
        Step = new CombatAnimationStep(world);
        Permissions = new ActionPermissions(world);
        Start = new CombatStart(world);
    }

    public CombatArrival Arrival { get; }

    public CombatWalk Walker { get; }

    /// <summary>The combat movement of an animation command (sub_2FE55).</summary>
    public CombatAnimationStep Step { get; }

    /// <summary>The status-bit refresh (sub_839AD).</summary>
    public ActionPermissions Permissions { get; }

    /// <summary>The party placement at combat start and end (sub_28979, sub_28B52).</summary>
    public CombatStart Start { get; }

    /// <summary>The combat step of the actor whose turn it is (sub_26BB6); returns the direction it began a step in, or 8.</summary>
    public int Walk(int actor) => Walker.Walk(actor);

    /// <summary>Spends the movement points of a step (sub_63726).</summary>
    public int SpendMoves(int handle, int direction) => Walker.SpendMoves(handle, direction);
}
