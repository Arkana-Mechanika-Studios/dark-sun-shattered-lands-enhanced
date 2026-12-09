using System.Text;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

/// <summary>
/// The rules behind the effect list: whether an actor takes an effect, what its removal undoes, the recalculation of an actor's
/// attributes from its effects, and healing (part "peffects"). The clock and the event queue are <see cref="Time.GameTime"/>.
/// </summary>
// orig: effect_accept sub_80920 exe 0x78480, effect_before_remove sub_80BCF exe 0x7872F, the recalculation sub_83B48 exe 0x7B758, the heal
// sub_8400D exe 0x7BC1D with sub_845BD exe 0x7C1CD; tests: PowerEffectsTests
public sealed class EffectServices(GameWorld world) : IEffectServices
{
    private const int NoSource = -1;
    private const int RenewDuration = 0x258;
    private const int AnyItemCount = ScriptSelector.Any;

    // the combat record's flag bits 5 and 6 (+0x21): set while one of the kinds 3, 10, 11 and 17 holds
    private const byte ConditionFlags = 0x60;

    /// <summary>The world whose actors the rules act on.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <inheritdoc />
    public int Clock => World.Time.Clock;

    /// <inheritdoc />
    public bool Fixed => World.Fixed;

    /// <inheritdoc />
    public sbyte ClockDivisor => World.Time.Divisor;

    /// <inheritdoc />
    public void ScheduleExpiry(int due, short owner, byte serial) => World.Time.ScheduleExpiry(due, owner, serial);

    /// <inheritdoc />
    public void CancelExpiry(short owner, byte serial) => World.Time.CancelExpiry(owner, serial);

    /// <inheritdoc />
    public void RewriteTimedOwners(short oldHandle, short newHandle) => World.Time.RewriteOwners(oldHandle, newHandle);

    private ActorEffects Effects => World.Effects ?? throw new ScriptUnsupportedException("The world holds no effects.");

    /// <inheritdoc />
    /// <remarks>
    /// The conditions are collected first and stay as they were whatever a case removes. Opposed kinds (7 and 12, hasted and slowed) and kinds
    /// that toggle (17, 9) remove the kind that is there and refuse; kind 9 is refused outright for race 9, kind 51 for condition 21 or
    /// trait 9. Kind 10 (charm) announces itself for a party member, takes its source's allegiance and forgets the planned target;
    /// the kinds cannot-attack and immobilised clear the action bits. Then kinds 3, 10, 11 and 17 raise the flag bits 5 and 6; kinds slowed and immobilised (the latter without
    /// condition 35) are refused by conditions 29 and 21; kinds immobilised and 51 clear the action word's lowest bit; and an instance of the
    /// kind already there is removed before the new one goes in.
    /// </remarks>
    // orig: sub_80920 exe 0x78480 (mechanical asm; the switch tables at exe 0x78707 are read from the bytes)
    // C: the conditions are ten bytes on the stack and the kind is an int16 (a sbyte widened); a kind of 80 or more tests the bytes after
    // them in the original, here no condition
    public bool Accepts(short actor, short source, sbyte kind)
    {
        var effects = Effects;
        var conditions = effects.Conditions(actor);
        int effect = kind;
        switch (effect)
        {
            case (int)EffectKind.Blessed:
                if (CancelsExisting(effects, conditions, actor, (int)EffectKind.Cursed))
                {
                    return false;
                }
                break;
            case (int)EffectKind.Cursed:
                if (CancelsExisting(effects, conditions, actor, (int)EffectKind.Blessed))
                {
                    return false;
                }
                break;
            case (int)EffectKind.Hasted:
                if (CancelsExisting(effects, conditions, actor, (int)EffectKind.Slowed))
                {
                    return false;
                }
                break;
            case (int)EffectKind.Slowed:
                if (CancelsExisting(effects, conditions, actor, (int)EffectKind.Hasted))
                {
                    return false;
                }
                break;
            case (int)EffectKind.Afraid:
                if (CancelsExisting(effects, conditions, actor, (int)EffectKind.Afraid))
                {
                    return false;
                }
                break;
            case 9:
                // orig: sub_84210 exe 0x7BE20 through the stub 42AB:00A2: the creature's race is 9
                if (World.Rules.IsRace(actor, 9))
                {
                    return false;
                }
                if (CancelsExisting(effects, conditions, actor, 9))
                {
                    return false;
                }
                break;
            case (int)EffectKind.Charmed:
                TakeCharm(actor, source, effect);
                break;
            case (int)EffectKind.Stuck:
                if (conditions.Has(EffectKind.FreeAction) || World.Rules.Trait(actor, 9))
                {
                    return false;
                }
                break;
            case (int)EffectKind.CantAttack:
                if (Combatant(actor) is { } sleeper)
                {
                    World.CombatState.ActionWords[sleeper] &= 0xFFFD;
                    World.CombatState.Waiting[sleeper] = 0;
                }
                break;
            case (int)EffectKind.Paralyzed:
                if (Combatant(actor) is { } stunned)
                {
                    World.CombatState.ActionWords[stunned] = 0;
                    World.CombatState.Waiting[stunned] = 0;
                }
                break;
        }
        // orig: exe 0x7864C, where every case that did not refuse arrives
        if (effect is (int)EffectKind.Afraid or (int)EffectKind.Charmed or (int)EffectKind.Berserk or (int)EffectKind.Confused)
        {
            World.CombatRecords.CombatantOf(actor)[CombatRecords.Flags] |= ConditionFlags;
        }
        if ((effect == (int)EffectKind.Paralyzed && !conditions.Has(EffectKind.Poisoned)) || effect == (int)EffectKind.Slowed)
        {
            if ((conditions[3] & 0x20) != 0 || (conditions[2] & 0x20) != 0)
            {
                return false;
            }
        }
        if (effect is (int)EffectKind.Paralyzed or (int)EffectKind.Stuck)
        {
            // orig: the catalog index of the actor itself, with no combatant test
            var index = World.Objects.Entry(actor).Index;
            if ((uint)index < CombatState.Pool)
            {
                World.CombatState.ActionWords[index] &= 0xFFFE;
            }
        }
        if (conditions.Has(effect))
        {
            effects.RemoveKind(actor, (byte)effect);
        }
        return true;
    }

