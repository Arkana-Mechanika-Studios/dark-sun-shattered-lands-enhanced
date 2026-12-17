using System.Text;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Host.Sdl;

/// <summary>The actor handle under a screen point of the view whose corner is (viewX, viewY), or null.</summary>
internal delegate int? ObjectAtPoint(int viewX, int viewY, int screenX, int screenY);

/// <summary>What a left click in the region view came to.</summary>
internal enum WalkResult
{
    /// <summary>Nothing happened (no party member to move, a blocked tile, or a click the input mode does not take).</summary>
    Ignored,

    /// <summary>The selected party member got a walk-to-tile order.</summary>
    ToTile,

    /// <summary>The selected party member got an order to walk up to the creature clicked.</summary>
    ToCreature,

    /// <summary>The turn actor's command menu was offered.</summary>
    Menu,

    /// <summary>The turn actor attacked the creature clicked.</summary>
    Attacked,

    /// <summary>An object action of input mode 2 or 3.</summary>
    ObjectAction,

    /// <summary>The click chose a target in input mode 5.</summary>
    Targeted,
}

/// <summary>
/// The input of the scene (the world view under the interface): the mouse the GUI stack's poll found over no window. The host's main loop hands it the buttons and the pointer
/// once the stack's windows (the text window, the screens, the command bar) have declined the point.
/// </summary>
// orig: the scene's input is the dispatcher's scene callback slot (DS:A123, GuiDispatcher.SetSceneCallback: "set by the region and scene setup code"); the callback itself, the view's
// handler for the left button, is sub_25F48 and the right button's sub_25A37
internal interface ISceneInput
{
    /// <summary>A button released over the scene at a screen point (the pointer the driver reports); returns what it did, for the status line.</summary>
    string Click(int x, int y, bool right, int sceneMode);

    /// <summary>The cursor resource the pointer shows over the scene at a screen point, or -1 when the pointer's move leaves the cursor as it is.</summary>
    int PointerAt(int x, int y);
}

/// <summary>One thing the party can do to an object: its menu text and the event that does it.</summary>
internal sealed record ObjectAction(string Name, Func<bool> Perform);

/// <summary>
/// What a mouse click in the region view makes the world do. A left click goes to the world's command routine for the input mode
/// (<see cref="CombatCommands"/>); a right click cycles the input modes as the original's right button does; the actions the triggers
/// of an object answer (talk, use, look, door) are what the object modes 2 and 3 offer.
/// </summary>
// orig: the view's input callback (GUI window 0x3E8, handler for the left button) is sub_25F48 exe 0x1B348 (CombatCommands.LeftClick); the right
// button is sub_25A37 exe 0x1AE37 (CombatCommands.CycleMode)
// The original acts on the button press (the view control's handler exe 0x1BCC3: notification 0x40 left press, 0x100 right press; the releases 0x20 / 0x80 only clear DS:0BBF / DS:0BBD,
// and nothing repeats while held): the window does the same in every input mode: the walk, the mode change, the object, attack and targeting modes (WorldWindow, the left button press)
// mode 2 goes to the interface's action menu (GuiInterface.OpenObject, sub_69971); mode 3 is the world's sub_7BF4B (ItemTrade.ActAt)
// DIVERGENCE: a host with no interface offers a menu of the events the object's triggers answer for mode 2
internal sealed class RegionClicks : IObjectActions, ISceneInput
{
    private readonly GameWorld world;
    private readonly ScriptEvents events;
    private readonly ObjectAtPoint objectAt;
    private readonly HoverCursor hover;

    public RegionClicks(GameWorld world, ScriptEvents events, ObjectAtPoint objectAt)
    {
        (this.world, this.events, this.objectAt) = (world, events, objectAt);
        hover = new HoverCursor(world, (viewX, viewY, screenX, screenY) => objectAt(viewX, viewY, screenX, screenY) ?? -1);
        world.CombatInput.HitTest = ObjectAt;
        world.CombatInput.ObjectActions = this;
    }



