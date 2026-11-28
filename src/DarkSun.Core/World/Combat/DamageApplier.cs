using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>Damage to a combatant or an object: hit points, the unconscious and dead statuses, the recorded story status, the experience and the death queue.</summary>
// orig: apply_damage sub_62BBA exe 0x5859A (mechanical asm; also used by rest, poison and trap code); tests: AttackTests
public sealed class DamageApplier(GameWorld world)
{
    /// <summary>The status of a creature that is unconscious (hit points at 0, not dead).</summary>
    public const int Unconscious = (int)CombatStatus.OutCold;

    /// <summary>The status of a creature killed outright.</summary>
    // UNCERTAIN: the names of statuses 5 and 8 (damage of at least hit points + 10, below and from 10000)
    public const int Dead = (int)CombatStatus.Dead;

    /// <summary>The status of a creature destroyed by a huge blow.</summary>
    public const int Destroyed = (int)CombatStatus.Gone;

    private const int HugeDamage = 10000;
    private const int KillMargin = 10;
    private const int FirstStoryId = 1;
    private const int LastStoryId = 0x33;

    /// <summary>
    /// Applies damage to an actor and returns whether something was killed. A combatant loses hit points; damage of its hit points plus 10
    /// or more kills it (status 5, or 8 from 10000), damage of at least its hit points leaves it unconscious (status 3, the result stays
    /// false); either way hit points go to 0, the template's story status is updated, the combatant is marked as having acted, and a
    /// status other than 1 ends its turn. A status above 2 awards the experience, drops the plans that named the actor and the saved order,
    /// and queues the death. An item is destroyed (queued) when the damage exceeds its template's hit points.
    /// </summary>
    // orig: sub_62BBA exe 0x5859A (mechanical asm)
    // C: nothing happens for damage of 0 or less; the compares are signed 16-bit (hit points + 10 wraps)
    public bool Apply(int actor, int amount)
    {
        var objects = world.Objects;
        var state = world.CombatState;
        var (kind, index) = objects.Entry(actor);
        var result = false;
        if (kind == ObjectKind.None || (short)amount <= 0)
        {
            return false;
        }
        var records = world.CombatRecords;
        if (kind == ObjectKind.Item)
        {
            var type = CombatRecords.Word(records.Item(index), CombatRecords.ItemType);
            if (CombatRecords.Word(records.Template(type), CombatRecords.TypeHitPoints) < (short)amount)
            {
                world.Attacks.Queue(actor);
                result = true;
            }
            return result;
        }
        if (kind != ObjectKind.Combatant)
        {
            return result;
        }
        var record = records.Combatant(index);
        var hitPoints = CombatRecords.Word(record, CombatRecords.HitPoints);
        if ((short)(hitPoints + KillMargin) <= (short)amount)
        {
            record[CombatRecords.Status] = (byte)((short)amount >= HugeDamage ? Destroyed : Dead);
            CombatRecords.SetWord(record, CombatRecords.HitPoints, 0);
            result = true;
        }
        else if ((short)amount >= hitPoints)
        {
            record[CombatRecords.Status] = Unconscious;
            CombatRecords.SetWord(record, CombatRecords.HitPoints, 0);
        }
        else
        {
            CombatRecords.SetWord(record, CombatRecords.HitPoints, hitPoints - (short)amount);
        }
        var template = Math.Abs((int)CombatRecords.Word(record, CombatRecords.ExternalId));
        if (template > 0 && template < LastStoryId)
        {
            world.Statuses.Set(template, record[CombatRecords.Status]);
        }
        if (record[CombatRecords.Status] != (byte)CombatStatus.Okay)
        {
            state.GrantActions(actor, 0);
            if ((sbyte)record[CombatRecords.Status] > (sbyte)CombatStatus.Stunned)
            {
                world.Attacks.AwardDeathExperience(index);
                for (var slot = 0; slot < CombatState.Pool; slot++)
                {
                    if (state.PlannedTarget[slot] == actor)
                    {
                        state.PlannedTarget[slot] = -1;
                    }
                }
                if ((ushort)actor < OrderTable.Slots)
                {
                    world.Orders.SetHeaderKind(actor, -1);
                }
                world.Attacks.Queue(actor);
            }
        }
        state.Acted[index] = 1;
        return result;
    }
}