    // an effect kind that cancels the kind (or itself) already on the actor: the old effect is removed and the new one refused
    private static bool CancelsExisting(ActorEffects effects, ActorConditions conditions, short actor, int kind)
    {
        if (!conditions.Has(kind))
        {
            return false;
        }
        effects.RemoveKind(actor, (byte)kind);
        return true;
    }

    // orig: sub_80920 case 10 (exe 0x78522): a party member announces it (the text at DS:1E4C, [CharmedFormat], formatted by sub_2D532
    // and shown by the message window sub_5FCAE), the charm already there goes, the creature takes its source's allegiance (1 for none)
    // and its planned target (3931:01DD) is forgotten
    // DIVERGENCE: the message goes through the combat host, which shows nothing in a headless world
    private void TakeCharm(short actor, short source, int effect)
    {
        var records = World.CombatRecords;
        if (actor < PartyRoster.Size)
        {
            var name = records.CombatantOf(actor).Slice(CombatRecords.NameOffset, CombatRecords.NameLength);
            var end = name.IndexOf((byte)0);
            World.Notice($"{Encoding.Latin1.GetString(end < 0 ? name : name[..end])} is charmed");
        }
        Effects.RemoveKind(actor, (byte)effect);
        var allegiance = source == NoSource ? (byte)1 : records.CombatantOf(source)[CombatRecords.Allegiance];
        records.CombatantOf(actor)[CombatRecords.Allegiance] = allegiance;
        var index = World.Objects.Entry(actor).Index;
        if ((uint)index < CombatState.Pool)
        {
            World.CombatState.PlannedTarget[index] = -1;
        }
    }

    // orig: sub_2D38F exe 0x2278F: the combat pool index of an actor that is a combatant with a character, else null
    private int? Combatant(int actor) => ActorFootprint.Character(World.Objects, actor) is null ? null : World.Objects.Entry(actor).Index;

