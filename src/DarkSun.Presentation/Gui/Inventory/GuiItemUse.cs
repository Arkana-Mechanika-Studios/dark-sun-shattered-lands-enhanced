using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>
/// What the item use shows and closes on the GUI stack: the item details window (WIND 0x3C8E) and the item description window (0x3C8F) over the character screens, the buttons of the
/// details, the prompt cursor, the message line, and the screens an item use ends. The windows are the stack's, the contents the Core's <see cref="ItemDetailsPanel"/> and
/// <see cref="ItemDescription"/> over <see cref="GuiItemDetailsHost"/>.
/// </summary>
// orig: sub_91FC0 exe 0x8AEE0 (the details window made: sub_6BCD2(0x3C8E, ...) with the callback sub_92390, the buttons 0x3BC9 and 0x3BC8 set by sub_3A8EA), sub_92316 exe 0x8B236 (the window freed),
// sub_93498 exe 0x8C3B8 (the redraw hook) and sub_936B6 exe 0x8C5D6 (the background hook) of overlay 200, sub_936D6 exe 0x8C5F6 (the description), sub_6C103 (the prompt cursor), sub_5FCAE (the
// message line), sub_75780 / sub_9199B (the screens' closers); tests: GuiCharacterScreensTests
// DIVERGENCE: which of the window's hooks the original
// installs for sub_936B6 and sub_93498 was not traced: they are the before- and after-controls hooks here, as the inventory window's are. The description window closes with the
// details' art control as the original's callback does not reach it (its callback closes the details); Escape closes it in the host
internal sealed class GuiItemUse : IItemUsePresentation, IItemUseScreens
{
    private const int DetailsTemplate = 0x3C8E;
    private const int ContainerTemplate = 0x34BD;
    private const uint ContainerCellHandle = 0x5B1DC;
    private const uint ContainerWindowHandle = 0x5BB18;
    private const int ContainerCellMask = 0x10066;
    private const int FirstContainerCell = 0x2BCD;
    private const int ContainerCells = 6;
    private const int ContainerBackdrop = 13008;
    private const int ItemIconField = 12;
    private const int BoxSize = 16;
    private const int DetailsMask = 0xE0;

    private readonly GuiStack _stack;
    private readonly GuiInventoryKit _kit;
    private readonly GameWorld _world;
    private readonly GuiCharacterScreens _screens;
    private readonly GuiInventoryPresentation _presentation;
    private readonly GuiItemDetailsHost _host;
    private readonly ItemDetailsPanel _panel;
    private GuiOpenWindow? _details;
    private GuiOpenWindow? _description;
    private GuiOpenWindow? _container;

    public GuiItemUse(GuiCharacterScreens screens, GuiStack stack, GameWorld world, GuiInventoryPresentation presentation)
    {
        _screens = screens;
        _stack = stack;
        _kit = stack.Inventory;
        _world = world;
        _presentation = presentation;
        _host = _kit.Details(world);
        _panel = new ItemDetailsPanel(world, _host) { Pieces = _kit.Pieces };
        // orig: the user field of the container's cells designates sub_6549C exe 0x5B1DC; its details position is the cell's corner
        _kit.Handles.Register(ContainerCellHandle, message => world.Containers.Callback(message.ControlId, message[2], CellCorner(message.ControlId).X, CellCorner(message.ControlId).Y));
        // orig: the exit area 0x3391 designates the window's own callback sub_65DD8 exe 0x5BB18 (41D5:0052): its press arms the close, its release closes the container
        _kit.Handles.Register(ContainerWindowHandle, message => world.ContainerWindow.Callback(Words(message)));
    }

    /// <summary>The six-cell container's window, or null.</summary>
    public GuiOpenWindow? Container => _container;

    private (int X, int Y) CellCorner(int control) =>
        _container?.Controls.Find(GuiControlTag.Apfm, control) is { } cell ? (_container.X + cell.Left, _container.Y + cell.Top) : (0, 0);

    /// <summary>The details window, or null.</summary>
    public GuiOpenWindow? Details => _details;

