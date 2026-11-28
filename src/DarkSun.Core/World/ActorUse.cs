using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// An actor used by the party: the callback the world's action window (overlay 162) calls for the use action. A door or gate toggles between open and
/// closed, a bed (icons 0x51B, 0x51E) camps the party for eight hours, a toggleable object flips its animation, and the actor's door-list script runs.
/// </summary>
// orig: sub_6C6D6 exe 0x62B86 (overlay 166, far 4211:006B; called by sub_68C10 and sub_691F7 with the project lead DS:4979, the actor and 0)
// This is the control the earlier notes took for "the party panel's rest control": it has no panel; the rest is the use of a bed object.
// tests: FrontPanelTests
public sealed class ActorUse(GameWorld world)
{
    private const int BedIcon = 0x51B;
    private const int OtherBedIcon = 0x51E;
    private const int RestHours = 8;
    private const int StateOffset = 15;
    private const int OpenBit = 1;
    private const int ChangedMessage = 0xDC5;
    private const int LockedMessage = 0xDDC;
    private const int StuckMessage = 0xDEF;
    private const int ToggledOn = 0;
    private const int ToggledOff = 34;
    private const byte ToggleFlag = 0x40;
    private const short NoAnimation = short.MinValue;

    /// <summary>The world whose actors are used.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The word that says a dialog has been shown since the use began; no message about a stuck door is printed after one.</summary>
    // orig: DS:573D (cleared here by a first use, set by the dialog window sub_84F23: GameWorld.OpenDialog)
    public bool DialogShown { get; set; }

    /// <summary>The project lead uses an actor; <paramref name="repeat"/> is the callback's third argument (nonzero: only the object's own effect, no script).</summary>
    // orig: sub_6C6D6 exe 0x62B86
    public void Use(int user, int actor, short repeat = 0)
    {
        var item = World.Engine.Host.ResolveItemTemplate(actor);
        if ((ushort)item >= ObjectStore.NoObject)
        {
            return;
        }
        var actors = World.Actors;
        var icon = (int)actors.Template(actor);
        // C: an actor with no animation skips the toggle and leaves the original's locals (the old open flag) unset; false stands for them (only a portal-icon actor
        // with no animation reaches it)
        var wasOpen = false;
        if (actors.Animation(actor) != NoAnimation)
        {
            World.Engine.Animations.Materialize(actor);
            if (Portals.IsPortalIcon(icon))
            {
                var record = ItemRecord(actor);
                if (repeat == 0)
                {
                    DialogShown = false;
                }
                wasOpen = (record[StateOffset] & OpenBit) != 0;
                World.Engine.Portals.SetState(World.Map, actor, (byte)(wasOpen ? 0 : 1), 0);
            }
            else
            {
                if (icon is BedIcon or OtherBedIcon)
                {
                    World.Rest.Run(0, RestHours);
                    World.Engine.Animations.Materialize(actor);
                }
                if ((World.CombatRecords.Template(item)[CombatRecords15] & 1) != 0)
                {
                    var flags = actors.Flags(actor);
                    var entry = (flags & ToggleFlag) != 0 ? ToggledOn : ToggledOff;
                    actors.SetFlags(actor, (byte)(flags ^ ToggleFlag));
                    World.Engine.Animations.SetCommand(actor, (byte)World.Engine.Host.AnimationSelector(actors.Animation(actor), entry));
                }
            }
        }
        if (repeat != 0)
        {
            return;
        }
        // orig: 039D:0319 = trigger_notify_door (the actor's door-list script)
        Door?.Invoke(user, actor);
        if (!Portals.IsPortalIcon(icon))
        {
            return;
        }
        var state = ItemRecord(actor);
        var open = (state[StateOffset] & OpenBit) != 0;
        if (open == wasOpen && !DialogShown)
        {
            // the door did not change: why not
            if ((state[StateOffset] & 8) != 0)
            {
                World.Powers.Presentation.Message(ChangedMessage);
                state[StateOffset] &= 0xF7;
            }
            else if ((state[StateOffset] & 2) != 0)
            {
                World.Powers.Presentation.Message(LockedMessage);
            }
            else if ((state[StateOffset] & 1) != 0)
            {
                World.Powers.Presentation.Message(StuckMessage);
            }
        }
    }

    private const int CombatRecords15 = Combat.CombatRecords.TypeFlags2;

    /// <summary>The door-list script call (039D:0319); the host wires <see cref="ScriptEvents.DoorAction"/>.</summary>
    public Func<int, int, bool>? Door { get; set; }

    private Span<byte> ItemRecord(int actor) => World.CombatRecords.Item(World.Objects.Entry(actor).Index);
}