    /// <summary>The party member the clicks move: the selected actor (name slot 0x25), or -1 when it is not a party member.</summary>
    // C: the original's DS:4979 (the UI actor) is a different cell from name 0x25 during combat, but combat clicks use CombatCommands' own actor (CursorSource, DS:4979),
    // not this; in exploration both name the selected member
    public int Controlled => world.Registers.SelectedActor is >= 0 and < PartyRoster.Size and var actor ? actor : -1;

    /// <summary>Shows a menu of an object's actions and returns the 1-based answer, or 0 (the host's text window).</summary>
    public Func<string, IReadOnlyList<string>, int> Menu { get; set; } = (_, _) => 0;

    /// <summary>A left click at a screen point of the 320 x 200 view.</summary>
    // orig: sub_25F48 (CombatCommands.LeftClick): the input mode's handler; mode 1 walks the active actor, in combat the turn actor
    // DIVERGENCE: outside combat the actor is the selected member (name 0x25), and a click with none selected does nothing
    public WalkResult Walk(int screenX, int screenY)
    {
        if (world.Registers.Mode is 0 or 1 && Controlled < 0)
        {
            return WalkResult.Ignored;
        }
        return world.CombatInput.LeftClick(screenX, screenY) switch
        {
            ClickResult.ToTile => WalkResult.ToTile,
            ClickResult.ToCreature => WalkResult.ToCreature,
            ClickResult.Menu => WalkResult.Menu,
            ClickResult.Attacked => WalkResult.Attacked,
            ClickResult.ObjectAction => WalkResult.ObjectAction,
            ClickResult.Targeted => WalkResult.Targeted,
            _ => WalkResult.Ignored,
        };
    }

    /// <inheritdoc />
    // orig: the left button is sub_25F48 (Walk), the right sub_25A37 (CycleMode, cursor chosen with sub_2826A afterwards)
    public string Click(int x, int y, bool right, int sceneMode)
    {
        if (!right)
        {
            // orig: the view control's word 0x40 (CombatCommands.ViewPress): a suspended scene's container and details close first; the click is sub_25F48 only with the scene running
            return world.CombatInput.ViewPress(x, y) ? Walk(x, y).ToString() : "no click now";
        }
        if (!world.CombatInput.CycleMode(sceneMode))
        {
            return "no mode change now";
        }
        return $"mode {CombatCommands.ModeName(world.Engine.Input.UpdateMode)}";
    }

    /// <inheritdoc />
    /// <remarks>-1 (the cursor is left as it is) unless the scene runs, outside combat or with a party member active, in an input mode other than 3 (an item in hand) and 5 (targeting).</remarks>
    // orig: the view control's handler exe 0x1BCC3 (1587:1053), its notification table at 1587:12D9 (8, 0x20, 0x40, 0x80, 0x100): the word 8 (the pointer moving, 1587:1087,
    // m3_chunk_01BCF7) goes on only when 377E:0019 (the combat word) is 0 or DS:4979 is below 4 (signed), DS:0BC9 (the scene mode) is 1 and DS:11B8 is neither 5 nor 3; then
    // sub_2826A exe 0x1D66A (HoverCursor.Choose) and sub_6C103 (its answer, 1). With the scene suspended by an open window (the six-cell container, sub_6529C) nothing changes the
    // cursor, so an item picked from the container keeps its icon over the scene (GitHub issue #14)
    public int PointerAt(int x, int y)
    {
        var input = world.Engine.Input;
        if ((world.Registers.Mode != 0 && input.CursorSource >= PartyRoster.Size) || world.SceneMode != SceneModes.Running || input.UpdateMode is 3 or 5)
        {
            return -1;
        }
        return hover.Choose(x, y);
    }

