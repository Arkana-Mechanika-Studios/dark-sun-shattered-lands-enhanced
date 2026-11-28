using DarkSun.Core.World.Time;

namespace DarkSun.Core.World;

/// <summary>
/// The time host that runs the queued-effect events and visuals through <see cref="QueuedEffectVisuals"/>; the bracket of a dispatch goes to the host
/// it wraps, and so does the actor fade unless an <see cref="ActorFadeEvent"/> is given.
/// </summary>
// the timed event kind 5 calls sub_7E49E (actor, 0) (through sub_32B47) and the pool's release calls sub_7E7CD (owner, kind, 6, 4, 2, flag) (through
// sub_7E709); tests: QueuedEffectVisualsTests
public sealed class QueuedEffectTimeHost(QueuedEffectVisuals visuals, ITimeHost inner, ActorFadeEvent? fade = null) : ITimeHost
{
    private const byte ReleaseLevel = 6;
    private const byte ReleaseAllegiance = 4;

    /// <inheritdoc />
    public void BeginDispatch() => inner.BeginDispatch();

    /// <inheritdoc />
    public void EndDispatch() => inner.EndDispatch();

    /// <inheritdoc />
    // orig: sub_32B31 exe 0x27F31 (matched C, seg_2267): the timed event of kind 3, whose payload starts with the actor's word; it calls sub_32B8C(that word, the
    // dispatcher's flag), which <see cref="ActorFadeEvent"/> is; tests: ActorFadeEventTests
    // DIVERGENCE: the dispatcher (TimedEventQueue.DispatchEvent) reads the payload's word, so this takes the actor; without a fade the wrapped host answers
    public void ActorFade(short owner, int flag)
    {
        if (fade is null)
        {
            inner.ActorFade(owner, flag);
            return;
        }
        fade.Run(owner, flag);
    }

    /// <inheritdoc />
    public void QueuedEffectEvent(short owner) => visuals.Contact(owner, 0);

    /// <inheritdoc />
    public void QueuedEffectVisual(short owner, byte kind, int flag) =>
        visuals.Show(owner, (sbyte)kind, ReleaseLevel, ReleaseAllegiance, (sbyte)QueuedEffectVisuals.ShowMode.End, flag);
}
