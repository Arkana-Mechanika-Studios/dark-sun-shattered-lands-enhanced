using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Core.World.Combat;

/// <summary>The command of the combat menu's wait and delay (the same numbers the AI's hold link passes).</summary>
public enum HoldCommand
{
    /// <summary>The combat menu's GUARD (its first item): sets the actor's guard flag (<c>CombatState.Waiting</c>) and ends the turn.</summary>
    Guard = 1,

    /// <summary>The combat menu's WAIT (its second item): lowers the initiative so the actor comes up again later in the round, and marks the turn done for now.</summary>
    Wait = 2,
}

/// <summary>Initiative: clearing the tables, rolling a new round, picking the next actor, delaying a turn, and the saved orders.</summary>
// orig: sub_619A2 exe 0x57382, sub_61A34 exe 0x57414 (mechanical asm), sub_61C96 exe 0x57676, sub_637F4 exe 0x591D4, sub_74DCA exe 0x6BA3A,
// sub_74E08 exe 0x6BA78 (matched)
public sealed class TurnOrder(GameWorld world)
{
    private const int GameTimePerRound = 0x3C;
    private const byte AiFlag = 0x20;
    private const int ParticipantMask = 3;
    private const int RangeOfInterest = 24;
    private const int Slots = 48;
    private const int FirstSavedOrder = 5;
    private const int StatusReset = 0x3FF;
    private const int InitiativeBase = 20;
    private const int SlowStatusBit = 2;
    private const int FramePumps = 3;
    private const int DelayCap = 10;

    private CombatState State => world.CombatState;

    private CombatLinks Links => world.Flow.Links;

    /// <summary>Combat start: every table is cleared, the first-round flag set, and every combatant gets an order slot.</summary>
    // orig: sub_619A2 exe 0x57382 matched: memset of 37BD:00D9 (168 bytes) and 3931:01DD (84) to FF, 3931:0231, 37BD:01D5 (84), 37BD:0181 and
    // 37BD:01AB (42 each) to 0, DS:055A = 1, then sub_74EA3(9999)
    public void Clear()
    {
        var state = State;
        Array.Fill(state.Initiative, CombatState.NoInitiative);
        Array.Fill(state.TieBreak, CombatState.NoInitiative);
        Array.Fill(state.PlannedTarget, (short)-1);
        Array.Clear(state.Waiting);
        Array.Clear(state.ActionWords);
        Array.Clear(state.BlowsUsed);
        Array.Clear(state.Swings);
        state.FirstRound = true;
        world.Combat.PromoteAll();
    }

