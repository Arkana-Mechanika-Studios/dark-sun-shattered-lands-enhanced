using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>What the inventory cells' callback works through.</summary>
/// <param name="Gui">the GUI manager, which shows the active window again</param>
/// <param name="Display">the display exchange</param>
/// <param name="Active">the window that is active (the pointer DS:11A4), or null</param>
/// <param name="Inventory">the inventory window (3B6A:003C), or null while it is not up</param>
/// <param name="SelectCursor">chooses the cursor image: the resource and its kind (<c>CursorSelector.Select</c>)</param>
/// <param name="SetInputMode">sets the input mode, which names the colours the interface paints with</param>
/// <param name="DrawStats">draws the panel of the member's numbers on the inventory window (<c>InventoryStatsPanel.Draw</c>)</param>
/// <param name="OpenContainer">opens the container held by the item in a cell, answering whether one opened (<c>ContainerPanels.Open</c>)</param>
// orig: the calls sub_75F08 exe 0x6CD48 makes: sub_364D8, sub_284FD, sub_6C103, sub_29D26, sub_786F3 (through 37B3), 41D5:0020 (sub_66777, ContainerPanels.OpenFromControl)
public sealed record CellCallbackServices(GuiManager Gui, IGuiDisplay Display, Func<GuiOpenWindow?> Active, Func<IWindowCanvas?> Inventory, Action<int, int> SelectCursor,
    Action<int> SetInputMode, Action<IWindowCanvas> DrawStats, Func<int, bool> OpenContainer);

/// <summary>
/// The callback of the cells of the character inventory (the controls from 0x2BD0 on): the pointer entering a cell draws its hover frame and names what the cell holds, leaving restores
/// its frame, a press clicks the cell and a right press opens the details of its item.
/// </summary>
/// <param name="world">the world whose inventory, held item and details the callback works on</param>
/// <param name="services">what the callback works through</param>
// orig: sub_75F08 exe 0x6CD48 (overlay 175, symbolic assembly read against the disassembly; the table at overlay offset 0x16EE: the actions 2, 4, 0x20, 0x40 and 0x80; far 4265:005C);
// the near callees are sub_7869C (CellRectangles.TryGet), sub_78112 (CharacterInventory.Validate), sub_772D1 (CharacterInventory.Message), sub_772EA (ItemHover.Describe), sub_77472
// (CharacterScreens.CellClick) and sub_7702F (CharacterInventory.DrawCellItem); tests: InventoryCellCallbackTests
public sealed class InventoryCellCallback(GameWorld world, CellCallbackServices services)
{
    /// <summary>The frames of the cells' frame set: the pressed look, the leave looks and the hover looks (a held item that the cell would take, or not).</summary>
    public const int PressedFrame = 3;
    public const int LeaveAcceptFrame = 4;
    public const int LeaveFrame = 5;
    public const int HoverFrame = 7;
    public const int HoverAcceptFrame = 8;

    // the width and height of the details window, less one
    private const int DetailsWidth = 0x92;
    private const int DetailsHeight = 0x43;

    // the cells: the first control, the first cell it stands for, and the ranges of the empty cells' help texts
    private const int FirstControl = 0x2BD0;
    private const int FirstCell = 4;
    private const int LastWornCell = 0x11;
    private const int PackFirstTextCell = 0x1E;
    private const int OtherTextCell = 0x24;
    private const int PouchTextCell = 0x2A;

    // the data segment: the texts of the empty cells
    private const int PouchText = 0x1845;
    private const int OtherText = 0x1849;
    private const int PackText = 0x184D;
    private const int CarriedText = 0x1853;

    private const int NoNode = -1;
    private const int IconField = CombatRecords.ItemIcon;
    private const int HeldCursorKind = 0;
    private const int DefaultCursorKind = 1;
    private const int SceneInputMode = 4;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly CellCallbackServices _services = services ?? throw new ArgumentNullException(nameof(services));

    private InventoryState State => _world.Inventory.State;

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private IPartyPresentation Presentation => _world.PartyPresentation;