    /// <summary>The description window, or null.</summary>
    public GuiOpenWindow? Description => _description;

    /// <inheritdoc />
    // orig: sub_91FC0 exe 0x8AEE0 (asm 66..90): x = 4211:00B6 (PopupPlacement.Horizontal(x, 0x12, 0x6F)), y = 4211:00B1 (Vertical(y, 0x12, 0x43)), a y of 0x75 or more
    // becomes 0x61; the input mode 6 (sub_29D26); then the window 0x3C8E at (x, y)
    // UNCERTAIN: the call 4281:0025(item) before the placement (an entry of overlay 177 not yet mapped) is not made
    public void OpenDetailsWindow(int item, int x, int y)
    {
        CloseDetailsWindow();
        var left = PopupPlacement.Horizontal(x, DetailsAnchor, DetailsWidth);
        var top = PopupPlacement.Vertical(y, DetailsAnchor, DetailsHeight);
        if (top >= DetailsLowest)
        {
            top = DetailsLowTop;
        }
        _stack.SetInputMode(DetailsInputMode);
        var window = _stack.OpenWindow(DetailsTemplate, left, top, message => _world.ItemUse.DetailsCallback(Words(message)));
        if (window is null)
        {
            return;
        }
        _details = window;
        var canvas = _kit.Canvas(window);
        window.BeforeControlsCallback = shown => _panel.DrawBackground(_kit.Canvas(shown));
        window.AfterControlsCallback = shown => _panel.Redraw(_kit.Canvas(shown));
        GuiControls.SetControlData(window.Controls, ItemUse.ArtControl, GuiItemDetailsHost.DetailsHandle, DetailsMask);
        _stack.Manager.ShowWindow(window);
        canvas.Refresh();
    }

    private const int DetailsAnchor = 0x12;
    private const int DetailsWidth = 0x6F;
    private const int DetailsHeight = 0x43;
    private const int DetailsLowest = 0x75;
    private const int DetailsLowTop = 0x61;
    private const int DetailsInputMode = 6;
    private const int InventoryInputMode = 4;

    /// <inheritdoc />
    // orig: sub_92316 exe 0x8B236 (matched): with the character inventory's window (DS:11A4) the input mode goes back to 4 (sub_29D26) before the window is shown again
    public void CloseDetailsWindow()
    {
        if (_details is { } window)
        {
            _details = null;
            _stack.Manager.CloseWindow(window);
            if (_screens.Window is not null)
            {
                _stack.SetInputMode(InventoryInputMode);
            }
            ShowScreen();
        }
    }

    /// <inheritdoc />
    public bool DescriptionOpen => _description is not null;

    /// <summary>Closes the description window.</summary>
    public void CloseDescription()
    {
        if (_description is { } window)
        {
            _description = null;
            _stack.Manager.CloseWindow(window);
            ShowScreen();
        }
    }

    // orig: sub_92316 exe 0x8B236: the character inventory's window is redrawn when the details close; the window below becomes the active one again
    private void ShowScreen()
    {
        if (_screens.Window is { } screen && _details is null && _description is null)
        {
            _stack.Manager.ShowWindow(screen);
        }
    }

    /// <inheritdoc />
    // orig: sub_6529C exe 0x5AFDC: the window 0x34BD with the controls 0x2BCD..0x2BD2 (the window callback sub_65DD8, the cells' handle sub_6549C), placed by ContainerPlace
    // orig: the backdrop BMP 13008 behind the cells is the original's: the screen witness of oracle/contracts/sweeps/screens/cr16-screen-container-x2 (chest 245
    // opened over the arena) shows the window equal to it outside the cells' one-pixel rings (its hooks 41D5:002A / 007A are still not mapped)
    public void OpenContainerWindow(int owner)
    {
        CloseContainerWindow();
        var (x, y) = ContainerPlace();
        var window = _stack.OpenWindow(ContainerTemplate, x, y, message => _world.ContainerWindow.Callback(Words(message)));
        if (window is null)
        {
            return;
        }
        _container = window;
        for (var control = FirstContainerCell; control < FirstContainerCell + ContainerCells; control++)
        {
            GuiControls.SetControlData(window.Controls, control, ContainerCellHandle, ContainerCellMask);
        }
        // orig: sub_6529C's sub_3B1F6(window, 0x3391, 41D5:0052): without it a click on the window reaches nothing and the container cannot be closed (play-test 2026-11-20)
        window.Controls.SetUserData(ContainerWindow.ExitControl, ContainerWindowHandle);
        window.BeforeControlsCallback = shown =>
        {
            _kit.DrawPicture(ContainerBackdrop, 0, shown.X, shown.Y);
            return 0;
        };
        window.AfterControlsCallback = shown => DrawContainerCells(shown);
        _stack.Manager.ShowWindow(window);
    }

