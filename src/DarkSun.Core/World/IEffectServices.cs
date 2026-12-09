using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// What the effect lists call out to and the rewrite does not hold yet: the game clock and the timed event queue that expires
/// effects, the rules that accept and undo an effect, and the recalculation of an actor's attributes.
/// </summary>
// orig: the clock *DS:9B72 / DS:9B70, time_event_insert sub_3287D exe 0x27C7D, time_event_cancel sub_3267C exe 0x27A7C,
// effect_accept sub_80920 exe 0x78480, effect_before_remove sub_80BCF exe 0x7872F, attribute recalculation sub_83B48
// exe 0x7B758
public interface IEffectServices
{
    /// <summary>The time the queue counts in, before it is divided by <see cref="ClockDivisor"/>.</summary>
    // orig: the dword at the far pointer DS:9B72
    int Clock { get; }

    /// <summary>The signed divisor of the clock (zero faults in the original).</summary>
    // orig: DS:9B70
    sbyte ClockDivisor { get; }

    /// <summary>Queues the expiry of an effect (time event kind 7 on queue 0) at a due time.</summary>
    void ScheduleExpiry(int due, short owner, byte serial);

    /// <summary>Takes the queued expiry of an effect out of the queue.</summary>
    void CancelExpiry(short owner, byte serial);

    /// <summary>Whether an actor may take an effect: opposing effects are resolved and equipment and actor restrictions
    /// applied, and an existing instance of the same kind may be removed.</summary>
    bool Accepts(short actor, short source, sbyte kind);

    /// <summary>Called while an effect about to be removed still counts in the actor's conditions.</summary>
    void BeforeRemove(short actor, short kind);

    /// <summary>Recalculates an actor's attributes after effects were removed.</summary>
    void Recalculate(short actor);

    /// <summary>Repoints the queued events that name an actor handle to another handle.</summary>
    void RewriteTimedOwners(short oldHandle, short newHandle);

    /// <summary>Whether the game corrects the original's faults (<see cref="GameplayMode.Fixed"/>); services with no world play the original's.</summary>
    bool Fixed => false;
}

/// <summary>The effect services of a world that has none: everything the effects need from them is refused.</summary>
// C: the stand-in of a world that has no effect services yet; GameWorld replaces it with EffectServices (the clock, the event queue and the effect rules). Anything that
// needs them here stops with ScriptUnsupportedException
public sealed class UnportedEffectServices : IEffectServices
{
    public static UnportedEffectServices Instance { get; } = new();

    public int Clock => throw Unported("The game clock");

    public sbyte ClockDivisor => throw Unported("The game clock");

    public void ScheduleExpiry(int due, short owner, byte serial) => throw Unported("The timed event queue");

    public void CancelExpiry(short owner, byte serial) => throw Unported("The timed event queue");

    public bool Accepts(short actor, short source, sbyte kind) => throw Unported("The effect rules");

    public void BeforeRemove(short actor, short kind) => throw Unported("The effect removal hook");

    public void Recalculate(short actor) => throw Unported("The attribute recalculation");

    public void RewriteTimedOwners(short oldHandle, short newHandle)
    {
    }

    private static ScriptUnsupportedException Unported(string what) => new($"{what} is not ported.");
}