    /// <summary>
    /// A new round: the clocks tick (not on the first), every living combatant that fights rolls initiative and moves, the others get none.
    /// Returns whether combat goes on.
    /// </summary>
    // orig: new_round sub_61A34 exe 0x57414 (mechanical asm). The initiative is rand * 10 / 0x8000 + the reaction bonus (sub_689BF) + the
    // condition modifier (sub_847A1) + 20; the tie-break rand * 200 / 0x8000; the moves the combat record's byte +27 times 10, doubled for
    // speed class 4, halved for 1, zero for 0 and 5. Each combatant it resets then goes through sub_66E47 (the psionic upkeep of the party, PsionicUpkeep)
    // orig: sub_808BF exe 0x7841F (mapped by the gap audit: this reproduces it)
    // orig: nullsub_6 exe 0x7845D (mapped by the gap audit: this reproduces it)
    public bool NewRound()
    {
        var state = State;
        var conditions = world.Flow.Conditions;
        var firstRound = state.FirstRound;
        if (state.FirstRound)
        {
            state.FirstRound = false;
        }
        else
        {
            world.Registers.Time += GameTimePerRound;
            // orig: sub_61A34 exe 0x57414 calls far 2267:0348 (sub_329B8, the timed event dispatch) right after adding 0x3C to the game time: the events now due (effect expiries) run before the round's initiative
            world.Time.Dispatch();
            conditions.ClockTick();
            if (state.RoundClock == 0)
            {
                // orig: sub_808BF calls the empty nullsub_6
            }
        }
        for (var handle = 0; handle < Slots; handle++)
        {
            var (kind, pool) = world.Objects.Entry(handle);
            if (kind != ObjectKind.Combatant)
            {
                continue;
            }
            if (Participates(handle, pool))
            {
                if (EquipsBeforeFirstRound(handle, firstRound, world.Fixed))
                {
                    world.CombatAi.EquipBeforeFirstRound(handle);
                }
                Links.Visibility(handle);
                var roll = (int)((long)state.Random.Next() * 10 / BorlandRandom.Range);
                state.Initiative[pool] = (short)(roll + CombatStats.DexterityReaction(world.Objects, handle) + conditions.InitiativeModifier(handle) + InitiativeBase);
                state.TieBreak[pool] = (short)((long)state.Random.Next() * 200 / BorlandRandom.Range);
                state.SetMoves(pool, (short)((sbyte)state.Field(pool, CombatRecords.Movement) * 10));
                switch (conditions.SpeedClass(handle))
                {
                    case 4:
                        state.SetMoves(pool, (short)(state.Moves(pool) * 2));
                        break;
                    case 1:
                        state.SetMoves(pool, (short)(state.Moves(pool) / 2));
                        break;
                    case 0 or 5:
                        state.SetMoves(pool, 0);
                        break;
                }
            }
            else
            {
                state.Initiative[pool] = CombatState.NoInitiative;
                state.SetMoves(pool, 0);
            }
            state.TargetFound[pool] = 0xFF;
            state.FirstAttackDirection[pool] = 0xFF;
            state.ActionWords[pool] = StatusReset;
            state.BlowsUsed[pool] = 0;
            state.Swings[pool] = 0;
            state.Acted[pool] = 0;
            world.CombatAi.Upkeep.Run(handle);
            if (HasEffect(handle, (byte)EffectKind.CantAttack))
            {
                state.ActionWords[pool] &= unchecked((ushort)~SlowStatusBit);
            }
        }
        state.CycleCursor = CombatState.NoActor;
        return world.Combat.CanStart();
    }

    /// <summary>Whether a combatant's weapons and armour are put in their places before the fight's first round.</summary>
    // C: the original has no such step: a creature's items go to their places only in the support pass of its own turn (CombatAi.SupportPowers, sub_64EB4,
    // which runs once the turn has a target)
    // BUG: so a creature of the game whose weapons and armour are carried in its pack defends without its armour, at its base armour class (10 for most),
    // until its first turn with a target; the party members (handles 0 to 4) wear what the player put on them
    internal static bool EquipsBeforeFirstRound(int handle, bool firstRound, bool fixedMode) =>
        // FIX(npc-gear-unworn-until-action): in the first round every creature other than the party makes that pass before anyone acts
        fixedMode && firstRound && handle >= PartyRoster.FirstOtherHandle;

    // orig: the three tests of sub_61A34: status 1 (alive), a party-allegiance creature within 24 tiles for handles from 5 (sub_612E0 with
    // mask 1, no sight test), and allegiance bits 1 or 2
    private bool Participates(int handle, int pool)
    {
        var state = State;
        if (state.Field(pool, CombatRecords.Status) != 1)
        {
            return false;
        }
        // the four members and the extra member (handles 0 to 4) always take part: sub_61A34 compares the handle with 5, not with the party size
        if (handle >= PartyRoster.FirstOtherHandle)
        {
            var (x, y) = world.Actors.CachedPosition(handle);
            if (world.Combat.Nearby(x >> 4, y >> 4, CombatRecords.PartyAllegiance, RangeOfInterest, false).Count <= 0)
            {
                return false;
            }
        }
        return ((sbyte)state.Field(pool, CombatRecords.Allegiance) & ParticipantMask) != 0;
    }

    private bool HasEffect(int handle, byte kind)
    {
        var effects = world.Effects;
        if (effects is null)
        {
            return false;
        }
        var index = effects.Table.FindKind((short)handle, kind);
        return effects.Table.Owner(index) == handle && index < effects.Table.Count;
    }