    // orig: sub_6529C exe 0x5AFDC: when the UI actor DS:4979 is inside the view (sub_2587A: its cached place, unsigned, strictly inside the 0x140 by 0xC8 window at DS:1178 / 117A),
    // x = 4211:00B6 (its sprite x less the view's x, the half width byte +0x12, 0x8C) and y = 4211:00B1 (its sprite y less the view's y, the half height byte +0x13, 0x5A); else (0x59, 0x36)
    private (int X, int Y) ContainerPlace()
    {
        var actor = _world.Engine.Input.CursorSource;
        var view = _world.Engine.View;
        if ((uint)actor >= ActorTable.Capacity)
        {
            return (ContainerDefaultX, ContainerDefaultY);
        }
        var (cachedX, cachedY) = _world.Actors.CachedPosition(actor);
        var (viewX, viewY) = ((ushort)view.X, (ushort)view.Y);
        if ((ushort)cachedX <= viewX || (ushort)(viewX + ViewWidth) <= (ushort)cachedX || (ushort)cachedY <= viewY || (ushort)(viewY + ViewHeight) <= (ushort)cachedY)
        {
            return (ContainerDefaultX, ContainerDefaultY);
        }
        var (spriteX, spriteY) = _world.Actors.SpriteOrigin(actor);
        var (halfWidth, halfHeight) = _world.Actors.BitmapSize(actor);
        return (PopupPlacement.Horizontal((short)(spriteX - view.X), halfWidth, ContainerPlaceWidth), PopupPlacement.Vertical((short)(spriteY - view.Y), halfHeight, ContainerPlaceHeight));
    }

    private const int ContainerDefaultX = 0x59;
    private const int ContainerDefaultY = 0x36;
    private const int ContainerPlaceWidth = 0x8C;
    private const int ContainerPlaceHeight = 0x5A;
    private const int ViewWidth = 0x140;
    private const int ViewHeight = 0xC8;

    /// <inheritdoc />
    public void CloseContainerWindow()
    {
        if (_container is { } window)
        {
            _container = null;
            _stack.Manager.CloseWindow(window);
            ShowScreen();
        }
    }

    /// <inheritdoc />
    public void RedrawContainer()
    {
        if (_container is { } window)
        {
            _stack.Manager.ShowWindow(window);
        }
    }

    // orig: the cells' frame is frame 2 of the frame set (the slot frame of the spell panels), not the inventory's frame 0: the screen witness of
    // oracle/contracts/sweeps/screens/cr16-screen-container-x2 differed only in the six 18 x 18 rings (68 pixels each) with frame 0, and is equal there with frame 2
    private const int ContainerCellFrame = 2;

    // the six cells: the frame of the frame set and the item's icon, as the inventory's cells are drawn (sub_76DEB, sub_7702F)
    // DIVERGENCE: the cells' drawing of overlay 158 (sub_659CC's draw, sub_65B79's redraw) was not traced; they are drawn as the character inventory's cells are

