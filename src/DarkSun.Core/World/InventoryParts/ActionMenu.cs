using DarkSun.Core.Frontend;
using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>What the object action menu hands over to the rest of the game.</summary>
/// <param name="Screen">the GUI manager, the display, the input queue, the window opener, the canvas of a window, the cursor and the input mode</param>
/// <param name="ObjectFlags">the capability flags of an object handle (<c>ItemScripts.ObjectFlags</c>, the stub 039D:08AA)</param>
/// <param name="Look">tells the scripts that an actor looked at an object (<c>ScriptEvents.Look</c>, 039D:02F3)</param>
/// <param name="Talk">tells the scripts that an actor talked to an object (<c>ScriptEvents.Talk</c>, 039D:021F)</param>
/// <param name="CenterOn">centres the map view on an actor and redraws when asked to with 1 (<c>Viewport.CenterOn</c>)</param>
/// <param name="DrawItemPicture">the first draw callback of the action window, the item menu's (<c>WindowPictures.DrawActionFirst</c> at the window's origin, 41F9:0043)</param>
/// <param name="DrawCreaturePicture">the second draw callback of the action window, the creature menu's (<c>WindowPictures.DrawActionSecond</c>, 41F9:0048)</param>
/// <param name="DrawCreatureLook">draws the look window of a creature into a canvas (<c>CreatureLook.Draw</c>, sub_69B2C)</param>
/// <param name="DrawItemPanel">draws the panel of an item into a canvas (<c>ItemDetailsPanel.DrawPanel</c>, 4324:002A)</param>
/// <param name="PickUp">picks an object up (<c>ItemTrade.PickUp</c>, 4281:0070); the world's by default</param>
/// <param name="Dispatch">puts the held item down at a point on an object (<c>ItemTrade.Dispatch</c>, 4281:0075); the world's by default</param>
/// <param name="UseActor">has an actor use an object (<c>ActorUse.Use</c>, 4211:006B); the world's by default</param>
/// <param name="OpenContainer">opens the inventory of a container object (<c>ContainerInventory.Open</c>, 41D5:0057); the world's by default</param>
// orig: the calls sub_68C10 exe 0x5ECD0 and sub_691F7 exe 0x5F2B7 make into other overlays: 039D:08AA, 039D:02F3, 039D:021F, 4324:002A, sub_69B2C, sub_6983D, 4281:0070 / 0075, 4211:006B, 41D5:0057
public sealed record ActionMenuServices(ScreenOpenServices Screen, Func<int, int> ObjectFlags, Action<int, int> Look, Action<int, int> Talk, Action<int, int> CenterOn,
    Func<GuiOpenWindow, int> DrawItemPicture, Func<GuiOpenWindow, int> DrawCreaturePicture, Action<IWindowCanvas, int> DrawCreatureLook, Action<IWindowCanvas, int> DrawItemPanel,
    Action<int>? PickUp = null, Action<int, int, int>? Dispatch = null, Action<int, int>? UseActor = null, Action<int>? OpenContainer = null);

/// <summary>
/// The object action menu (overlay 162): the small window that offers what can be done to an object under the pointer (take it, talk to it, use it, look at it), the way it is opened
/// and the way it answers the pointer.
/// </summary>
/// <param name="world">the world whose objects, party and action window the menu works on</param>
/// <param name="services">what the menu works through</param>
// orig: overlay 162: sub_68C10 exe 0x5ECD0 (ActionMenu.Open, ActionMenu.Open.cs) and sub_691F7 exe 0x5F2B7 (ActionMenu.Message, ActionMenu.Message.cs), both symbolic assembly read against
// the disassembly; the lifetime of the window is ActionWindow (sub_691AF, sub_691A0); tests: ActionMenuOpenTests, ActionMenuMessageTests
// DIVERGENCE: the pointers 3839:0000 (the window; ActionWindow.Window is its canvas and GuiWindow the GUI window) and DS:11A4 are not both written: the menu keeps its own GUI window
// and treats the window as gone when the action window has been freed; the display hold counter (ds_clear_pair_and_increment_0bb8, sub_284BD) and the keyboard flush (sub_29325) are the host's
public sealed partial class ActionMenu(GameWorld world, ActionMenuServices services)
{
    /// <summary>The templates of the two windows: the item menu's and the creature menu's.</summary>
    public const int ItemTemplate = 0x3C8C;
    public const int CreatureTemplate = 0xBCC;

