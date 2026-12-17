using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Gui.Interface;

// What the scene's clicks reach in the interface: the Dark Sun icon (the frame panel) and the object under a click of the look mode.
public sealed partial class GuiInterface
{
    // the remembered screens of a party member (CharacterScreens.RememberedScreen): 1 the statistics, 2 the inventory, 4 the effect screen, any other the spell and psionic screen



    // the sizes sub_69971 gives the action window for an item and for a creature
    private const int ItemWindowWidth = 0x6F, ItemWindowHeight = 0x57, CreatureWindowWidth = 0x5C, CreatureWindowHeight = 0x4D;

    private bool _overPanel;

    /// <summary>Whether the pointer is over the Dark Sun icon (the frame panel) as far as the interface has been told.</summary>
    public bool OverPanel => _overPanel;

    /// <summary>
    /// The pointer moved to a screen point: the frame panel is told when the pointer enters or leaves it (the icon is drawn lit while the pointer is on it).
    /// </summary>
    /// <param name="x">the screen x</param>
    /// <param name="y">the screen y</param>
    // orig: the callback of the frame panel's control, exe 0x1ACC9 (the code between sub_2587A and sub_25A37, not in the IDA export; jump table of the message words 2, 4, 0x20, 0x40, 0x100):
    // with the active actor DS:4979 below 4, the word 2 (the pointer entering, exe 0x1ACF9) draws the frame 1 (sub_2956E (0, 1, 1)), applies the input mode 1 (sub_29C89) and selects the
    // default cursor (sub_6C103 (0x11771)); the word 4 (leaving, exe 0x1AD22) draws the frame 0 and applies the input mode DS:11B8 again
    // orig: sub_277F3 registers 1587:0059 on the scene window with the mask 0x166; the frames it draws are the panel's (sub_2956E draws the picture at (10, 10)); the panel's rectangle
    // is the one of sub_2994A
    // orig: the suspension sub_27B2A exe 0x1CF2A clears the callback (sub_6BD48(38BB:0000, 0x3E9, 0, 0)) and the resume sub_27CC9 exe 0x1D0C9 gives it back (sub_6BD48(38BB:0000, 0x3E9,
    // 1587:0059, 0x166)); a control whose user field is 0 gets no notification (sub_39220, GuiNotifications.Send). So while the scene is suspended (DS:0BC9 = 2: the command bar, the
    // options, a popup) the GUI still follows the pointer onto and off the panel but nothing is drawn and no input mode is applied: the entering's mode 1 then the leaving's mode
    // DS:11B8 (0 while suspended) left the wait cursor 0x177A over the command bar, which the bar's own sub_29C89(0) could not take back (DS:497E already named it; issue #13)
    public void PointerMoved(int x, int y)
    {
        var over = Inside(x, y, FrameLeft, FrameTop, FrameRight, FrameBottom) && PanelActive;
        if (over == _overPanel)
        {
            return;
        }
        _overPanel = over;
        if (!PanelCallbackRegistered)
        {
            return;
        }
        if (over)
        {
            Frame.Draw(Page, 1, 1);
            _world.Engine.Input.Apply(1);
            _stack.CursorImages.Select(GuiCursorResource.Default, 1);
        }
        else
        {
            Frame.Draw(Page, 0, 1);
            _world.Engine.Input.Apply(_world.Engine.Input.UpdateMode);
        }
    }

    /// <summary>
    /// A press of a mouse button over the frame panel: the left button brings up the screen the party member last used, the right button the quick spell window of the active member.
    /// </summary>
    /// <param name="x">the screen x</param>
    /// <param name="y">the screen y</param>
    /// <param name="right">true for the right button</param>
    /// <returns>true when the panel took the press</returns>
    // orig: the same callback, the word 0x40 (the left press, exe 0x1AD4A): sub_2956E (0, 1, 1), then the screen by the word DS:4971 + 2 * DS:4970 (1 sub_916D2, 2 sub_7536B (slot, 0x270F),
    // 4 sub_866C7, any other sub_8F535) for the actor DS:4970, then sub_29325; the word 0x100 (the right press, exe 0x1AD3D): the quick spell window sub_5FFBC (DS:4979)
    // orig: no press reaches the panel while the scene is suspended (sub_27B2A cleared the control's callback, see PointerMoved): a press on the icon with the command bar up opened a
    // screen or the quick spell window over the bar's suspension, which they then did not resume (issue #13)
    public bool Press(int x, int y, bool right)
    {
        if (!Inside(x, y, FrameLeft, FrameTop, FrameRight, FrameBottom) || !PanelActive || !PanelCallbackRegistered)
        {
            return false;
        }
        if (right)
        {
            OpenQuickSpells(_world.Engine.Input.CursorSource);
            return true;
        }
        Frame.Draw(Page, 1, 1);
        OpenRememberedScreen((short)(_world.Screens.RememberedActor & 0xFF));
        _stack.Input.FlushInput();
        return true;
    }