    private int DrawContainerCells(GuiOpenWindow window)
    {
        var state = _world.Inventory.State;
        var contents = _world.Contents.Gather(state.SixCellOwner, state.SixCellGraph);
        for (var cell = 0; cell < ContainerCells; cell++)
        {
            if (window.Controls.Find(GuiControlTag.Apfm, FirstContainerCell + cell) is not { } control)
            {
                continue;
            }
            var (left, top) = (window.X + control.Left, window.Y + control.Top);
            _kit.Pieces.Draw(GuiInventoryPresentation.FrameSet, left, top, ContainerCellFrame);
            if (state.SixCellNodes[cell] < 0 || state.SixCellNodes[cell] >= contents.Count)
            {
                continue;
            }
            // C: the icon word is only read here. sub_659CC exe 0x5B70C stores sub_7B837(item) in a word that is 0, but only the rebuild sub_65B79 calls it
            // (ContainerInventory.Rebuild's DrawIcon, run before its redraw). This draw also runs when OpenContainerWindow shows the window, before the
            // rebuild, while DS:4956 still holds the last container's nodes. A store here would fill an item no cell holds (cr12-s3-container: the
            // original leaves item 155's word 0)
            var icon = (ushort)DarkSun.Core.World.Combat.CombatRecords.Word(_world.CombatRecords.Item(contents[state.SixCellNodes[cell]].Index), ItemIconField);
            if (icon == 0 || icon == ObjectStore.NoObject || _kit.Resources.ReadBitmap(icon, false) is not { } picture)
            {
                continue;
            }
            var (width, height) = (picture.Width(0), picture.Height(0));
            var drawing = _stack.Drawing;
            if (width <= BoxSize && height <= BoxSize)
            {
                drawing.DrawBitmap(_kit.Page, (short)(left + ((BoxSize - width) >> 1) + 1), (short)(top + ((BoxSize - height) >> 1) + 1), 0, picture.Bitmap, 0);
            }
            else if (drawing.CreateSubSurface(_kit.Page, left + 1, top + 1, left + BoxSize, top + BoxSize) is var surface and >= 0)
            {
                drawing.DrawBitmap(surface, left + 1, top + 1, 0, picture.Bitmap, 0);
                drawing.DeleteSurface(surface);
            }
        }
        return 0;
    }

    /// <inheritdoc />
    // orig: sub_3A8EA exe 0x2FCEA: the state is set (0 enables, 1 dims) and a shown window draws the button again
    public void SetDetailsButton(int control, bool enabled)
    {
        if (_details is not { } window || window.Controls.SetState(control, enabled ? GuiButtonState.Enable : GuiButtonState.Disable) != 0)
        {
            return;
        }
        _stack.RedrawShownButton(window, control);
    }

    /// <inheritdoc />
    public void RedrawDetails(bool alternateDisplay)
    {
        if (_details is { } window)
        {
            _stack.Manager.ShowWindow(window);
        }
    }

    /// <inheritdoc />
    // orig: sub_936D6 exe 0x8C5F6 (ItemDescription.Show)
    public void DescribeItem(int counter)
    {
        CloseDescription();
        var shown = new ItemDescription(_world, _host);
        shown.Show(counter);
        _description = (shown.Window as GuiWindowCanvas)?.Window;
    }

    /// <inheritdoc />
    // orig: sub_6C103 exe 0x625B3: the cursor of a resource id (the flag selects the kind)
    public void SetPrompt(int id, int flag) => _stack.CursorImages.Select(id, flag);

    /// <inheritdoc />
    public void Message(string text) => _presentation.Message(text);

    /// <inheritdoc />
    // orig: sub_9199B exe 0x8A75B (the statistics' closer) with the window freed
    public void CloseStatistics()
    {
        if (_screens.Screen == CharacterScreen.Statistics)
        {
            _screens.Close();
        }
    }

    /// <inheritdoc />
    // orig: sub_75780 exe 0x6C5C0 (the inventory's closer) with the window freed
    public void CloseInventory()
    {
        if (_screens.Screen == CharacterScreen.Inventory)
        {
            _screens.Close();
        }
    }

    /// <inheritdoc />
    public void RefreshInventory(int actor)
    {
        if (_screens.Screen == CharacterScreen.Inventory)
        {
            _world.Inventory.SelectActor((short)actor);
            _screens.Refresh();
        }
    }

    private static short[] Words(GuiMessage message) => [.. message.ToArray().Select(word => (short)word)];
}
