using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// What an actor's conditions do to its turns: the speed class and the initiative modifier, the AI mode override, the checks at the
/// start and end of a turn, the periodic tick, the round clocks and the sweep after combat.
/// </summary>
// orig: sub_8465C exe 0x7C26C, sub_847A1 exe 0x7C3B1 (matched), sub_8056E exe 0x780CE, sub_8064B exe 0x781AB (mechanical asm),
// sub_806C3 exe 0x78223, sub_8084E exe 0x783AE, sub_808D4 exe 0x78434, sub_808BF exe 0x7841F, sub_808FE, sub_80560 exe 0x780C0,
// sub_80E74 exe 0x789D4, sub_68969 exe 0x5EA09 (matched)
public sealed class TurnConditions(GameWorld world)
{
    private const int StatusPrepared = 0x100;
    private const int FirstCombatant = 0;
    private const int CharacterTemporaryAlly = CombatRecords.CharacterAllegiance;
    private const int MinuteLimit = 0x3C;
    private const int RoundLimit = 10;

    private CombatLinks Links => world.Flow.Links;

    /// <summary>The ten condition bytes of an actor; none for a world that holds no effects.</summary>
    public ActorConditions Conditions(int handle) => world.ConditionsOf(handle);

    /// <summary>The speed class: 0 immobile, 5, 1 slowed, 4 hasted, else 2 (it doubles, halves or zeroes the moves).</summary>
    // orig: sub_8465C exe 0x7C26C matched (CombatStats)
    public int SpeedClass(int handle) => CombatStats.SpeedClass(world, handle);

    /// <summary>The initiative modifier of the conditions: -2 slowed, +2 hasted, -2 for the third.</summary>
    // orig: sub_847A1 exe 0x7C3B1 matched (CombatStats)
    public int InitiativeModifier(int handle) => CombatStats.InitiativeModifier(world, handle);

    /// <summary>How many of the four party catalog entries are occupied.</summary>
    // orig: sub_68969 exe 0x5EA09 matched (CombatStats)
    public int PartySize() => CombatStats.PartySize(world.Objects);

    /// <summary>
    /// The AI mode of an actor for this turn: 1 when its second condition byte has bit 2; a confusion style condition rolls a new side
    /// (written to the allegiance) and returns 7, or a roll of a d10 picks 1, 0 or the stored mode; else the stored mode.
    /// </summary>
    // orig: ai_mode sub_8056E exe 0x780CE (mechanical asm): clears action permission bit 0x100; the rolls are sub_6E311(1, 10) and (1, 2)
    // UNCERTAIN: what the codes mean (confusion / charm overrides)
    public int AiMode(int handle)
    {
        var state = world.CombatState;
        var pool = state.PoolIndex(handle);
        state.ActionWords[pool] &= unchecked((ushort)~StatusPrepared);
        var conditions = Conditions(handle);
        if (ActorConditions.Test(conditions, EffectKind.Afraid))
        {
            return 1;
        }
        if (!ActorConditions.Test(conditions, EffectKind.Berserk))
        {
            if (!ActorConditions.Test(conditions, EffectKind.Confused))
            {
                return state.Field(pool, CombatRecords.Behaviour);
            }
            var roll = state.Roll(1, 10);
            if (roll == 1)
            {
                return 1;
            }
            if (roll is >= 2 and <= 6)
            {
                return 0;
            }
            if (roll > 9)
            {
                return state.Field(pool, CombatRecords.Behaviour);
            }
        }
        state.SetField(pool, CombatRecords.Allegiance, (byte)state.Roll(1, 2));
        state.PlannedTarget[pool] = -1;
        return 7;
    }

    /// <summary>The start of an actor's turn: awareness, a condition that hurts at the start, the clock tick, the death flush.</summary>
    // orig: start_of_turn_check sub_8064B exe 0x781AB (mechanical asm): sub_7E49E(actor, 1); condition byte 0 bit 2 applies sub_80F98
    // with 2d4 (the effects engine: Links.TurnEffect); with the round clock at 0 the empty sub_80847; then sub_62DC1
    // orig: sub_80847 exe 0x783A7 (mapped by the gap audit: this reproduces it)
    public void StartOfTurn(int handle)
    {
        var conditions = Conditions(handle);
        Links.Awareness(handle);
        if (ActorConditions.Test(conditions, EffectKind.Acid))
        {
            Links.PoisonTick(handle, world.CombatState.Roll(2, 4));
        }
        Links.FlushDeaths();
    }

