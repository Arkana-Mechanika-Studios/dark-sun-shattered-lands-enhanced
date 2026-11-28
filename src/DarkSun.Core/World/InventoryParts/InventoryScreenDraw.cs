using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>The parts of the character inventory screen the redraw of the whole screen works through.</summary>
/// <param name="Resources">where the BMP resources come from (the bitmap of the screen's bars)</param>
/// <param name="Money">the money bar</param>
/// <param name="Stats">the stats panel</param>
/// <param name="Frame">the frame and portrait of the selected member</param>
/// <param name="Panels">the pack and pouch panels, whose opened marker is drawn</param>
/// <param name="Portraits">the box a party member's portrait is drawn in</param>
/// <param name="ModeButton">the word that picks the pressed button of the lower row (DS 3781:489D64)</param>
/// <param name="SelectCursor">chooses the cursor image: the resource and its kind (<c>CursorSelector.Select</c>)</param>
// orig: the calls sub_74F5C exe 0x6BD9C makes: vm_resource_read, sub_786F3, sub_76BD2, sub_7669A / sub_766EF, sub_6678B, sub_70F54, sub_6C103
public sealed record InventoryScreenParts(IPieceBitmapResources Resources, MoneyBar Money, InventoryStatsPanel Stats, PartyPortraits Frame, ContainerPanels Panels,
    PortraitBox Portraits, Func<int> ModeButton, Action<int, int> SelectCursor);

/// <summary>The redraw of the whole character inventory screen: the bars, the money, the name, the four members' portraits, hit points and status, the cells and the cursor.</summary>
/// <param name="world">the world whose party and cells are drawn</param>
/// <param name="parts">the parts of the screen</param>
// orig: overlay 175 sub_74F5C exe 0x6BD9C (matched, matching/auto/ovl_175/sub_74f5c.c; checked against the disassembly); tests: InventoryScreenDrawTests
public sealed class InventoryScreenDraw(GameWorld world, InventoryScreenParts parts)
{
    /// <summary>The first control of the party strip's portraits, of the rows under them and of the rows of the status marks.</summary>
    public const int PortraitControl = PartyStripControls.FirstPortrait;
    public const int ModeRow = PartyStripControls.ModeRow;
    public const int MarkRow = PartyStripControls.MarkRow;

    /// <summary>The control that takes the name of the member, and the header that shows it.</summary>
    public const int NameBox = PartyStripControls.NameBox;
    public const int HeaderControl = PartyStripControls.Header;

    /// <summary>The mode of the window's colours.</summary>
    public const int InputMode = 4;

    private const int BarResource = 0x32C8;
    private const int RowHeight = 0x30;
    private const int SelectedColor = 0x2F;
    private const int OtherColor = 0x34;
    private const int PortraitX = 0xD;
    private const int PortraitY = 6;
    private const int HitPointsX = 0x1B;
    private const int HitPointsY = 0x26;
    private const int StatusX = 1;
    private const int StatusY = 0x2C;
    private const byte MarkedFlag = 0x20;
    private const int RegionCells = 6;
    private const int FirstPackCell = 36;
    private const int FirstPouchCell = 42;
    private const int NoCell = -1;
    private const int IconField = CombatRecords.ItemIcon;
    private const int InactiveText = 0x181E;
    private const int DefaultCursorKind = 1;
    private const int HeldCursorKind = 0;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly InventoryScreenParts _parts = parts ?? throw new ArgumentNullException(nameof(parts));

