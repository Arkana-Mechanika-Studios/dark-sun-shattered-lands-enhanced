using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

// The opening of the object action menu.
public sealed partial class ActionMenu
{
    // the actor table's record of an object: the visible object's index (+1) and the stored position word (+5)
    private const int VisibleAt = 1;
    private const int StoredAt = 5;

    // the items the menu takes without being asked: the money, 0x568 to 0x56D and 0x577
    private const int FirstMoney = 0x568;
    private const int LastMoney = 0x56D;
    private const int OtherMoney = 0x577;

    // the byte flags of the menu and of an item template's class byte
    private const int DoorFlag = 0x80;
    private const int ReducedFlags = 0xFF7F;
    private const int CreatureFlag = 8;
    private const int ScriptFlags = 0x1D;
    private const int ScriptLookFlag = 8;
    private const int TemplateHidden = 0x10;
    private const int TemplateDescribed = 0x20;

    // the window position a flag 8 of the object's capabilities asks for
    private const int FlagX = 0xD0;
    private const int FlagY = 0x38;

    private const int ItemMode = 6;
    private const int CreatureMode = 4;
    private const int PickUpMode = 3;
    private const int OpeningMode = 5;
    private const int DefaultCursor = ScreenOpening.DefaultCursor;

    /// <summary>
    /// Opens the menu for an object at a position, or does what it offers at once when there is only one thing to do. The object's capabilities and the menu flags are asked and the
    /// scripts are told that the actor looked at it; an object with no menu, no visible object or a kind other than an item or a creature ends the call. Taking (the menu flag 1, or one
    /// of the money items) is done at once, as is talking (the flags 4 alone), using (the flag 0x10 alone) and opening a container (the flag 0x40 alone). Otherwise the scene is suspended and,
    /// unless a menu is open already, the window of the item menu or of the creature menu is made: the buttons of what the flags offer are enabled, its pictures are drawn, the body control is
    /// given the menu's callback, and the window shows the item's panel or the creature's look.
    /// </summary>
    /// <param name="handle">the object handle</param>
    /// <param name="x">the window's left edge</param>
    /// <param name="y">the window's top edge</param>
    // orig: sub_68C10 exe 0x5ECD0 (a0 the handle, a2 x, a4 y): DS:0846 = 1; sub_6C... 039D:08AA (the capabilities, a word), sub_6983D (the menu flags, a byte; a flag outside 0x80 or a nonzero
    // capability clears 0x80, else 0x80 alone makes 8), the capabilities and 0x1D, 039D:02F3 (Look, DS:4979 and the handle), the capabilities and 0xFFF7; nothing to offer, the actor table's
    // record at DS:6694 + 32 * handle with its word +1 of -1, or a catalog kind other than 1 and 2 ends; the flag 1, or an item (kind 1, index below 0x270F) whose id is 0x568..0x56D or 0x577,
    // with no capabilities: 4281:0075 (the stored position word twice and the handle) when DS:17A0 holds an item, else 4281:0070 (the handle), for a handle below 0x270F, then the input mode 3
    // when the cursor holds an item; the flags together 4: sub_293EF (the handle, 1), 039D:021F (Talk); the flag 0x10 alone: 4211:006B (DS:4979, handle, 0); the flags together 0x40: 41D5:0057
    // (the handle); else the input mode 5, sub_27B2A, the hold; with 3839:0000 set the tail; an index of 0x270F or more sets DS:0844 and the tail; a kind 1 makes the input mode 6, sub_6BCD2 (0x3C8C,
    // x, y, 41F9:003E) into 3839:0000 and DS:11A4, the states of 0x3BC7 / 0x3BC5 / 0x3BC6 (0 when the flag 1 / 4 / 0x10 is set, else 1), sub_36C07 (41F9:0043); a kind 2 the input mode 4, 0xBCC, the
    // states of 0x3BCC / 0x3BCA / 0x3BCB, 41F9:0048; the state 1 of 0x3BC8 unless the item has a template whose class byte has neither 0x10 nor 0x20; sub_3B1F6 (the body control 0x3B60, 41F9:003E);
    // sub_364D8; for a kind 1 4324:002A (the index, the window), for a kind 2 sub_69B2C (the window, the handle); DS:0844 = the handle; the tail is sub_284FD(1), the cursor 0x11771,
    // sub_284BD(1) and DS:9CDC = 0
    // C: the money id is the absolute value of the item's word 0 compared as a signed word; the template word and the 0x270F tests are unsigned
    // C: the flag 8 of the capabilities is cleared before it is tested, so the window position of the original's flag 8 branch (0xD0, 0x38) is never taken
    // DIVERGENCE: a handle past the actor table is taken as having no visible object (the original reads past the table); a window that cannot be made ends the call
    // BUG: nothing in the original puts a window that is open already back to the position asked for; the tail only shows the cursor and clears DS:9CDC
    public void Open(int handle, int x, int y)
    {
        var world = _world;
        world.ItemUse.DetailsToggle = 1;
        var capabilities = _services.ObjectFlags(handle);
        var menu = (int)world.ObjectMenu.For(handle);
        if ((menu & ReducedFlags) != 0 || capabilities != 0)
        {
            menu &= ReducedFlags;
        }
        else if ((menu & DoorFlag) != 0)
        {
            menu = CreatureFlag;
        }
        capabilities &= ScriptFlags;
        _services.Look(Actor, handle);
        capabilities &= ~ScriptLookFlag;
        if (menu == 0 && capabilities == 0)
        {
            return;
        }
        if ((uint)handle >= ActorTable.Capacity || world.Actors.VisibleIndex(handle) == -1)
        {
            return;
        }
        var (kind, index) = Entry(handle);
        if (kind != ItemKind && kind != CreatureKind)
        {
            return;
        }
        if (Takes(menu, kind, index) && capabilities == 0)
        {
            TakeNow(handle);
            return;
        }
        var offered = menu | capabilities;
        if (offered == TalkFlag)
        {
            _services.CenterOn(handle, 1);
            _services.Talk(Actor, handle);
            return;
        }
        if (menu == UseFlag && capabilities == 0)
        {
            UseActor(Actor, handle);
            return;
        }
        if (offered == OpenFlag)
        {
            OpenContainer(handle);
            return;
        }
        menu |= capabilities;
        _services.Screen.SetInputMode(OpeningMode);
        world.SuspendScene();
        if (world.ActionWindow.Window is null)
        {
            if ((ushort)index >= ObjectStore.NoObject)
            {
                world.ActionWindow.Target = handle;
            }
            else if (MakeWindow(handle, index, kind, menu, capabilities, x, y) is false)
            {
                return;
            }
        }
        _services.Screen.Display.Present();
        _services.Screen.SelectCursor(DefaultCursor, 1);
        world.SpellWindow.GroupPictureArmed = false;
    }

