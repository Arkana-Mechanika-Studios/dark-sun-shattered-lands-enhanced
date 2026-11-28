using DarkSun.Core.Frontend;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>What the statistics screen's draw works through.</summary>
/// <param name="Panel">the four members' panel</param>
/// <param name="Lines">the class line and the weapon lines</param>
/// <param name="Classes">the class levels of the sheet</param>
/// <param name="Damage">the damage line of the sheet</param>
/// <param name="Experience">the experience line of the sheet</param>
/// <param name="LoadScratch">loads the creation's scratch records from a party member (<c>CharacterCreation.LoadScratch</c>: the member and its slot for the sphere flags)</param>
/// <param name="Scratch">the scratch character record the experience line reads</param>
/// <param name="ModeButton">the word that picks the pressed button of the lower row (DS 3781:489D64)</param>
/// <param name="DrawPicture">draws a BMP resource centred on a point: the resource, the centring mode, x and y (<c>CentredBitmap.Draw</c>)</param>
// orig: the calls sub_910B0 exe 0x89E70 makes: the stubs 421D:002A, 421D:002F, 421D:0039, 421D:004D, 422E:0025 and 4239:004D, sub_91AF4, sub_91C14 and sub_70E80
public sealed record StatisticsDrawParts(PartyPanel Panel, StatisticsLines Lines, SheetClasses Classes, DamageLine Damage, ExperienceLine Experience, Action<int, int> LoadScratch,
    Func<byte[]> Scratch, Func<int> ModeButton, Action<int, int, int, int> DrawPicture);

/// <summary>
/// The draw hook of the character statistics screen: the four members' panel, then the selected member's sheet (the ability labels and scores, the race, the alignment, the classes
/// and levels, the experience, the hit and psionic points, the armour class, the damage and the weapons), the member's name and the screen's backdrop picture.
/// </summary>
/// <param name="world">the world whose party the screen shows</param>
/// <param name="parts">what the draw works through</param>
// orig: overlay 199 sub_910B0 exe 0x89E70 (mechanical asm, checked against it); registered with sub_36BD7 by the opener sub_916D2; tests: StatisticsDrawTests
public sealed class StatisticsDraw(GameWorld world, StatisticsDrawParts parts)
{
    /// <summary>The text of a slot with no character: this draw's copy of it.</summary>
    public const int InactiveText = 0x3378;

    /// <summary>The backdrop picture of the statistics screen, and its centring and place.</summary>
    public const int Picture = 0x4E6F;
    public const int Centring = 1;
    public const int PictureX = 0x140;
    public const int PictureY = 0xB;

    // the data segment: the formats of the sheet (copies of the formats the other sheets use) and the labels of the points
    private const int ScoreFormat = 0x335A;
    private const int HitPointsLabel = 0x3363;
    private const int PsionicLabel = 0x336D;

