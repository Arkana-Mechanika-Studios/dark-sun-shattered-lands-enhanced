using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Combat;

/// <summary>The per-actor status-bit refresh of a combatant that begins or ends a step in combat.</summary>
// orig: sub_839AD exe 0x7B5BD (matched C, ovl_183) with sub_80560 exe 0x780C0 (the round clock byte 3C80:0000)
public sealed class ActionPermissions(GameWorld world)
{
    /// <summary>Clears the action permission bits the actor's conditions forbid, or ends its turn.</summary>
    public void Refresh(int handle)
    {
        if ((ushort)handle >= ActorTable.Capacity || world.Objects.Entry(handle).Kind != ObjectKind.Combatant)
        {
            return;
        }
        var state = world.CombatState;
        var pool = world.Objects.Entry(handle).Index;
        var conditions = (world.Effects ?? throw new ScriptUnsupportedException("The actors' effects are not held by this world.")).Conditions((short)handle);
        // orig: bit 4 of condition byte 4, or bit 0x80 of byte 5 on an odd round clock, ends the turn (sub_63876(handle, 0))
        if (ActorConditions.Test(conditions, EffectKind.Paralyzed) || (ActorConditions.Test(conditions, EffectKind.Slowed) && (state.RoundClock & 1) != 0))
        {
            state.GrantActions(handle, 0);
            return;
        }
        var status = state.ActionWords[pool];
        if (ActorConditions.Test(conditions, EffectKind.CantAttack) || ActorConditions.Test(conditions, EffectKind.Afraid))
        {
            status &= unchecked((ushort)~0x22);
        }
        if (ActorConditions.Test(conditions, EffectKind.NoSpellUse) || ActorConditions.Test(conditions, EffectKind.Afraid) || ActorConditions.Test(conditions, EffectKind.Berserk))
        {
            status &= unchecked((ushort)~4);
        }
        if (ActorConditions.Test(conditions, EffectKind.Stuck) || ActorConditions.Test(conditions, EffectKind.Paralyzed))
        {
            status &= unchecked((ushort)~1);
        }
        state.ActionWords[pool] = status;
    }
}