    /// <summary>The end of an actor's turn: regeneration style rolls, effect removals and, once the round clock has run, the periodic tick.</summary>
    // orig: end_of_turn_ticks sub_806C3 exe 0x78223 (matched): the skill-0x11 roll heals 3; byte 4 bit 8 removes effect 0x23 (the damage
    // of 1000 after it cannot run, the condition copy is not refreshed: DORMANT); byte 0 bit 2 removes effect 1; byte 4 bit 0x80 spreads
    // the fear effect round the actor (the area collector sub_640AC and sub_7ECF8: Links.TurnEffect, not ported)
    public void EndOfTurn(int handle)
    {
        var conditions = Conditions(handle);
        if (Links.SkillRoll(handle, 0x11))
        {
            Links.Heal(handle, 3);
        }
        if (ActorConditions.Test(conditions, EffectKind.Poisoned))
        {
            RemoveOnce(handle, (byte)EffectKind.Poisoned);
        }
        if (ActorConditions.Test(conditions, EffectKind.Acid))
        {
            RemoveOnce(handle, (byte)EffectKind.Acid);
        }
        if (ActorConditions.Test(conditions, EffectKind.ProtEvil10))
        {
            Links.TurnEffect(handle, -1);
        }
        if (world.CombatState.RoundClock >= RoundLimit)
        {
            PeriodicTick(handle, conditions);
        }
    }

    /// <summary>One periodic tick of an actor: a countdown, then damage over time or a slow heal.</summary>
    // orig: sub_8084E exe 0x783AE (matched): the character's counter at +8 against the combat record's HP word; the wasting condition
    // damages (counter + 8) / 10, else the heal period is 26 - (the combat record's byte +36) in minutes
    internal void PeriodicTick(int handle, ActorConditions conditions)
    {
        var state = world.CombatState;
        var pool = state.PoolIndex(handle);
        var character = state.Word(pool, CombatRecords.CharacterIndex);
        var characters = world.Objects.Pool(ObjectKind.Character)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Character);
        var charOffset = character * stride + 8;
        var counter = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(characters.AsSpan(charOffset));
        if (counter < state.Word(pool, 0))
        {
            state.SetWord(pool, 0, (short)(state.Word(pool, 0) - 1));
        }
        if (ActorConditions.Test(conditions, EffectKind.Diseased))
        {
            Links.Damage(handle, (state.Word(pool, 0) + 8) / 10);
            return;
        }
        var period = 0x1A - (sbyte)state.Field(pool, 36);
        if (period > 6)
        {
            return;
        }
        if (period > 0 && state.MinuteClock % period != 0)
        {
            return;
        }
        Links.Heal(handle, 1);
    }

    /// <summary>The round clock: counts to 10, then resets and ticks the minute counter.</summary>
    // orig: sub_808D4 exe 0x78434 and sub_808FE: the minute counter counts to 0x3C then resets
    // orig: sub_808FE exe 0x7845E (mapped by the gap audit: this reproduces it)
    public void ClockTick()
    {
        var state = world.CombatState;
        if (state.RoundClock >= RoundLimit)
        {
            state.RoundClock = 0;
            if (state.MinuteClock >= MinuteLimit)
            {
                state.MinuteClock = 0;
                return;
            }
            state.MinuteClock++;
            return;
        }
        state.RoundClock++;
    }

    /// <summary>
    /// After combat, over every handle: party members lose the effects 0x0A and 0x33; the extra member is removed with a message; a
    /// temporary ally of allegiance 1 is removed; others with condition byte 1 bit 4 lose effect 0x0A.
    /// </summary>
    // orig: sub_80E74 exe 0x789D4 (matched). C: the extra member branch tests handle 4 and the catalog kind a second time; the message
    // is the text at DS:1E5B (sub_5FCAE)
    // UNCERTAIN: the exact removal flags (sub_2E839(handle, 1, 0)) follow the matched C
    public void SweepAfterCombat()
    {
        var state = world.CombatState;
        for (var handle = FirstCombatant; handle < ObjectStore.ActorHandles; handle++)
        {
            var (kind, pool) = world.Objects.Entry(handle);
            if (kind != ObjectKind.Combatant)
            {
                continue;
            }
            var conditions = Conditions(handle);
            if (handle < PartyRoster.Size)
            {
                world.Effects?.RemoveKind((short)handle, (byte)EffectKind.Charmed);
                world.Effects?.RemoveKind((short)handle, (byte)EffectKind.Stuck);
                continue;
            }
            if (handle == PartyRoster.FirstNonPartyHandle)
            {
                world.Removal.Remove(world.Actors.VisibleIndex(handle), 1, 0);
                world.Notice(Text.OriginalText.Get(Text.OriginalMessage.MonsterDissipates));
                continue;
            }
            var character = state.Word(pool, CombatRecords.CharacterIndex);
            var characters = world.Objects.Pool(ObjectKind.Character)!;
            var temporary = characters[character * world.Objects.Layout.Stride(ObjectKind.Character) + CharacterTemporaryAlly];
            if (state.Field(pool, CombatRecords.Allegiance) == 1 && temporary == 2)
            {
                world.Removal.Remove(world.Actors.VisibleIndex(handle), 1, 0);
                continue;
            }
            if (ActorConditions.Test(conditions, EffectKind.Charmed))
            {
                world.Effects?.RemoveKind((short)handle, (byte)EffectKind.Charmed);
            }
        }
    }

    // orig: sub_7EF53 exe 0x76803 (the combat effects' RemoveEffect: the countdown loses sub_80E1B's tick, a poison tick doing 2d4)
    private void RemoveOnce(int handle, byte kind) => world.CombatEffects.RemoveEffect(handle, kind);
}
