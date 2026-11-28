using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Time;

/// <summary>
/// What the timed event dispatch calls outside the clock and the effect list: the bracket around a dispatch pass, the actor fade
/// event (kind 3) and the queued-effect visual event (kind 5), and the visual the queued-effect pool starts. All of them are
/// presentation of the original's screen and sprite state, which the C# world does not hold.
/// </summary>
// orig: sub_2ECC9 far 1DF3:0D99 / sub_2ECDF far 1DF3:0DAF (the bracket of sub_329B8), sub_32B8C (kind 3, exe 0x27F8C), sub_7E49E (kind 5,
// exe 0x75D4E), sub_7E7CD (exe 0x7607D)
public interface ITimeHost
{
    /// <summary>Starts a dispatch of all queues (sub_2ECC9).</summary>
    void BeginDispatch();

    /// <summary>Ends a dispatch of all queues (sub_2ECDF).</summary>
    void EndDispatch();

    /// <summary>Event kind 3: the fade of an actor's visible record; <paramref name="flag"/> is the dispatcher's flag word.</summary>
    // orig: sub_32B31 exe 0x27F31 calling sub_32B8C(owner, flag)
    void ActorFade(short owner, int flag);

    /// <summary>Event kind 5: the queued-effect visual of an actor (sub_7E49E with its second argument 0).</summary>
    // orig: sub_32B47 exe 0x27F47
    void QueuedEffectEvent(short owner);

    /// <summary>The visual of a queued effect the pool releases (sub_7E7CD with 6, 4, 2).</summary>
    // orig: sub_7E7CD, called by sub_7E709
    void QueuedEffectVisual(short owner, byte kind, int flag);
}

/// <summary>The host of a world with no screen: the bracket does nothing; the visual events are refused.</summary>
// DIVERGENCE: kinds 3 and 5 and the pool visual draw on the original's sprite and screen state (sub_32B8C, sub_7E49E, sub_7E7CD); they
// stop with ScriptUnsupportedException until a presentation host supplies them. Nothing in the C# world queues kind 3 or 5.
public sealed class NullTimeHost : ITimeHost
{
    public static NullTimeHost Instance { get; } = new();

    public void BeginDispatch()
    {
    }

    public void EndDispatch()
    {
    }

    public void ActorFade(short owner, int flag) => throw new ScriptUnsupportedException("The actor fade event (sub_32B8C) is not ported.");

    public void QueuedEffectEvent(short owner) => throw new ScriptUnsupportedException("The queued effect event (sub_7E49E) is not ported.");

    public void QueuedEffectVisual(short owner, byte kind, int flag) =>
        throw new ScriptUnsupportedException("The queued effect visual (sub_7E7CD) is not ported.");
}
