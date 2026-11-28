using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The panel of the four party members that the effect screen, the spell and psionic screen and the statistics screen draw: for each slot with a character its portrait, hit points,
/// status and psionic points at the slot's place, for each empty slot its controls hidden, then the name of the selected member.
/// </summary>
/// <param name="world">the world whose party the panel shows</param>
/// <param name="portraits">the box a member's portrait is drawn in</param>
// orig: the loop that overlay 187 sub_86440, overlay 198 sub_8F280 and overlay 199 sub_910B0 (EffectScreenDraw, SpellScreenDraw, StatisticsDraw) all open with (the same code three times; the statistics
// screen's window is 40DE:0000 where the others' is DS:11A4); the callees are sub_70F54 (PortraitBox.Draw), sub_6E6BB / sub_6E73D (SheetNumbers), sub_7AA7B (StatusText.Draw), sub_3A8EA
// (GuiControls.SetState), sub_3D896 (SetTextBox) and sub_79238 (HudText.DrawHeader); tests: PartyPanelTests
public sealed class PartyPanel(GameWorld world, PortraitBox portraits)
{
    /// <summary>The place of a slot's cell: the columns of the odd and even slots, the rows of the upper and lower pair.</summary>
    public const int OddColumn = 105;
    public const int EvenColumn = 54;
    public const int LowerRow = 90;
    public const int UpperRow = 30;

    /// <summary>The first control of the portraits, of the rows under them and of the marks.</summary>
    public const int PortraitControl = PartyStripControls.FirstPortrait;
    public const int ModeRow = PartyStripControls.ModeRow;
    public const int MarkRow = PartyStripControls.MarkRow;

    /// <summary>The control that takes the name of the member, and the header that shows it.</summary>
    public const int NameBox = PartyStripControls.NameBox;
    public const int HeaderControl = PartyStripControls.Header;

    /// <summary>The colours the panel's texts are drawn in: another member than the selected, the psionic points, and the one the panel leaves.</summary>
    public const int OtherColor = 0x34;
    public const int PointsColor = 0x27;
    public const int PanelColor = 0x2F;

    private const int PortraitDown = 0xA;
    private const int HitPointsRight = 0xD;
    private const int HitPointsDown = 0x21;
    private const int StatusLeft = 0xD;
    private const int StatusDown = 0x2F;
    private const int PointsDown = 0x28;
    private const byte MarkedFlag = 0x20;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly PortraitBox _portraits = portraits ?? throw new ArgumentNullException(nameof(portraits));

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>The upper left corner of a slot's cell.</summary>
    // orig: (slot & 1 ? 105 : 54, slot > 1 ? 90 : 30), in the signed compares and tests of the code
    public static (int X, int Y) Cell(int slot) => ((slot & 1) != 0 ? OddColumn : EvenColumn, slot > 1 ? LowerRow : UpperRow);

    /// <summary>Draws the four slots.</summary>
    /// <param name="window">the screen's window</param>
    // orig: for slot 0 to 3: a character record (DS:1661 + 0x47 * slot) with its word +16 set: the mark control (MarkRow + slot) is set to 4 when bit 0x20 of the combat byte +33 (DS:1665 + 0x3A *
    // slot) is set; DS:326E becomes 0x34 unless the slot is the selected member (3931:025B); the portrait sub_70F54 at (x, y + 0xA); the hit points sub_6E6BB centred on x + 0xD at y + 0x21;
    // the status sub_7AA7B (slot, x - 0xD, y + 0x2F); DS:326E = 0x27; the psionic points sub_6E73D centred on x + 0xD at y + 0x28; DS:326E = 0x2F. A slot without a character sets the controls
    // 0x2C24 + slot (to 1 then to 0), 0x2C2D + slot and 0x2C31 + slot (to 1)
    // C: the colour of the selected member is whatever DS:326E held before (the first slot's is the screen's, the later slots' the 0x2F the slot before left)
    // DIVERGENCE: the hit points' transparent colour is the byte DS:1A58, which holds 0xFF (see InventoryStatsPanel)
    public void DrawMembers(IWindowCanvas window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var records = _world.CombatRecords;
        var selected = _world.Inventory.State.SelectedActor;
        var numbers = new SheetNumbers(Data);
        for (var slot = 0; slot < PartyRoster.Size; slot++)
        {
            var controls = window.Controls;
            if (CombatRecords.Word(records.Character(slot), CombatRecords.CharacterExternalId) == 0)
            {
                controls.SetState(PortraitControl + slot, GuiButtonState.Disable);
                controls.SetState(PortraitControl + slot, GuiButtonState.Enable);
                controls.SetState(ModeRow + slot, GuiButtonState.Disable);
                controls.SetState(MarkRow + slot, GuiButtonState.Disable);
                continue;
            }
            var combat = records.Combatant(slot);
            var character = records.Character(slot);
            if ((combat[CombatRecords.Flags] & MarkedFlag) != 0)
            {
                controls.SetState(MarkRow + slot, GuiButtonState.Press);
            }
            if (selected != slot)
            {
                window.SetTextColor(OtherColor);
            }
            var (x, y) = Cell(slot);
            _portraits.Draw(combat, x, y + PortraitDown);
            numbers.HitPoints(window, character, combat, x + HitPointsRight, y + HitPointsDown, GuiColor.Transparent);
            _world.StatusText.Draw(slot, x - StatusLeft, y + StatusDown);
            window.SetTextColor(PointsColor);
            numbers.PsionicPoints(window, character, combat, x + HitPointsRight, y + PointsDown, GuiColor.Transparent);
            window.SetTextColor(PanelColor);
        }
    }

    /// <summary>Puts the name of the selected member in the window's name box and header, or the inactive text for a slot with no character.</summary>
    /// <param name="window">the screen's window</param>
    /// <param name="inactiveText">the data-segment offset of the text of a slot with no character: each draw has a copy of its own (DS:230E, DS:312F, DS:3378)</param>
    // orig: the end of the three draws: the character record of 3931:025B with its word +16 set gives the name at the combat record's +0x28, else the text at the offset; sub_3D896 (window,
    // 0xFA3, the name) and sub_79238 (window, 0x2C36, the name)
    public void DrawName(IWindowCanvas window, int inactiveText)
    {
        ArgumentNullException.ThrowIfNull(window);
        var records = _world.CombatRecords;
        var selected = _world.Inventory.State.SelectedActor;
        var name = CombatRecords.Word(records.Character(selected), CombatRecords.CharacterExternalId) != 0
            ? GameText.CString(records.Combatant(selected).Slice(CombatRecords.NameOffset, CombatRecords.NameFieldLength))
            : Data.Text(inactiveText);
        window.SetTextBox(NameBox, name);
        _world.HudText.DrawHeader(window, HeaderControl, name);
    }
}