    /// <summary>
    /// The actions the party can take on an object, in the original's order of the trigger lists (talk, use, look, door): those whose
    /// trigger list holds a script for the object's external id.
    /// </summary>
    // orig: trigger_action_mask exe 0x967A (talk bit 4, use bit 1, attack bit 2, look bit 8, door bit 16, use-with bit 32)
    // C: attack is input mode 4 and use-with mode 3 (ActAt), never entries of this menu
    public IReadOnlyList<ObjectAction> Actions(int target)
    {
        var actor = Controlled;
        if (actor < 0 || target == actor)
        {
            return [];
        }
        var id = (short)world.Objects.ReadField(target, 72);
        var actions = new List<ObjectAction>();
        void Add(TriggerList list, string name, Func<bool> perform)
        {
            if (world.Triggers.MatchKey(list, id) != TriggerTable.End)
            {
                actions.Add(new ObjectAction(name, perform));
            }
        }
        Add(TriggerList.Talk, "Talk", () => events.Talk(actor, target));
        Add(TriggerList.Use, "Use", () => events.Use(actor, target));
        Add(TriggerList.Look, "Look", () => events.Look(actor, target));
        // the use of the actor itself (sub_6C6D6): a door or gate opens or closes and runs its script, a bed camps the party
        var icon = world.Actors.Template(target);
        if (Portals.IsPortalIcon(icon))
        {
            actions.RemoveAll(a => a.Name == "Open");
            actions.Add(new ObjectAction("Open / close", () => Use(actor, target)));
        }
        else
        {
            Add(TriggerList.DoorAction, "Open", () => events.DoorAction(actor, target));
            if (icon is 0x51B or 0x51E)
            {
                actions.Add(new ObjectAction("Rest", () => Use(actor, target)));
            }
        }
        return actions;
    }

    private bool Use(int actor, int target)
    {
        world.ActorUse.Use(actor, target);
        return true;
    }

    /// <summary>The object's name for the menu's title: a combatant's own name, else "Object".</summary>
    public string NameOf(int target) =>
        Encoding.Latin1.GetString(world.Objects.NameString(target)) is { Length: > 0 } name ? name : "Object";

    /// <summary>The object under a screen point, for a right click.</summary>
    public int? ObjectAt(int screenX, int screenY) => objectAt(world.Engine.View.X, world.Engine.View.Y, screenX, screenY);

    /// <summary>The status line text of the last object action.</summary>
    public string Status { get; private set; } = "";

    /// <summary>
    /// The interface's look click (<c>GuiInterface.OpenObject</c>): opens the object's action menu, or a party member's remembered screen. Without it (a host with no interface) the click offers the
    /// text menu of the object's actions.
    /// </summary>
    // orig: sub_25F48 mode 2 calls sub_29325 and sub_69971 (the sprite's place); the action menu is sub_68C10
    public Func<int, bool>? OpenObject { get; set; }

    /// <summary>Mode 2: the object's action menu (the interface's), or a menu of the creature's actions in the text window; the chosen one runs.</summary>
    // orig: sub_69971 (handle, x, y) exe 0x5FA31 -> the action menu sub_68C10
    // DIVERGENCE: a host with no interface (OpenObject unset) offers the events the object's triggers answer in the text window
    public bool Examine(int actor, int target, int screenX, int screenY) => OpenObject is { } open ? open(target) : Offer(target);

    /// <summary>Mode 3: the held item's use-with, trade or drop at the point, or the pick-up of the item there (the world's own routine).</summary>
    // orig: sub_7BF4B (ItemTrade.ActAt) of the object under the click (sub_30752 with the view's origin)
    public bool ActAt(int actor, int screenX, int screenY, int pixelX, int pixelY) =>
        world.ItemTrade.ActAt(objectAt(world.Engine.View.X, world.Engine.View.Y, screenX, screenY) ?? -1, pixelX, pixelY);

    /// <summary>Whether an item is in hand, so that the right button goes from mode 2 to mode 3.</summary>
    // orig: sub_7BEE0 (ItemTrade.HasHeldItem)
    public bool UseWithPending => world.ItemTrade.HasHeldItem;

    private bool Offer(int target)
    {
        var actions = Actions(target);
        if (actions.Count == 0)
        {
            Status = $"{NameOf(target)} ({target}): nothing to do";
            return false;
        }
        var chosen = Menu(NameOf(target), [.. actions.Select(a => a.Name)]);
        if (chosen <= 0)
        {
            return false;
        }
        Status = $"{actions[chosen - 1].Name} {target}";
        return actions[chosen - 1].Perform();
    }
}