    /// <summary>The handle of the menu's message callback (the exe offset of sub_691F7), kept in the user field of the window's body control.</summary>
    public const uint Handle = 0x5F2B7;

    /// <summary>The body control of the window, which the pointer's motion and presses arrive on.</summary>
    public const int BodyControl = ScreenIds.ArtControl;

    /// <summary>The menu flags: take (the button), talk, use, and an open container.</summary>
    public const int TakeFlag = 1;
    public const int TalkFlag = 4;
    public const int UseFlag = 0x10;
    public const int OpenFlag = 0x40;

    // the controls of the item menu's buttons (take, talk, use), the look button and caption (the details window's use and toggle controls, ItemUse.UseControl and ToggleControl: one control, one id) and the creature menu's three and its caption
    public const int ItemTake = 0x3BC7;
    public const int ItemTalk = 0x3BC5;
    public const int ItemUseButton = 0x3BC6;
    public const int ItemLook = Inventory.ItemUse.UseControl;
    public const int ItemCaption = Inventory.ItemUse.ToggleControl;
    public const int CreatureTake = 0x3BCC;
    public const int CreatureTalk = 0x3BCA;
    public const int CreatureUse = 0x3BCB;
    public const int CreatureCaption = 0x3BCD;

    // the data segment: the three captions of the buttons (far pointers, four bytes apart), the caption of the creature menu and of the item menu, the caption of an open container
    private const int ButtonCaptions = 0x848;
    private const int CreatureText = 0x858;
    private const int ItemText = 0x861;
    private const int OpenText = 0x866;
    private const int UseableText = 0x86B;
    private const int NoClassText = 0x877;

    private const int NoNode = -1;
    private const ObjectKind ItemKind = ObjectKind.Item;
    private const ObjectKind CreatureKind = ObjectKind.Combatant;
    private const int Buttons = 3;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly ActionMenuServices _services = services ?? throw new ArgumentNullException(nameof(services));

    /// <summary>The GUI window of the menu while it is open (the canvas is <see cref="ActionWindow.Window"/>), or null.</summary>
    // orig: the far pointer 3839:0000
    public GuiOpenWindow? GuiWindow { get; private set; }

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private InventoryState State => _world.Inventory.State;

    // the window while the action window holds it, or null once it has been taken away
    private GuiOpenWindow? Window => _world.ActionWindow.Window is null ? null : GuiWindow;

    // the active actor (the word DS:4979)
    private short Actor => _world.Engine.Input.CursorSource;

    // the world's actions the services may replace
    private void PickUp(int handle) => (_services.PickUp ?? _world.ItemTrade.PickUp)(handle);

    private void Dispatch(int x, int y, int handle) => (_services.Dispatch ?? _world.ItemTrade.Dispatch)(x, y, handle);

    private void UseActor(int user, int actor) => (_services.UseActor ?? ((u, a) => _world.ActorUse.Use(u, a, 0)))(user, actor);

    private void OpenContainer(int handle) => (_services.OpenContainer ?? (h => _world.Containers.Open((short)h)))(handle);

    // the kind and index the catalog holds for a handle
    private (ObjectKind Kind, int Index) Entry(int handle) => _world.Objects.Entry(handle);

    // the sub_3A8EA call on the menu's window
    private void SetState(int control, int state) => Window?.Controls.SetState(control, state);

    // the sub_3A9CA call on the menu's window (a null window finds no control and does nothing)
    private void Label(int control, string text)
    {
        if (Window is { } window)
        {
            ScreenOpening.Label(_services.Screen, window, control, text);
        }
    }

    // a caption of the table of the three buttons' texts
    private string ButtonCaption(int button) => Data.Text(Data.Word(ButtonCaptions + (button << 2)));

    // whether the item in the catalog entry of a handle is a container (its template's flag 8 of the byte +15) that the menu offers to open
    private bool IsContainer(int handle)
    {
        var (kind, index) = Entry(handle);
        if (kind != ItemKind || (ushort)index >= ObjectStore.NoObject)
        {
            return false;
        }
        var template = (ushort)CombatRecords.Word(_world.CombatRecords.Item(index), CombatRecords.ItemType);
        return template < ObjectStore.NoObject && (_world.CombatRecords.Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.Container) != 0;
    }
}