    /// <inheritdoc />
    /// <remarks>
    /// Only a kind the actor holds counts. Charm gives the creature back its character's allegiance (+0x3C); the shared-strength loss (kind 65) removes the
    /// hold effect (kind 64) the actor itself is the source of; temporary hit points (kind 69) renew themselves from the record at position 69 of the list, one charge
    /// less; kinds 70, 71 and 72 take the temporary items 0x8AB7, 0x8AB6 and 0x8AB8 away from the actor (the guest first, for a party
    /// member). For a party member, the flag bits 5 and 6 are then cleared when kind 3, 10, 11 or 17 goes, and set again while another
    /// of the four still holds.
    /// </remarks>
    // orig: sub_80BCF exe 0x7872F (mechanical asm; the switch tables at exe 0x78963 are read from the bytes)
    // BUG: kind 69 reads the effect record at position 69, the kind itself, not the record being removed: the original indexes the list
    // by the kind (the record may lie past the list's end, where the bytes are whatever stood there; here a zeroed or stale record)
    // C: a kind of 80 or more is not in the conditions (the original tests a byte past them), so the hook does nothing
    public void BeforeRemove(short actor, short kind)
    {
        var conditions = Effects.Conditions(actor);
        if (!conditions.Has(kind))
        {
            return;
        }
        if (SideRestoredOnEnd(kind, conditions, World.Fixed))
        {
            var records = World.CombatRecords;
            records.CombatantOf(actor)[CombatRecords.Allegiance] = records.CharacterOf(actor)[CombatRecords.CharacterAllegiance];
        }
        switch ((int)kind)
        {
            case (int)EffectKind.StrengthLent:
                ReleaseChain(actor);
                break;
            case (int)EffectKind.ExtraHitpoints:
                Renew(actor, kind);
                break;
            case 70:
                GiveAway(AnyItemCount, unchecked((short)0x8AB7), actor, ObjectStore.NoObject);
                break;
            case 71:
                GiveAway(AnyItemCount, unchecked((short)0x8AB6), actor, ObjectStore.NoObject);
                break;
            case 72:
                GiveAway(AnyItemCount, unchecked((short)0x8AB8), actor, ObjectStore.NoObject);
                break;
        }
        if (actor >= PartyRoster.Size || kind is not ((int)EffectKind.Afraid or (int)EffectKind.Charmed or (int)EffectKind.Berserk or (int)EffectKind.Confused))
        {
            return;
        }
        if (ActorConditions.Test(conditions, EffectKind.Afraid) || ActorConditions.Test(conditions, EffectKind.Charmed) || ActorConditions.Test(conditions, EffectKind.Berserk) || ActorConditions.Test(conditions, EffectKind.Confused))
        {
            var record = World.CombatRecords.CombatantOf(actor);
            record[CombatRecords.Flags] &= 0x9F;
            // the bits come back while another of the four conditions holds
            if ((ActorConditions.Test(conditions, EffectKind.Afraid) && kind != (int)EffectKind.Afraid) || (ActorConditions.Test(conditions, EffectKind.Charmed) && kind != (int)EffectKind.Charmed)
                || (ActorConditions.Test(conditions, EffectKind.Berserk) && kind != (int)EffectKind.Berserk) || (ActorConditions.Test(conditions, EffectKind.Confused) && kind != (int)EffectKind.Confused))
            {
                record[CombatRecords.Flags] |= ConditionFlags;
            }
        }
    }

    /// <summary>Whether the end of an effect kind gives the creature back its character's allegiance (+0x3C).</summary>
    // C: the Charmed case of BeforeRemove; a berserk or confused creature's turn writes a random side into its allegiance (TurnConditions.AiMode)
    // BUG: only the end of a charm gives the side back, so a berserk or confused party member keeps the random side its last turn rolled after the condition ends
    internal static bool SideRestoredOnEnd(int kind, ActorConditions conditions, bool fixedMode)
    {
        if (kind == (int)EffectKind.Charmed)
        {
            return true;
        }
        // FIX(side-not-restored-berserk-confused): the end of a berserk or confused state gives the side back too, unless another of the
        // side-changing conditions (charm, berserk, confusion) still holds
        return fixedMode && kind is (int)EffectKind.Berserk or (int)EffectKind.Confused && !conditions.Has(EffectKind.Charmed)
            && (kind == (int)EffectKind.Berserk || !conditions.Has(EffectKind.Berserk))
            && (kind == (int)EffectKind.Confused || !conditions.Has(EffectKind.Confused));
    }