    // the panel's callback works while the active actor is below 4 (a signed compare)
    private bool PanelActive => _world.Engine.Input.CursorSource < PartyRoster.Size;

    // the panel's control has its callback: not while the scene is suspended (sub_27B2A sets the user field of the scene window's control 0x3E9 to 0, sub_27CC9 sets it again)
    private bool PanelCallbackRegistered => _world.SceneMode != SceneModes.Suspended;

    /// <summary>Opens the screen a party member last used: the statistics, the inventory, the effect screen or the spell and psionic screen.</summary>
    /// <param name="slot">the party slot</param>
    // orig: the switch on DS:4971 + 2 * slot at exe 0x1ACC9 and in sub_69971: 1 sub_916D2, 2 sub_7536B (slot, 0x270F), 4 sub_866C7, any other sub_8F535
    public void OpenRememberedScreen(short slot)
    {
        switch (_world.Screens.RememberedScreen[slot & 3])
        {
            case RememberedScreenKind.Statistics:
                OpenCharacterScreen(CharacterScreen.Statistics, slot);
                break;
            case RememberedScreenKind.Inventory:
                OpenCharacterScreen(CharacterScreen.Inventory, slot);
                break;
            case RememberedScreenKind.Effects:
                Hold.Around(() => _effectOpener!.Open(slot));
                break;
            default:
                Hold.Around(() => _spellOpener!.Open(slot));
                break;
        }
    }

    /// <summary>
    /// What a click on an object in the look mode comes to once the sight and the reach are checked: the input is flushed, the window is placed at the object's sprite and the action menu opens
    /// for an item, a creature or a character; a party member's click brings up the screen that member last used.
    /// </summary>
    /// <param name="handle">the object handle the click hit</param>
    /// <returns>true when the interface took the click (a handle of the kinds it opens a menu for, or a party member)</returns>
    // orig: sub_25F48 exe 0x1B407 mode 2: sub_29325, then sub_69971 exe 0x60031 (handle, the sprite's x less the view's x (DS:1178), its y less DS:117A) (overlay 162, far 41F9:004D): a party handle
    // (0..3) opens its remembered screen, a handle of the kinds 1 (item), 2 (creature) and 4 (character) opens the action menu sub_68C10 (handle, x, y) with the position moved by sub_6C296
    // (PopupPlacement.Horizontal with the half width) and sub_6C2B7 (Vertical with the half height) for the kinds 1 (window 0x6F by 0x57) and 2 (0x5C by 0x4D); an object of the kind 0
    // first has its records read (gpldisk_ictrl_check(handle, DS:66AE template word, 'RDFF', the visible record's class), ItemTrade.EnsureInstantiated, its answer not looked at)
    public bool OpenObject(int handle)
    {
        _stack.Input.FlushInput();
        if (handle is >= 0 and < PartyRoster.Size)
        {
            OpenRememberedScreen((short)handle);
            return true;
        }
        if ((uint)handle >= ActorTable.Capacity)
        {
            return false;
        }
        if (_world.Objects.Entry(handle).Kind == ObjectKind.None && _world.ItemTrade.Instantiate is not null)
        {
            _world.ItemTrade.EnsureInstantiated(handle);
        }
        var kind = _world.Objects.Entry(handle).Kind;
        if (kind is not (ObjectKind.Item or ObjectKind.Combatant or ObjectKind.Character))
        {
            return false;
        }
        var view = _world.Engine.View;
        var (spriteX, spriteY) = _world.Actors.SpriteOrigin(handle);
        var shift = Bubbles.DrawnShift?.Invoke(handle) ?? (0, 0);   // the smooth movement's shown place of the figure (presentation only: see CombatBubbles.DrawnShift)
        var x = unchecked((short)(spriteX - view.X + shift.X));
        var y = unchecked((short)(spriteY - view.Y + shift.Y));
        var (halfWidth, halfHeight) = _world.Actors.BitmapSize(handle);
        if (kind == ObjectKind.Item)
        {
            x = (short)PopupPlacement.Horizontal(x, halfWidth, ItemWindowWidth);
            y = (short)PopupPlacement.Vertical(y, halfHeight, ItemWindowHeight);
        }
        else if (kind == ObjectKind.Combatant)
        {
            x = (short)PopupPlacement.Horizontal(x, halfWidth, CreatureWindowWidth);
            y = (short)PopupPlacement.Vertical(y, halfHeight, CreatureWindowHeight);
        }
        OpenActionMenu(handle, x, y);
        return true;
    }
}