    // whether the menu takes the object at once: it is the menu's only flag 1, or the object is one of the money items
    private bool Takes(int menu, ObjectKind kind, int index)
    {
        if (menu == TakeFlag)
        {
            return true;
        }
        if (kind != ItemKind || (ushort)index >= ObjectStore.NoObject)
        {
            return false;
        }
        var word = CombatRecords.Word(_world.CombatRecords.Item(index), CombatRecords.ItemId);
        var id = (short)(word < 0 ? -word : word);
        return (id >= FirstMoney && id <= LastMoney) || id == OtherMoney;
    }

    // the object is picked up (or put in the held item's place when the cursor holds one) and the cursor takes the mode of carrying
    private void TakeNow(int handle)
    {
        var world = _world;
        if ((ushort)handle < ObjectStore.NoObject)
        {
            if (State.HeldNode != NoNode)
            {
                var stored = BinaryPrimitives.ReadUInt16LittleEndian(world.Actors.RecordBytes(handle)[StoredAt..]);
                Dispatch(stored, stored, handle);
            }
            else
            {
                PickUp(handle);
            }
        }
        if (world.ItemTrade.HasHeldItem)
        {
            world.Engine.Input.Set(PickUpMode);
        }
    }

    // the window of the menu of a kind is made, its buttons enabled by the flags, its pictures and body control set and its contents drawn; false when it could not be made
    private bool MakeWindow(int handle, int index, ObjectKind kind, int menu, int capabilities, int x, int y)
    {
        var world = _world;
        if ((capabilities & ScriptLookFlag) != 0)
        {
            (x, y) = (FlagX, FlagY);
        }
        _services.Screen.SetInputMode(kind == ItemKind ? ItemMode : CreatureMode);
        var gui = _services.Screen.OpenWindow(kind == ItemKind ? ItemTemplate : CreatureTemplate, x, y, Message);
        if (gui is null)
        {
            return false;
        }
        GuiWindow = gui;
        world.ActionWindow.Window = _services.Screen.Canvas(gui);
        world.ActionWindow.FlushInput = _services.Screen.Input.FlushInput;
        if (kind == ItemKind)
        {
            SetState(ItemTake, (menu & TakeFlag) != 0 ? 0 : 1);
            SetState(ItemTalk, (menu & TalkFlag) != 0 ? 0 : 1);
            SetState(ItemUseButton, (menu & UseFlag) != 0 ? 0 : 1);
            GuiWindowCallbacks.SetBeforeControlsCallback(gui, _services.DrawItemPicture);
        }
        else
        {
            SetState(CreatureTake, (menu & TakeFlag) != 0 ? 0 : 1);
            SetState(CreatureTalk, (menu & TalkFlag) != 0 ? 0 : 1);
            SetState(CreatureUse, (menu & UseFlag) != 0 ? 0 : 1);
            GuiWindowCallbacks.SetBeforeControlsCallback(gui, _services.DrawCreaturePicture);
        }
        if (!CanDescribe(kind, index))
        {
            SetState(ItemCaption, 1);
        }
        gui.Controls.SetUserData(BodyControl, Handle);
        _services.Screen.Gui.ShowWindow(gui);
        var canvas = world.ActionWindow.Window!;
        if (kind == ItemKind)
        {
            _services.DrawItemPanel(canvas, index);
        }
        else
        {
            _services.DrawCreatureLook(canvas, handle);
        }
        world.ActionWindow.Target = handle;
        return true;
    }

    // whether the description button stays enabled: an item with a template whose class byte has neither flag
    private bool CanDescribe(ObjectKind kind, int index)
    {
        if (kind != ItemKind)
        {
            return false;
        }
        var template = (ushort)CombatRecords.Word(_world.CombatRecords.Item(index), CombatRecords.ItemType);
        if (template >= ObjectStore.NoObject)
        {
            return false;
        }
        var flags = _world.CombatRecords.Template(template)[CombatRecords.TypeClass];
        return (flags & TemplateHidden) == 0 && (flags & TemplateDescribed) == 0;
    }
}