    private const int ModeRow = PartyPanel.ModeRow;
    private const int Abilities = 6;
    private const int RowHeight = 7;
    private const int SheetX = 0x95;
    private const int AbilityY = 0x28;
    private const int ScoreX = 0xAD;
    private const int RaceY = 0x56;
    private const int AlignmentY = 0x5D;
    private const int ClassY = 0x6A;
    private const int LevelsY = 0x71;
    private const int ExperienceY = 0x78;
    private const int HitPointsY = 0x7F;
    private const int PsionicY = 0x86;
    private const int ArmourY = 0x8D;
    private const int PointsCentre = 0xBD;
    private const int DamageX = 0xC7;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));
    private readonly StatisticsDrawParts _parts = parts ?? throw new ArgumentNullException(nameof(parts));

    private PartsData Data => _world.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>Draws the screen.</summary>
    /// <param name="window">the statistics window (40DE:0000, which is also DS:11A4 while the screen is up)</param>
    /// <returns>0</returns>
    // orig: sub_910B0 (no arguments): the display hold; the four members' loop; the controls 0x2C24 + the selected member (3931:025B) and 0x2C2D + the cell 3781:489D64 are set to 4; with a character
    // for the selected member (word +16 of DS:1661 + 0x47 * member): the ability labels (the table DS:0EF2, format DS:3351) at (0x95, 0x28 + 7 * row), the six scores (the signed bytes +0x22 of
    // the combat record, format DS:335A) at (0xAD, the same rows), the gender and race 421D:002A at (0x95, 0x56), the alignment 421D:002F at (0x95, 0x5D), the class line sub_91AF4 at
    // (0x95, 0x6A), the levels 421D:0039 at (0x95, 0x71), the creation's scratch records loaded from the member (422E:0025), the experience line 4239:004D from the scratch record at (0x95,
    // 0x78), the label "HP:" (DS:3363) at (0x95, 0x7F) and sub_6E6BB centred on 0xBD there, "PSI:" (DS:336D) at (0x95, 0x86) and sub_6E73D centred on 0xBD there, the armour class sub_6E7C0 (the
    // sub_633F3 of the member against itself, no flank) at (0x95, 0x8D), the damage 421D:004D at (0xC7, 0x8D) and the weapon lines sub_91C14; then the name: with a character the name in the box
    // 0xFA3 and the header 0x2C36, without one the hover tables are cleared (sub_91F93) and the text DS:3378 goes to both; the backdrop sub_70E80 (0x14E6FL, 0xB0140L) and sub_284FD (0)
    // C: the score is a signed byte widened to a 16-bit int; the sheet's text colours are DS:326E and DS:3270 at the time of each call
    // DIVERGENCE: the display hold (ds_clear_pair_and_increment_0bb8) is the host's; the label formats DS:3351 and DS:335A are copies of the formats the other sheets use (DS:0E11 and DS:1A43)
    // and the labels are written with those; the experience line reads the scratch record the creation keeps (CharacterCreation.Scratch), as the original reads 38D4:0048
    public int Draw(IWindowCanvas window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _parts.Panel.DrawMembers(window);
        var selected = _world.Inventory.State.SelectedActor;
        window.Controls.SetState(PartyPanel.PortraitControl + selected, GuiButtonState.Press);
        window.Controls.SetState(ModeRow + _parts.ModeButton(), GuiButtonState.Press);
        var records = _world.CombatRecords;
        var present = CombatRecords.Word(records.Character(selected), CombatRecords.CharacterExternalId) != 0;
        if (present)
        {
            Sheet(window, records, selected);
        }
        else
        {
            _world.StatisticsHover.Reset();
        }
        _parts.Panel.DrawName(window, InactiveText);
        _parts.DrawPicture(Picture, Centring, PictureX, PictureY);
        window.Refresh();
        return 0;
    }

    // the selected member's sheet
    private void Sheet(IWindowCanvas window, CombatRecords records, int selected)
    {
        var character = records.Character(selected);
        var combat = records.Combatant(selected);
        var names = new SheetNames(Data);
        var numbers = new SheetNumbers(Data);
        names.AbilityLabels(window, SheetX, AbilityY);
        for (var row = 0; row < Abilities; row++)
        {
            window.FormatText(ScoreX, row * RowHeight + AbilityY, Data.Text(ScoreFormat), 0, GuiColor.Transparent, GuiColor.Font, window.TextColor, GuiColor.FontShade, window.ShadeColor,
                (int)(sbyte)combat[CombatRecords.Abilities + row]);
        }
        names.GenderAndRace(window, character, SheetX, RaceY);
        names.Alignment(window, character, SheetX, AlignmentY);
        _parts.Lines.DrawClassLine(window, character, SheetX, ClassY);
        _parts.Classes.Levels(window, character, SheetX, LevelsY);
        _parts.LoadScratch(selected, selected);
        _parts.Experience.Draw(window, _parts.Scratch(), SheetX, ExperienceY);
        Label(window, HitPointsLabel, HitPointsY);
        numbers.HitPoints(window, character, combat, PointsCentre, HitPointsY, GuiColor.Transparent);
        Label(window, PsionicLabel, PsionicY);
        numbers.PsionicPoints(window, character, combat, PointsCentre, PsionicY, GuiColor.Transparent);
        numbers.ArmourClass(window, _world.Rules.ArmorClass(selected, selected, false), SheetX, ArmourY);
        _parts.Damage.Draw(window, DamageX, ArmourY);
        _parts.Lines.DrawWeaponLines();
    }

    // a label the format of which is the whole text
    private void Label(IWindowCanvas window, int format, int y) =>
        window.FormatText(SheetX, y, Data.Text(format), 0, GuiColor.Transparent, GuiColor.Font, window.TextColor, GuiColor.FontShade, window.ShadeColor);
}