    /// <summary>
    /// The cell callback. The cell is the control less 0x2BD0 plus 4 and its rectangle is read; then the action in word 2 decides: entering draws the hover frame (unless the item
    /// details cover the cell) and names the cell's item, or an empty cell; leaving restores the frame (unless the details cover the cell); the press clicks the cell once the cell is
    /// armed; the arming arms it; the right press opens the details of the cell's item, or the container it holds.
    /// </summary>
    /// <param name="message">the GUI message: the control in word 1 and the action in word 2</param>
    /// <returns>0</returns>
    // orig: sub_75F08 exe 0x6CD48: DI = control - 0x2BD0 + 4; sub_7869C (DI and the four words left, top, right, bottom); the action 2 (enter), 4 (leave), 0x20 (press), 0x40 (arm) or
    // 0x80 (right press), any other ends; every case ends with the answer 0
    // C: the rectangle comparisons are signed words, the details window's rectangle is its corner (the words +0x96 and +0x98) and 0x92 by 0x43 and a corner touching its edge is inside
    // DIVERGENCE: with no details window the original reads the rectangle from the memory at address 0 in the leave case (no test there), where a cell is taken as not covered; with
    // no inventory window the cell's rectangle is zeros; the call of sub_2932F (the free memory) in the press case, the hold counter and the hold of the display are the host's
    public int Message(GuiMessage message)
    {
        var cell = message.ControlId - FirstControl + FirstCell;
        var rectangle = default(GuiRectangle);
        if (_services.Inventory() is { } window)
        {
            CellRectangles.TryGet(window.Controls, cell, out rectangle);
        }
        switch (message[2])
        {
            case GuiPointerAction.Enter:
                Entered(cell, rectangle);
                break;
            case GuiPointerAction.Leave:
                Left(cell, rectangle);
                break;
            case GuiPointerAction.Press:
                _world.SpellWindow.GroupPictureArmed = true;
                break;
            case GuiPointerAction.Release:
                Pressed(message, cell, rectangle);
                break;
            case GuiPointerAction.RightRelease:
                RightPressed(message, cell, rectangle);
                break;
        }
        return 0;
    }

    // whether a point lies in the item details window
    private bool InDetails(int x, int y)
    {
        var (left, top) = _world.ItemUse.DetailsPosition;
        return left <= x && left + DetailsWidth >= x && top <= y && top + DetailsHeight >= y;
    }

    // whether the item details cover one of the four corners of a rectangle
    private bool Covered(GuiRectangle r) =>
        _world.ItemUse.DetailsOpen && (InDetails(r.Left, r.Top) || InDetails(r.Left, r.Bottom) || InDetails(r.Right, r.Top) || InDetails(r.Right, r.Bottom));

    // the item the cursor holds (the held graph's node DS:17A0), or -1 when the cursor holds none
    private bool HoldsItem => State.HeldNode != NoNode;

    private int HeldItem => new ContentEntry(State.HeldGraph, State.HeldNode).Index;

    // whether the held item can go into the cell
    private bool Accepts(int cell) => _world.Inventory.Validate(HeldItem, cell, 0) != 0;

    private void Entered(int cell, GuiRectangle r)
    {
        if (!Covered(r))
        {
            var look = HoldsItem && Accepts(cell) ? HoverAcceptFrame : HoverFrame;
            Presentation.DrawSlotFrame(r.Left, r.Top, look);
        }
        if (State.CellMap[cell] != NoNode)
        {
            _world.ItemHover.Describe(cell);
            return;
        }
        _world.Inventory.Presentation.Message(EmptyCellText(cell));
    }

    // the text of an empty cell: the closed containers' and the pack's and pouch's cells have their own, a worn cell its name
    private string EmptyCellText(int cell)
    {
        if (cell >= PouchTextCell)
        {
            return Data.Text(PouchText);
        }
        if (cell >= OtherTextCell)
        {
            return Data.Text(OtherText);
        }
        if (cell > PackFirstTextCell)
        {
            return Data.Text(PackText);
        }
        if (cell > LastWornCell)
        {
            return Data.Text(CarriedText);
        }
        return _world.Inventory.Tables?.CellName(cell) ?? throw new InvalidOperationException("The inventory tables are not loaded (LoadExecutableTables).");
    }

    private void Left(int cell, GuiRectangle r)
    {
        if (Covered(r))
        {
            return;
        }
        Presentation.DrawSlotFrame(r.Left, r.Top, HoldsItem && Accepts(cell) ? LeaveAcceptFrame : LeaveFrame);
    }

    // the frame set's frame at a point, drawn without the display being exchanged (gfx_draw_bitmap_checked)
    private void Blit(GuiRectangle r, int frame)
    {
        if (_world.ScreenWindow.Frames is { } frames)
        {
            Presentation.DrawBitmap(frames, r.Left, r.Top, frame, present: false);
        }
    }

    // the item details are closed and the active window shown again
    private void CloseDetails()
    {
        if (_world.ItemUse.DetailsOpen)
        {
            _world.ItemUse.CloseDetails();
            if (_services.Active() is { } window)
            {
                _services.Gui.ShowWindow(window);
            }
        }
    }