    /// <summary>
    /// The combatant with the highest initiative (ties by the tie-break roll) whose turn is ready, prepared for it; NoActor when none or when
    /// combat is over. <paramref name="pool"/> is the pool index of the last one picked.
    /// </summary>
    // orig: pick_next_actor sub_61C96 exe 0x57676 matched. C: the AI flag test indexes the combat records by the handle, not the pool index;
    // a picked actor with a zero action permission word is retried after sub_839AD refreshed it; its order and path are cleared, action permission bit 0x10 and the
    // wait flag cleared; a player actor waits three frames; sub_8064B runs unless the turn-done bit is set
    public int PickNext(ref int pool)
    {
        var state = State;
        while (true)
        {
            var picked = CombatState.NoActor;
            var best = 0;
            var bestTie = 0;
            if (world.Combat.CanStart())
            {
                for (var handle = 0; handle < Slots; handle++)
                {
                    var (kind, index) = world.Objects.Entry(handle);
                    if (kind != ObjectKind.Combatant)
                    {
                        continue;
                    }
                    if (state.Initiative[index] > best || (state.Initiative[index] == best && state.TieBreak[index] > bestTie))
                    {
                        picked = handle;
                        best = state.Initiative[index];
                        bestTie = state.TieBreak[index];
                        pool = index;
                    }
                }
            }
            if (picked != CombatState.NoActor)
            {
                Links.RefreshStatus(picked);
                if (state.ActionWords[pool] == 0)
                {
                    continue;
                }
                world.Orders.SetKind(picked, 0);
                world.Paths.SetDirection(picked, PathTable.NoDirection);
                state.ActionWords[pool] &= unchecked((ushort)~CombatState.TurnDone);
                state.Waiting[pool] = 0;
            }
            if (picked == CombatState.NoActor)
            {
                return picked;
            }
            if ((HandleIndexedFlags(picked) & AiFlag) == 0)
            {
                for (var pump = 0; pump < FramePumps; pump++)
                {
                    world.CombatHost.Pump();
                }
            }
            if ((state.Actions(picked) & CombatState.TurnDone) != 0)
            {
                return picked;
            }
            world.Flow.Conditions.StartOfTurn(picked);
            if (world.Objects.Entry(picked).Kind == ObjectKind.None || state.Initiative[pool] == CombatState.NoInitiative)
            {
                continue;
            }
            return picked;
        }
    }

    // C: sub_61C96 reads the flag byte of combat record number <handle> (not its pool index); past the pool it reads nothing
    private byte HandleIndexedFlags(int handle)
    {
        var pool = world.Objects.Pool(ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
        return (handle + 1) * stride <= pool.Length ? pool[handle * stride + CombatRecords.Flags] : (byte)0;
    }

    /// <summary>The combat menu's GUARD (1) and WAIT (2) commands.</summary>
    // orig: sub_637F4 exe 0x591D4 matched (called by the combat menu sub_2871F with 1 for GUARD and 2 for WAIT): 1 sets the guard flag and ends the turn; 2 caps the initiative at 10 or lowers it by one (above 1)
    // and sets action permission bit 0x10 (the turn is done for now)
    public void Delay(int handle, int command)
    {
        var state = State;
        var pool = state.PoolIndex(handle);
        switch ((HoldCommand)command)
        {
            case HoldCommand.Guard:
                state.Waiting[pool] = 1;
                state.GrantActions(handle, 0);
                break;
            case HoldCommand.Wait:
                if (state.Initiative[pool] > DelayCap)
                {
                    state.Initiative[pool] = DelayCap;
                }
                else if (state.Initiative[pool] > 1)
                {
                    state.Initiative[pool]--;
                }
                state.GrantActions(handle, CombatState.TurnDone);
                break;
        }
    }

    /// <summary>The orders of the non-party slots and the selected member are saved at combat start.</summary>
    // orig: sub_74DCA exe 0x6BA3A matched: six bytes of the order record of slots 5..47 to DS:4C4E + 6 * slot, name 0x25 to DS:4C4C
    public void SaveOrders()
    {
        for (var slot = FirstSavedOrder; slot < Slots; slot++)
        {
            world.Orders.Mirror(slot);
        }
        State.SavedSelected = world.Registers.SelectedActor;
    }

    /// <summary>The saved orders are put back at combat end (a dead actor's saved kind is -1: it keeps its current order).</summary>
    // orig: sub_74E08 exe 0x6BA78 matched, then sub_2D275(DS:4C4C, name 0x25)
    public void RestoreOrders()
    {
        for (var slot = FirstSavedOrder; slot < Slots; slot++)
        {
            if (world.Orders.HeaderKind(slot) >= 0)
            {
                world.Orders.Restore(slot);
            }
        }
        world.Resolver.RewriteOrderTargets(State.SavedSelected, world.Registers.SelectedActor);
    }
}
