using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World.Time;

/// <summary>
/// The periodic self application: an actor takes a power's damage roll and effects from itself (a recurring effect such as a poison tick).
/// </summary>
// orig: sub_7E8C5 exe 0x76175 (sub_7E950 exe 0x76200 only calls it with the same four words)
public static class PeriodicSelfApplication
{
    // orig: the call's constants: word 7 is 0, word 8 is 0, word 9 (the distance) is 8, word 10 is 0x63 (99, as for a direct cast)
    private const short Distance = 8;
    private const byte DirectCastMarker = 0x63;

    /// <summary>Rolls the descriptor's damage at a level and applies the power to the actor as source and target.</summary>
    /// <param name="target">the actor, which is also the source</param>
    /// <param name="descriptor">the descriptor index</param>
    /// <param name="level">the level</param>
    /// <param name="sourceAllegiance">the source's combat allegiance passed on</param>
    // orig: sub_7E8C5 exe 0x76175: the roll sub_7F4F2(descriptor, level, &aux) with aux starting at 0, then the per-target wrapper sub_80F98
    // (target, target, descriptor, descriptor word +26, &damage, aux, 0, dword 0x80000, 99, level, allegiance), then sub_62DC1 (the death
    // queue's drain) unless the target's combat status (+28) is 1
    public static void Apply(GameWorld world, short target, short descriptor, byte level, byte sourceAllegiance)
    {
        ArgumentNullException.ThrowIfNull(world);
        var damage = world.Powers.RollDamage(descriptor, level, out var auxiliary);
        var mask = world.Powers.Descriptor(descriptor).DamageMask;
        var hit = new PowerHit(target, target, descriptor, mask, auxiliary, 0, 0, Distance, DirectCastMarker, level, sourceAllegiance);
        world.Powers.ApplyToTarget(hit, ref damage);
        if (world.CombatRecords.CombatantOf(target)[CombatRecords.Status] != (byte)Combat.CombatStatus.Okay)
        {
            world.Deaths.Flush();
        }
    }
}
