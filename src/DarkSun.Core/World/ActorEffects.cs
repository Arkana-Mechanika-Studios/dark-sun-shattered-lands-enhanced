using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// Adds, removes and follows the actors' effects. The list is <see cref="EffectTable"/>; the clock, the event queue and the
/// rules that accept an effect or react to its removal are <see cref="IEffectServices"/>.
/// </summary>
// orig: effect_apply_checked sub_7EB31 exe 0x763E1 and effect_insert sub_7EB92 exe 0x76442 (named typed assembly),
// effect_remove_serial sub_7ED32 exe 0x765E2 and effect_remove_kind sub_7EDFB exe 0x766AB matched,
// actor_rewrite_effect_references sub_7FA86 exe 0x77336 (named typed assembly); tests: EffectTableTests, EffectReplayTests
public sealed class ActorEffects(EffectTable table, IEffectServices services) : IEffectReferences
{
    private const int NoDuration = -9999;
    private const byte ExpiryEvent = 7;

    public EffectTable Table { get; } = table ?? throw new ArgumentNullException(nameof(table));

    /// <summary>The clock, event queue and rules behind the list; a world replaces the unported services with its own.</summary>
    public IEffectServices Services { get; set; } = services ?? throw new ArgumentNullException(nameof(services));

    /// <summary>The conditions of an actor's effects.</summary>
    public ActorConditions Conditions(short actor) => ActorConditions.Of(Table, actor);

    /// <summary>
    /// Gives an actor an effect if the rules accept it. Kind 0 does nothing, a negative kind removes the effects of its
    /// negation, and a full list refuses.
    /// </summary>
    // orig: effect_apply_checked exe 0x763E1
    public void ApplyChecked(short actor, short source, short parameter, sbyte kind, int duration, byte auxiliary)
    {
        if (kind == 0)
        {
            return;
        }
        if (kind < 0)
        {
            RemoveKind(actor, (byte)-kind);
            return;
        }
        if (Table.Count == EffectTable.Capacity || !Services.Accepts(actor, source, kind))
        {
            return;
        }
        Insert(actor, source, parameter, kind, duration, auxiliary);
    }

    /// <summary>Removes every effect of a named kind from an actor.</summary>
    public void RemoveKind(short actor, EffectKind kind) => RemoveKind(actor, (byte)kind);

    /// <summary>
    /// Inserts an effect at its owner's place in the list with the owner's first unused serial. A negative kind removes the
    /// effects of its negation instead, a full list refuses, and a negative duration is the number of charges (-9999 too, as its
    /// low byte); a duration of zero or more queues the effect's expiry that long after the clock's time.
    /// </summary>
    // orig: effect_insert exe 0x76442; it inserts kind 0 too
    // C: the due time is the clock divided by the signed clock divisor, plus the duration, in 32 bits; a zero divisor faults
    public void Insert(short actor, short source, short parameter, sbyte kind, int duration, byte auxiliary)
    {
        if (kind < 0)
        {
            RemoveKind(actor, (byte)-kind);
            return;
        }
        if (Table.Count == EffectTable.Capacity)
        {
            return;
        }
        var index = Table.LowerBound(actor);
        var serial = Table.FirstUnusedSerial(actor);
        Table.Open(index);
        // orig: the countdown is stored last: the negated duration's low byte for a negative duration (-9999 is one), else zero
        Table.Write(index, actor, source, parameter, (byte)kind, serial, countdown: 0, auxiliary);
        if (duration < 0 || duration == NoDuration)
        {
            Table.SetCountdown(index, (byte)-duration);
            return;
        }
        Services.ScheduleExpiry(Due(duration), actor, serial);
    }

    /// <summary>Removes the effect of an actor with a serial; false when it has none.</summary>
    // orig: effect_remove_serial exe 0x765E2 matched
    // C: the hook gets the kind as a signed byte; the expiry is cancelled after the list is compacted
    public bool RemoveSerial(short actor, byte serial)
    {
        var index = Table.FindSerial(actor, serial);
        if (Table.Owner(index) != actor || index >= Table.Count)
        {
            return false;
        }
        Services.BeforeRemove(actor, (sbyte)Table.Kind(index));
        var removed = Table.Serial(index);
        Table.RemoveAt(index);
        Services.CancelExpiry(actor, removed);
        Services.Recalculate(actor);
        return true;
    }

    /// <summary>Removes every effect of a kind from an actor.</summary>
    // orig: effect_remove_kind exe 0x766AB matched
    // C: the search starts again after any removal, until a pass removes nothing; the hook gets the kind as an unsigned byte
    public void RemoveKind(short actor, byte kind)
    {
        var any = false;
        bool removedNow;
        do
        {
            removedNow = false;
            var index = Table.FindKind(actor, kind);
            while (Table.Owner(index) == actor && index < Table.Count)
            {
                if (Table.Kind(index) == kind)
                {
                    Services.BeforeRemove(actor, kind);
                    var serial = Table.Serial(index);
                    Table.RemoveAt(index);
                    Services.CancelExpiry(actor, serial);
                    any = removedNow = true;
                }
                else
                {
                    index++;
                }
            }
        }
        while (removedNow);
        if (any)
        {
            Services.Recalculate(actor);
        }
    }

    /// <summary>
    /// Gives the effects of an actor that moved from one handle to another the new handle, and the queued events with them.
    /// </summary>
    // orig: actor_rewrite_effect_references exe 0x77336 (named typed assembly): the list is sorted again by taking each record
    // out and putting it back at the new handle's place
    // BUG: the loop takes the first record whose owner is not below the old handle without comparing it with the old handle, so
    // every effect of an owner above it is renamed to the new handle too (the recorded cases have no effects: unconfirmed in play)
    public void Rewrite(short oldHandle, short newHandle)
    {
        Span<byte> saved = stackalloc byte[EffectTable.RecordSize];
        int index;
        // FIX(actor_rewrite_effect_references-overmatch): only the records whose owner is the old handle are renamed
        var fixedMode = Services.Fixed;
        while ((index = Table.LowerBound(oldHandle)) < Table.Count && (!fixedMode || (oldHandle != newHandle && Table.Owner(index) == oldHandle)))
        {
            Table.Record(index).CopyTo(saved);
            Table.RemoveAt(index);
            var place = Table.LowerBound(newHandle);
            Table.Open(place);
            Table.Store(place, saved);
            Table.SetOwner(place, newHandle);
        }
        Services.RewriteTimedOwners(oldHandle, newHandle);
    }

    private int Due(int duration)
    {
        var divisor = Services.ClockDivisor;
        return divisor == 0 || (divisor == -1 && Services.Clock == int.MinValue)
            ? throw new ScriptFatalException("The clock division faults.")
            : Services.Clock / divisor + duration;
    }
}
