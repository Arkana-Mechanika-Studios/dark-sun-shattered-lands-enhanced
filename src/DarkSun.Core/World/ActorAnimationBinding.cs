using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>What preparing an actor's bitmap needs of the host's graphics: loading the sprite its template names.</summary>
// orig: sub_30AFF exe 0x25EFF (the bitmap preparation behind bit 1 of the bind flags)
public interface IActorBitmaps
{
    /// <summary>Loads the actor's bitmap; <paramref name="noAnimation"/> is set when no animation resource goes with it.</summary>
    void Prepare(int actor, bool noAnimation, int actorFlag4);
}

/// <summary>Binds an animation to an actor: the cache slot of its resource, its first command and the flag that marks a change.</summary>
// orig: actor_bind_animation sub_301E2 exe 0x255E2 (named symbolic assembly); the maintainers' notes (not published); tests: ActorCreationReplayTests
public sealed class ActorAnimationBinding(ActorTable actors, AnimationCache cache, IAnimationGates gates, IActorBitmaps? bitmaps = null)
{
    private const byte BitmapFlag = 0x01;
    private const byte LoadFlag = 0x02;
    private const byte DeferredFlag = 0x04;
    private const int Anchors = 7;
    private const int Width = 18;

    /// <summary>
    /// Binds an animation resource to an actor. With bit 1 of the flags the actor's bitmap is prepared first; with bit 2 and a
    /// resource, the actor's old slot is released and the resource loaded into a slot, which (when it loads) the actor takes
    /// with the command and a pending-update flag, a party member also taking its sprite anchors from its size. Without
    /// loading, the actor keeps the resource as a deferred (negated) one, or 0x8000 for none, and its command is left alone.
    /// </summary>
    // orig: sub_301E2 exe 0x255E2; an actor above 319 is ignored
    // DIVERGENCE: the bitmap preparation is the host's; without one, a bind that asks for it is an unsupported operation
    public void Bind(int actor, ushort resource, byte command, byte flags)
    {
        if (!gates.CommandsEnabled || (ushort)actor >= ActorTable.Capacity)
        {
            return;
        }
        if ((flags & BitmapFlag) != 0)
        {
            (bitmaps ?? throw new Scripting.ScriptUnsupportedException("Preparing an actor's bitmap is not ported."))
                .Prepare(actor, resource == 0, actors.Flags(actor) & DeferredFlag);
        }
        if ((flags & LoadFlag) != 0 && resource != 0)
        {
            cache.Release(actors.Animation(actor));
            var slot = cache.Acquire(resource);
            actors.SetAnimation(actor, slot);
            if (slot >= 0)
            {
                actors.SetCommand(actor, command);
                actors.SetFlags(actor, (byte)(actors.Flags(actor) | ActorFlags.Pending));
                if ((ushort)actor < PartyRoster.FirstNonPartyHandle)
                {
                    var record = actors.RecordBytes(actor);
                    record[Anchors] = (byte)((sbyte)record[Width] / 2);
                    record[Anchors + 1] = record[Width + 1];
                }
            }
        }
        else
        {
            actors.SetAnimation(actor, resource == 0 ? short.MinValue : unchecked((short)-resource));
        }
    }
}