    private InventoryState State => _world.Inventory.State;

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>Draws the screen in the inventory window.</summary>
    /// <param name="window">the inventory window (DS:11A4)</param>
    /// <returns>0</returns>
    // orig: sub_74F5C (no arguments): the display hold (DS:0BB8); while DS:1A59 is zero the colours sub_29D26(4); the stats panel sub_786F3 while no secondary owner (DS:179C is 0x270F), else
    // sub_8AE3A (DS:542A, the owner) and sub_8B01D; the BMP 0x32C8 read (the bitmap pointer cleared first), drawn at (0x35, 3) frame 1 and, with DS:1A59 zero, at (0x2E, 0xA1) frame 3, then freed (a
    // bitmap that was not read calls sub_2932F); with DS:1A59 zero the money bar sub_76BD2; the name: the combat record at DS:11A0 plus 0x28 when the character record of the selected member
    // (3931:025B, DS:1661 + 0x47 * member) has its word +16 set, else the text DS:181E, put in the box 0xFA3 (sub_3D896) and the header 0x2C36 (sub_79238); for each member 0..3: with a character
    // (word +16): with DS:1A59 zero and bit 0x20 of the combat byte +33 the control 0x2C31 + member is set to 4; DS:326E is 0x34 for another member than the selected, 0x2F for it; with DS:1A59
    // zero the portrait sub_70F54 at (0xD, 0x30 * member + 6); the hit points sub_6E6BB at (0x1B, 0x30 * member + 0x26); the status sub_7AA7B (member, 1, 0x30 * member + 0x2C); without a
    // character the controls 0x2C24 + member (set to 1 then to 0), 0x2C2D + member and 0x2C31 + member (set to 1); then the control 0x2C24 + selected is set to 4 and 0x2C2D + 3781:489D64 to 4;
    // the frame of the portrait sub_7669A; the pack open (DS:5416): the marker sub_6678B(0x32CB) and for the cells 0x24..0x29 the frame sub_76DEB and, when DS:540C[cell] is not -1, the item sub_7702F;
    // the pouch open (DS:5418) the same with 0x32CA and 0x2A..0x2F; else the portrait sub_766EF; the cells sub_76775 (selected); the legal cells sub_76EE9 when an item is held (DS:17A0), else the
    // plain frames sub_76FE8; the colours sub_29D26(4); with an item held (sub_7BEE0) the icon word of the held item's first item (380:0044) is made when it is 0x270F (sub_7B837) and the cursor is
    // sub_6C103(sub_7BEF3(), 0), else sub_6C103(0x11771); sub_284FD(0) and sub_284BD(1)
    // C: the member is a signed int; the member's control ids are 16-bit sums sign-extended to longs; the combat byte +33 is tested as a byte
    // DIVERGENCE: the display hold counter (ds_clear_pair_and_increment_0bb8, sub_284BD), the free of the bitmap and sub_2932F are the host's. The combat record at DS:11A0 is the active actor's
    // (CharacterScreens.ActiveActor, set by the opener; the selected member's when none is set)
    // UNCERTAIN: that DS:11A0 stays the record of the member the screen was opened for while the selection moves (sub_76642 stores to DS:5404/5408 only)
    public int Draw(IWindowCanvas window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var refresh = _world.Screens.PortraitClickRunning;
        if (!refresh)
        {
            window.SetMode(InputMode);
        }
        if (State.SecondaryOwner == ObjectStore.NoObject)
        {
            _parts.Stats.Draw(window);
        }
        else
        {
            _world.SecondaryCells.Renumber(_world.SecondaryCells.OwnerCombatant, State.SecondaryOwner);
            _world.SecondaryCells.RedrawPanel();
        }
        if (_parts.Resources.Read(BarResource, false) is { } bars)
        {
            bars.Draw(0x35, 3, 1);
            if (!refresh)
            {
                bars.Draw(0x2E, 0xA1, 3);
            }
        }
        if (!refresh)
        {
            _parts.Money.Draw(window);
        }
        var records = _world.CombatRecords;
        var selected = State.SelectedActor;
        var name = CombatRecords.Word(records.Character(selected), CombatRecords.CharacterExternalId) != 0 ? Name(records) : Data.Text(InactiveText);
        window.SetTextBox(NameBox, name);
        _world.HudText.DrawHeader(window, HeaderControl, name);
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            Member(window, records, member, selected, refresh);
        }
        window.Controls.SetState(PortraitControl + selected, GuiButtonState.Press);
        window.Controls.SetState(ModeRow + _parts.ModeButton(), GuiButtonState.Press);
        _parts.Frame.DrawFrame();
        OpenRegion();
        _world.Inventory.RefreshCells(selected);
        if (State.HeldNode == NoCell)
        {
            _world.CellFrames.ResetFrames();
        }
        else
        {
            _world.CellFrames.MarkLegalCells();
        }
        window.SetMode(InputMode);
        Cursor(records);
        window.Refresh();
        return 0;
    }

    // the name of the member the screen was opened for
    private string Name(CombatRecords records)
    {
        var actor = _world.Screens.ActiveActor >= 0 ? _world.Screens.ActiveActor : State.SelectedActor;
        return GameText.CString(records.Combatant(actor).Slice(CombatRecords.NameOffset, CombatRecords.NameFieldLength));
    }

    // one member of the strip: its controls, portrait, hit points and status; an empty slot hides its controls
    private void Member(IWindowCanvas window, CombatRecords records, int member, int selected, bool refresh)
    {
        var controls = window.Controls;
        if (CombatRecords.Word(records.Character(member), CombatRecords.CharacterExternalId) == 0)
        {
            controls.SetState(PortraitControl + member, GuiButtonState.Disable);
            controls.SetState(PortraitControl + member, GuiButtonState.Enable);
            controls.SetState(ModeRow + member, GuiButtonState.Disable);
            controls.SetState(MarkRow + member, GuiButtonState.Disable);
            return;
        }
        var combat = records.Combatant(member);
        if (!(refresh || (combat[CombatRecords.Flags] & MarkedFlag) == 0))
        {
            controls.SetState(MarkRow + member, GuiButtonState.Press);
        }
        window.SetTextColor(selected != member ? OtherColor : SelectedColor);
        if (!refresh)
        {
            _parts.Portraits.Draw(combat, PortraitX, member * RowHeight + PortraitY);
        }
        new SheetNumbers(Data).HitPoints(window, records.Character(member), combat, HitPointsX, member * RowHeight + HitPointsY, GuiColor.Transparent);
        _world.StatusText.Draw(member, StatusX, member * RowHeight + StatusY);
    }

    // the open container's six cells, or the portrait of the member when there is none
    private void OpenRegion()
    {
        if (State.PackOpen)
        {
            Region(ContainerPanels.PackContainer, FirstPackCell);
        }
        else if (State.PouchOpen)
        {
            Region(ContainerPanels.PouchContainer, FirstPouchCell);
        }
        else
        {
            _parts.Frame.DrawPortrait();
        }
    }

    private void Region(int picture, int first)
    {
        _parts.Panels.DrawOpenedMarker(picture);
        for (var i = 0; i < RegionCells; i++)
        {
            _world.Inventory.DrawCell(first + i);
            if (State.CellMap[first + i] != NoCell)
            {
                _world.Inventory.DrawCellItem(first + i);
            }
        }
    }

    // the cursor: the held item's icon, or the pointer
    private void Cursor(CombatRecords records)
    {
        if (!_world.ItemTrade.HasHeldItem)
        {
            _parts.SelectCursor(GuiCursorResource.Default, DefaultCursorKind);
            return;
        }
        var held = _world.Containers.HeldFirstItem();
        var item = records.Item(held);
        if (CombatRecords.Word(item, IconField) == ObjectStore.NoObject)
        {
            CombatRecords.SetWord(item, IconField, _world.Containers.ItemIcon(held));
        }
        _parts.SelectCursor(_world.Containers.HeldIcon(), HeldCursorKind);
    }
}
