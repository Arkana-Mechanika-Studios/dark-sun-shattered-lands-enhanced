using DarkSun.Core.Frontend;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>The stats panel at the right of the character inventory window: the six ability scores, the psionic points, the armour class and the attack lines of the selected member.</summary>
// orig: overlay 175 sub_786F3 exe 0x6F533 (matched C); tests: InventoryStatsPanelTests
public sealed class InventoryStatsPanel(GameWorld world, PieceBitmaps pieces)
{
    /// <summary>The two controls (the container's page buttons) the panel hides.</summary>
    public const int FirstHiddenControl = 0x33F7;
    public const int SecondHiddenControl = 0x33F8;

    /// <summary>The text colour the panel sets for itself (DS:326E).</summary>
    public const int PanelTextColor = 0x2F;

    private const int PanelPicture = 2;
    private const int PanelPictureX = 0xE9;
    private const int PanelPictureY = 4;
    private const int LabelsX = 0xEC;
    private const int LabelsY = 0x35;
    private const int ScoreX = 0x104;
    private const int RowHeight = 7;
    private const int Abilities = 6;
    private const int PsionicLabelY = 0x63;
    private const int PsionicCentreX = 0x119;
    private const int ArmourY = 0x71;
    private const int AttacksY = 0x78;
    private const int ScoreFormat = 0x1A43;
    private const int PsionicLabelFormat = 0x1A4C;

    private readonly PieceBitmaps _pieces = pieces ?? throw new ArgumentNullException(nameof(pieces));

    /// <summary>The world whose selected member is shown.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Draws the panel for the selected member: the two page buttons are hidden and the panel's picture drawn; a member with no character stops there. Else
    /// the text colour becomes <see cref="PanelTextColor"/>, then the ability labels, the six scores, the "PSI:" label with the psionic points, the armour class
    /// and the attack lines are drawn.
    /// </summary>
    /// <param name="window">the inventory window (DS:11A4, whose controls are 3B6A:003C)</param>
    // orig: sub_786F3 exe 0x6F533 (no arguments; the window DS:11A4, the control window 3B6A:003C, the member 3931:025B): sub_3A8EA (GuiControls.SetState) of the two
    // buttons (the constants below) with 1; sub_7BC93 (PieceBitmaps.Draw) of picture 2 at (0xE9, 4); the character record DS:1661 + 0x47 * member word +16 zero ends it; DS:326E = 0x2F;
    // sub_6EB6F (SheetNames.AbilityLabels) at (0xEC, 0x35); for row 0 to 5 window_format_text at (0x104, 7 * row + 0x35) of the format DS:1A43 ("%C%C%C%d") with
    // 0, 0xFF, 0xFE, DS:326E, 0x14, DS:3270 and the signed byte +34 + row of the combat record DS:1665 + 0x3A * member; window_format_text at (0xEC, 0x63) of the
    // format DS:1A4C ("%C%C%CPSI:") with the same colours; sub_6E73D (SheetNumbers.PsionicPoints) centred at (0x119, 0x63); sub_6E7C0 (SheetNumbers.ArmourClass) at
    // (0xEC, 0x71) of sub_633F3 (CombatRules.ArmorClass) of the member against itself with no flank; sub_7B39C (AttackLines.Draw) at (0xEC, 0x78) in DS:326E and DS:3270
    // C: the score is a signed byte widened to an int; the rows are 16-bit ints
    // C: sub_6E6BB reads the transparent font colour from the byte DS:1A58, which holds 0xFF in the executable's image and is set to 0xFF by creation; nothing else
    // in the ported code writes it, so 0xFF is passed
    // DIVERGENCE: the control window and the draw window are the same inventory window here (both belong to the screen's opener)
    public void Draw(IWindowCanvas window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.Controls.SetState(FirstHiddenControl, GuiButtonState.Disable);
        window.Controls.SetState(SecondHiddenControl, GuiButtonState.Disable);
        _pieces.Draw(PanelPicture, PanelPictureX, PanelPictureY, 0);
        var member = World.Inventory.State.SelectedActor;
        var records = World.CombatRecords;
        var character = records.Character(member);
        if (CombatRecords.Word(character, CombatRecords.CharacterExternalId) == 0)
        {
            return;
        }
        window.SetTextColor(PanelTextColor);
        new SheetNames(Data).AbilityLabels(window, LabelsX, LabelsY);
        var combat = records.Combatant(member);
        for (var row = 0; row < Abilities; row++)
        {
            window.FormatText(ScoreX, (short)(row * RowHeight + LabelsY), Data.Text(ScoreFormat), 0, GuiColor.Transparent, GuiColor.Font, window.TextColor, GuiColor.FontShade,
                window.ShadeColor, (int)(sbyte)combat[CombatRecords.Abilities + row]);
        }
        window.FormatText(LabelsX, PsionicLabelY, Data.Text(PsionicLabelFormat), 0, GuiColor.Transparent, GuiColor.Font, window.TextColor, GuiColor.FontShade, window.ShadeColor);
        var numbers = new SheetNumbers(Data);
        numbers.PsionicPoints(window, character, combat, PsionicCentreX, PsionicLabelY, GuiColor.Transparent);
        numbers.ArmourClass(window, World.Rules.ArmorClass(member, member, false), LabelsX, ArmourY);
        World.AttackLines.Draw(window, member, LabelsX, AttacksY, window.TextColor, window.ShadeColor);
    }
}