    private void Pressed(GuiMessage message, int cell, GuiRectangle r)
    {
        if (!_world.SpellWindow.GroupPictureArmed)
        {
            return;
        }
        CloseDetails();
        Blit(r, PressedFrame);
        _services.Display.Present();
        _world.Screens.CellClick(message.ControlId, message[2], 0);
        if (_services.Inventory() is not { } window)
        {
            return;
        }
        if (_world.Screens.CellOperated)
        {
            FollowHeld();
        }
        if (_world.ItemHover.SecondaryGraph is null)
        {
            _services.DrawStats(window);
        }
        if (HoldsItem)
        {
            Blit(r, Accepts(cell) ? HoverAcceptFrame : HoverFrame);
        }
        _services.Display.Present();
    }

    // the cursor and the cells' frames follow what the cursor holds once a cell operation is done: the held item's icon and the frames of the cells that take it, or the
    // arrow and the plain frames
    // orig: sub_77472 exe 0x6E2B2, link 07D5..081C: DS:17A0 not -1: sub_6C103(the held item's icon word +0x0C, 0) and sub_76EE9 (through 1FA9); else
    // sub_6C103(0x11771) and sub_76FE8 (through 20A8); then sub_284FD(1)
    // DIVERGENCE: the cell's own redraw before it (link 0783..07D2: its empty-cell bitmap and sub_7702F) is the rebuild's; the icon word is made first when it is
    // still 0x270F, as the right press and the screen's draw do
    private void FollowHeld()
    {
        if (HoldsItem)
        {
            var record = _world.CombatRecords.Item(HeldItem);
            if ((ushort)CombatRecords.Word(record, IconField) == ObjectStore.NoObject)
            {
                CombatRecords.SetWord(record, IconField, _world.Containers.ItemIcon(HeldItem));
            }
            _services.SelectCursor(_world.Containers.HeldIcon(), HeldCursorKind);
            _world.CellFrames.MarkLegalCells();
        }
        else
        {
            _services.SelectCursor(GuiCursorResource.Default, DefaultCursorKind);
            _world.CellFrames.ResetFrames();
        }
    }

    private void RightPressed(GuiMessage message, int cell, GuiRectangle r)
    {
        var occupied = State.CellMap[cell] != NoNode;
        var item = occupied ? new ContentEntry(State.CharacterGraphs[State.SelectedActor], State.CellMap[cell]).Index : 0;
        CloseDetails();
        Blit(r, PressedFrame);
        if (occupied)
        {
            _world.Inventory.DrawCellItem(cell);
        }
        _services.Display.Present();
        var opened = _services.OpenContainer(cell);
        Blit(r, cell <= LastWornCell && !occupied ? cell + FirstNamedFrame : 0);
        if (!occupied)
        {
            Finish();
            return;
        }
        _world.Inventory.DrawCellItem(cell);
        if (opened)
        {
            Finish();
            return;
        }
        var template = (ushort)CombatRecords.Word(_world.CombatRecords.Item(item), CombatRecords.ItemType);
        _world.ItemUse.OpenDetails(item, r.Left, r.Top, Usable(template) ? 1 : 0);
        if (_world.ItemTrade.HasHeldItem)
        {
            var held = _world.Contents.Gather(State.HeldOwner, State.HeldGraph)[0].Index;
            var record = _world.CombatRecords.Item(held);
            if ((ushort)CombatRecords.Word(record, IconField) == ObjectStore.NoObject)
            {
                CombatRecords.SetWord(record, IconField, _world.Containers.ItemIcon(held));
            }
            _services.SelectCursor(_world.Containers.HeldIcon(), HeldCursorKind);
        }
        Finish();
    }

    // the frames of an empty worn cell after a right press are the leave looks from the cell's number up
    private const int FirstNamedFrame = 5;

    // the input mode of the scene is put back and the display exchanged
    private void Finish()
    {
        _services.SetInputMode(SceneInputMode);
        _services.Display.Present();
    }

    // whether the item's details may offer its use: never with a second owner open; for the leader, or out of combat, an item with no template or one whose class mask meets the member's
    private bool Usable(int template)
    {
        if (State.SecondaryOwner != ObjectStore.NoObject)
        {
            return false;
        }
        if (State.SelectedActor != _world.Registers.SelectedActor && _world.Registers.Mode != 0)
        {
            return false;
        }
        if (template >= ObjectStore.NoObject)
        {
            return true;
        }
        var classes = CombatRecords.Word(_world.CombatRecords.Template(template), ClassMaskField);
        return (classes & CombatRecords.Word(_world.CombatRecords.Character(State.SelectedActor), MemberMaskField)) != 0;
    }

    private const int ClassMaskField = 0x10;
    private const int MemberMaskField = 0x12;
}
