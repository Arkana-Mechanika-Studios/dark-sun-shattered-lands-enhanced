namespace DarkSun.Core.World;

/// <summary>
/// Selecting an animation command for an actor: the choice itself is immediate (the command byte, the pending flag and the
/// time it was chosen); the animation steps later, in the host's update pass.
/// </summary>
// orig: actor_set_animation_command sub_30290 exe 0x25690 (typed assembly), sub_2F8C9 exe 0x24CC9 matched, and the toggle's body
//
public sealed class ActorAnimations(ActorTable actors, IRequestHost host) : IAnimationGates
{
    private const byte ToggleFlag = 0x40;
    private const byte NoCommand = 0xFF;
    private const short NoAnimation = short.MinValue;
    private const int ToggledOn = 0;
    private const int ToggledOff = 34;

    /// <summary>Whether animation commands can be selected.</summary>
    // orig: word DS:1F80
    // DIVERGENCE: on by default; the original sets the gates when the graphics are loaded
    public bool CommandsEnabled { get; set; } = true;

    /// <summary>Whether animation resources are loaded on demand, and whether the toggle works.</summary>
    // orig: word DS:1F82
    public bool ResourcesEnabled { get; set; } = true;

    /// <summary>
    /// Gives up the animation resources for a dialog: every visible actor's cache slot becomes the deferred (negated) resource, the
    /// cache is emptied and animation resources are off. Nothing happens while they are off.
    /// </summary>
    // orig: sub_2E0E8 exe 0x234E8 (functional C the unpublished byte-exact C reconstruction seg_1df3.c; the call from sub_27B2A exe 0x1CF2A): for each of the DS:1F72
    // visible records with an owner, an animation word above 0 (a slot) becomes the negated resource of that slot (DS:6450's 9-byte
    // records); the selector headers and the slot table (DS:6450, 576 bytes) are freed/cleared; DS:1F82 = 0
    // DIVERGENCE: the F_3e60 record flags (bit 2 of DS:1F84 records) and the surfaces are not modelled
    public void Release(VisibleObjects visible)
    {
        if (!ResourcesEnabled)
        {
            return;
        }
        if (Cache is { } cache)
        {
            for (var index = 0; index < visible.Count; index++)
            {
                var owner = visible.Owner(index);
                if (owner >= 0 && actors.Animation(owner) is var slot and > 0)
                {
                    actors.SetAnimation(owner, (short)-cache.Resource(slot));
                }
            }
            cache.Clear();
        }
        ResourcesEnabled = false;
    }

    /// <summary>Turns animation resources back on after a dialog (the cache is empty; animations load again when the actors need them).</summary>
    // orig: sub_2E013 exe 0x23413 (the call from sub_27CC9 exe 0x1D0C9 when the scene was suspended): DS:1F82 = 1 unless it is, and the tables allocated
    public void Rebuild() => ResourcesEnabled = true;

    /// <summary>The animation cache the actors' slots index; set when a cache is made over these animations. Without it the host loads deferred animations.</summary>
    public AnimationCache? Cache { get; set; }

    /// <summary>The game clock in ticks.</summary>
    // orig: dword DS:11D6
    public uint Clock { get; set; }

    /// <summary>
    /// Replaces a deferred (negative) animation resource of an actor by its cache slot, loading it; the "no command" mark FF becomes
    /// command 0 in the process.
    /// </summary>
    // orig: sub_2F8C9 exe 0x24CC9 matched
    public void Materialize(int actor)
    {
        if (!ResourcesEnabled)
        {
            return;
        }
        var animation = actors.Animation(actor);
        if (animation != NoAnimation && animation < 0)
        {
            if (actors.Command(actor) == NoCommand)
            {
                actors.SetCommand(actor, 0);
            }
            actors.SetAnimation(actor, Cache is { } cache ? cache.Acquire((ushort)-animation) : host.LoadAnimation(-animation));
        }
    }

    /// <summary>
    /// Selects a command: the actor's animation is materialized first, and a still-negative animation selects nothing. The
    /// command is not checked against the animation's command count.
    /// </summary>
    // orig: actor_set_animation_command sub_30290 exe 0x25690 (the comparison with the command count has no branch after it)
    public void SetCommand(int actor, byte command)
    {
        if (!CommandsEnabled || (ushort)actor >= ActorTable.Capacity)
        {
            return;
        }
        Materialize(actor);
        if (actors.Animation(actor) < 0)
        {
            return;
        }
        actors.SetCommand(actor, command);
        actors.SetFlags(actor, (byte)(actors.Flags(actor) | ActorFlags.Pending));
        actors.SetAnimationTick(actor, Clock);
    }

    /// <summary>
    /// Flips an actor's toggle flag and selects the animation of the new state: the opening one when the flag was set, the
    /// closing one when it was clear. An actor with no animation is left alone.
    /// </summary>
    // orig: request_toggle_actor_flags exe 0x800CF, per selected actor (typed assembly)
    // C: the flag changes even when selecting the command is then refused
    public void Toggle(int actor)
    {
        if (!ResourcesEnabled || actors.Animation(actor) == NoAnimation)
        {
            return;
        }
        Materialize(actor);
        var entry = (actors.Flags(actor) & ToggleFlag) != 0 ? ToggledOn : ToggledOff;
        actors.SetFlags(actor, (byte)(actors.Flags(actor) ^ ToggleFlag));
        SetCommand(actor, (byte)host.AnimationSelector(actors.Animation(actor), entry));
    }
}