    // orig: sub_80BCF case 0x41: the first effect of kind 0x40 whose source is the actor goes, by its own owner and serial
    private void ReleaseChain(short actor)
    {
        var table = Effects.Table;
        var found = -1;
        for (var index = 0; index < table.Count && found == -1; index++)
        {
            if (table.Kind(index) == (byte)EffectKind.StrengthBorrowed && table.Source(index) == actor)
            {
                found = index;
            }
        }
        if (found != -1)
        {
            Effects.RemoveSerial(table.Owner(found), table.Serial(found));
        }
    }

    // orig: sub_80BCF case 0x45: when the byte at +9 of the record at position 0x45 is above zero (signed) it loses one and the effect is
    // given again (sub_7EB31 with that record's source and parameter, duration 600, the byte it had as the auxiliary)
    private void Renew(short actor, short kind)
    {
        var table = Effects.Table;
        Span<byte> record = stackalloc byte[EffectTable.RecordSize];
        table.Record(kind).CopyTo(record);
        var charges = (sbyte)record[9];
        if (charges <= 0)
        {
            return;
        }
        record[9] = (byte)(charges - 1);
        var (source, parameter) = (table.Source(kind), table.Parameter(kind));
        table.Store(kind, record);
        Effects.ApplyChecked(actor, source, parameter, (sbyte)EffectKind.ExtraHitpoints, RenewDuration, (byte)charges);
    }

    /// <summary>Moves up to a count of the items with an id from a giver to a receiver; a party member's giving starts with the guest.</summary>
    /// <returns>how many moved, the guest's and the giver's together, as a word</returns>
    // orig: sub_7445D exe 0x6B0CD (overlay 22): for a giver below 4 the guest (DS:179E) first gives what it has, then the giver gives the
    // rest (sub_744D3 is GameWorld.Give); the receiver 0x270F destroys the items; the answer is the second give's count plus the first's
    // C: when the guest gave it all (the count less what moved is not above 0) the second give is not made and the original adds its count to the
    // stack word the second give would have stored, which nothing initialised
    // BUG (changed): when the guest gave it all the original's answer adds the uninitialised [bp-2] (exe 0x6B118); the C# adds 0, so the
    // answer is the first give's count alone. The slot held 19061 at the first Take of packets scripts/cr16-gpl083-res1 (party) and
    // scripts/cr16-gpl143-res1 (one giver), and 0 for the later members of the party Take (the previous member's second count)
    internal int GiveAway(int count, int item, int giver, int receiver)
    {
        var moved = 0;
        if (giver < PartyRoster.Size)
        {
            moved = World.Give(count, item, receiver, World.Objects.Party.GuestHandle);
        }
        var rest = 0;
        if (count - moved > 0)
        {
            rest = World.Give(count - moved, item, receiver, giver);
        }
        return (short)(rest + moved);
    }

    /// <inheritdoc />
    // orig: sub_83B48 exe 0x7B758, see AttributeRecalculation
    public void Recalculate(short actor) => AttributeRecalculation.Run(World, actor);

    /// <summary>Heals an actor up to its character's base hit points.</summary>
    /// <remarks>
    /// The room is the character's base hit points (+8) less the combatant's (+0); the heal is the amount or the room, whichever is
    /// less, and is added only when above zero. A creature at status 2 or 3 is then at status 1 again (sub_845BD).
    /// </remarks>
    // orig: sub_8400D exe 0x7BC1D with sub_845BD exe 0x7C1CD
    // C: all the quantities are signed words; the status is set again even when nothing was healed
    public void Heal(short actor, short amount)
    {
        var records = World.CombatRecords;
        var record = records.CombatantOf(actor);
        var room = (short)(CombatRecords.Word(records.CharacterOf(actor), CombatRecords.BaseHitPoints) - CombatRecords.Word(record, CombatRecords.HitPoints));
        var heal = room > amount ? amount : room;
        if (heal > 0)
        {
            CombatRecords.SetWord(record, CombatRecords.HitPoints, CombatRecords.Word(record, CombatRecords.HitPoints) + heal);
        }
        RestoreStatus(actor);
    }

    /// <summary>A creature at status 2 or 3 is at status 1 again.</summary>
    // orig: sub_845BD exe 0x7C1CD (matched)
    public void RestoreStatus(short actor)
    {
        var record = World.CombatRecords.CombatantOf(actor);
        if (record[CombatRecords.Status] is (byte)CombatStatus.Stunned or (byte)CombatStatus.OutCold)
        {
            record[CombatRecords.Status] = (byte)CombatStatus.Okay;
        }
    }
}
