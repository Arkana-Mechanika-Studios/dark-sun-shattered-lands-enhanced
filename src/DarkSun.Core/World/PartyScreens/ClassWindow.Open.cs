using DarkSun.Core.Frontend;

using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>What the class selection window's opener works through.</summary>
/// <param name="Screen">the window opener, the GUI manager, the display, the cursor and the input mode (the same services the party screens' openers use)</param>
/// <param name="Poll">the GUI's message poll</param>
/// <param name="CanTake">whether a member may take a class (<c>PartyClassRules.CanTake</c>): the party slot and the class</param>
/// <param name="Names">the sheet's name lines (the alignment)</param>
/// <param name="Numbers">the sheet's numbers (hit points and psionic points)</param>
/// <param name="Classes">the sheet's class levels</param>
/// <param name="Experience">the experience line</param>
/// <param name="Portrait">the portrait box</param>
/// <param name="Lines">the statistics screen's class line</param>
/// <param name="Creation">the character creation, whose scratch records the experience line is drawn from</param>
/// <param name="Spells">opens the spell and psionic screen of a party slot</param>
/// <param name="Effects">opens the effect screen of a party slot</param>
/// <param name="Statistics">opens the statistics screen of a party slot on the host's interface (null: the world's screen state only)</param>
/// <param name="Inventory">opens the character inventory of a party slot on the host's interface (null: the world's screen state only)</param>
// orig: the calls sub_8DE77 exe 0x866C7 makes: sub_8E644 (PartyClassRules.CanTake), sub_6E6BB / sub_6E73D (SheetNumbers), sub_70F54 (PortraitBox.Draw), sub_6E648 (SheetNames.Alignment),
// sub_6E6A1 (SheetClasses.Levels), sub_91AF4 (StatisticsLines.DrawClassLine), sub_70948 (CharacterCreation.LoadScratch), sub_712C9 (ExperienceLine.Draw), sub_8F535 and sub_866C7
public sealed record ClassWindowServices(ScreenOpenServices Screen, GuiPollMessage Poll, Func<int, int, bool> CanTake, SheetNames Names, SheetNumbers Numbers, SheetClasses Classes,
    ExperienceLine Experience, PortraitBox Portrait, StatisticsLines Lines, CharacterCreation Creation, Action<short> Spells, Action<short> Effects,
    Action<short>? Statistics = null, Action<short>? Inventory = null);

// The opening of the class selection window (overlay 196) and the run that waits for it.
public sealed partial class ClassWindow
{
    /// <summary>The window template of the class selection window and its position.</summary>
    // orig: the operands of sub_6BCD2 in sub_8DE77 (0x445E, the dword 0x290049)
    public const int Template = 0x445E;
    public const int WindowX = 0x49;
    public const int WindowY = 0x29;

    /// <summary>The input mode the window is opened in and the cursor it leaves.</summary>
    public const int InputMode = 5;

    /// <summary>The classes the window offers (1 to 17), and the groups of buttons they fall in.</summary>
    public const int FirstClass = 1;
    public const int ClassLimit = 0x12;
    public const int Groups = 8;

    // the sheet's colours: the text colour of the first block and of the rest
    private const int FirstTextColor = 0x27;
    private const int SecondTextColor = 0x2F;

    // the positions of the sheet's pieces
    private const int NumbersX = 0x19;
    private const int PsionicPointsY = 0x43;
    private const int HitPointsY = 0x3C;
    private const int PortraitX = 0x57;
    private const int PortraitY = 0x42;
    private const int AbilityLabelX = 0x31;
    private const int AbilityValueX = 0x49;
    private const int AbilityY = 0x19;
    private const int AbilityStep = 7;
    private const int Abilities = 6;
    private const int AlignmentX = 4;
    private const int AlignmentY = 0x51;
    private const int LabelX = 4;
    private const int LabelY = 0x58;
    private const int LevelsX = 0x2E;
    private const int ClassLineY = 0x5F;
    private const int ExperienceY = 0x66;

    // the data segment: the abilities' names, the formats of the sheet's lines and the notice for a member who can take no class
    private const int AbilityNames = 0xEF2;
    private const int NameFormat = 0x3018;
    private const int ValueFormat = 0x3090;
    private const int LabelFormat = 0x3099;
    private const int NoClassNotice = 0x3075;


    /// <summary>The window as a GUI window while it is open, or null.</summary>
    // orig: the far pointer 40B0:0004 (IsOpen holds whether it is not null)
    public GuiOpenWindow? GuiWindow { get; set; }

    /// <summary>
    /// Opens the class selection for a member and runs it. Which of the eight groups of classes the member may take is worked out; when it may take none a notice says so. Otherwise
    /// the window comes up with the sheet of the member (the points, the portrait, the scores, the alignment, the class levels, the class line and the experience) and the groups it may
    /// not take are hidden, and its messages are polled and dispatched until it is taken down. The screen the member was last on comes back.
    /// </summary>
    /// <param name="member">the party slot</param>
    /// <param name="services">what the opener works through</param>
    // orig: sub_8DE77 exe 0x866C7 (symbolic assembly read against the disassembly; far 430A:0039): for the classes 1 to 17 a flag of the group the class falls in (1 to 4, 5 to 8, 9, 10, 11, 12,
    // 13 to 16, 17: seven increments of the group from the table at overlay offset 0x15C5) is set to what sub_8E644 (CanTake) says, each class overwriting the group's flag, and a
    // taken class makes the member able; none: the notice DS:3075; else the hold counter, the callback saved (sub_79C69) and set (sub_79C49, 430A:003E), sub_29D26(5), sub_6BCD2(0x445E, 0x49,
    // 0x29, 430A:003E) into 40B0:0004 and DS:11A4, DS:326E = 0x27, sub_6E73D (the window, the member's records, 0x19, 0x43), DS:326E = 0x2F, sub_70F54 (the combat record, 0x57, 0x42), sub_6E6BB
    // (0x19, 0x3C), the six ability names (the table DS:0EF2, the format DS:3018) at (0x31, 7 * i + 0x19), the six scores (the combat record's signed bytes +0x22, the format DS:3090) at
    // (0x49, 7 * i + 0x19), 421D:002F (the alignment) at (4, 0x51), the label DS:3099 at (4, 0x58), 421D:0039 (the levels) at (0x2E, 0x58), 431F:0020 (the class line) at (4, 0x5F), 422E:0025
    // (the scratch records loaded from the member), 4239:004D (the experience line from the scratch character record) at (4, 0x66); the buttons 0x4397 + i of the groups that are not
    // taken get the state 1; sub_29D26(5), the cursor sub_6C103(0x11771), sub_284FD(1); sub_35C75 and sub_35A17 until 40B0:0004 is cleared; then the screen DS:4971 + 2 * DS:4970 names is
    // opened for the remembered member DS:4970 (2 the inventory, 3 the spell screen, 4 the effect screen, any other the statistics screen) and the cursor sub_6C103(0x11771)
    // C: the groups' flags are words that start unset in the original's frame (they are all written before they are read, as every class sets one)
    // DIVERGENCE: the hold counter and the saving and registration of the callbacks (sub_79C69, sub_79C49) are the host's (replaced.csv); the records the sheet is drawn from are the slot's
    public void Open(int member, ClassWindowServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var world = World;
        var taken = new bool[Groups];
        var any = false;
        for (var cls = FirstClass; cls < ClassLimit; cls++)
        {
            var can = services.CanTake(member, cls);
            taken[Group(cls)] = can;
            any |= can;
        }
        if (!any)
        {
            world.Notice(Data.Text(NoClassNotice));
        }
        else
        {
            Build(member, services, taken);
        }
        Return(services);
    }

    // the group of buttons a class falls in
    private static int Group(int cls) => cls switch
    {
        >= 5 and <= 8 => 1,
        9 => 2,
        10 => 3,
        11 => 4,
        12 => 5,
        >= 13 and <= 16 => 6,
        17 => 7,
        _ => 0,
    };

    // the window with the member's sheet, run to its end
    private void Build(int member, ClassWindowServices services, bool[] taken)
    {
        var world = World;
        var screen = services.Screen;
        screen.SetInputMode(InputMode);
        var window = screen.OpenWindow(Template, WindowX, WindowY, Callback);
        GuiWindow = window;
        if (window is null)
        {
            return;
        }
        var canvas = screen.Canvas(window);
        IsOpen = true;
        var character = world.CombatRecords.Character(member);
        var combat = world.CombatRecords.Combatant(member);
        canvas.SetTextColor(FirstTextColor);
        services.Numbers.PsionicPoints(canvas, character, combat, NumbersX, PsionicPointsY, GuiColor.Transparent);
        canvas.SetTextColor(SecondTextColor);
        services.Portrait.Draw(combat, PortraitX, PortraitY);
        services.Numbers.HitPoints(canvas, character, combat, NumbersX, HitPointsY, GuiColor.Transparent);
        for (var row = 0; row < Abilities; row++)
        {
            canvas.FormatText(AbilityLabelX, row * AbilityStep + AbilityY, Data.Text(NameFormat), 0, GuiColor.Transparent, GuiColor.Font, canvas.TextColor, GuiColor.FontShade, canvas.ShadeColor,
                Data.Text(Data.Word(AbilityNames + 4 * row)));
        }
        for (var row = 0; row < Abilities; row++)
        {
            canvas.FormatText(AbilityValueX, row * AbilityStep + AbilityY, Data.Text(ValueFormat), 0, GuiColor.Transparent, GuiColor.Font, canvas.TextColor, GuiColor.FontShade, canvas.ShadeColor,
                (int)(sbyte)combat[CombatRecords.Abilities + row]);
        }
        services.Names.Alignment(canvas, character, AlignmentX, AlignmentY);
        canvas.FormatText(LabelX, LabelY, Data.Text(LabelFormat), 0, GuiColor.Transparent, GuiColor.Font, canvas.TextColor, GuiColor.FontShade, canvas.ShadeColor);
        services.Classes.Levels(canvas, character, LevelsX, LabelY);
        services.Lines.DrawClassLine(canvas, character, LabelX, ClassLineY);
        services.Creation.LoadScratch(member, member);
        services.Experience.Draw(canvas, services.Creation.Scratch, LabelX, ExperienceY);
        for (var group = 0; group < Groups; group++)
        {
            if (!taken[group])
            {
                window.Controls.SetState(FirstClassControl + group, 1);
            }
        }
        screen.SetInputMode(InputMode);
        screen.SelectCursor(ScreenOpening.DefaultCursor, 1);
        screen.Display.Present();
        while (IsOpen && GuiWindow is { } running)
        {
            if (services.Poll(running, out var message) == 0)
            {
                screen.Dispatcher.DispatchAndPresent(message, screen.Display);
            }
        }
    }

    // the screen the member was last on comes back, and the cursor is the default one
    private void Return(ClassWindowServices services)
    {
        var screens = World.Screens;
        var member = (short)screens.RememberedActor;
        var kind = (uint)member < PartyRoster.Size ? screens.RememberedScreen[member] : RememberedScreenKind.None;
        switch (kind)
        {
            case RememberedScreenKind.Inventory:
                if (services.Inventory is { } inventory)
                {
                    inventory(member);
                }
                else
                {
                    screens.OpenInventory(member, ObjectStore.NoObject);
                }
                break;
            case RememberedScreenKind.Spells:
                services.Spells(member);
                break;
            case RememberedScreenKind.Effects:
                services.Effects(member);
                break;
            default:
                // orig: sub_916D2 (the statistics screen's opener: its window WIND 11500 and DS:11A4, the items' icons drawn) through the interface, as the spell and effect screens are
                if (services.Statistics is { } statistics)
                {
                    statistics(member);
                }
                else
                {
                    screens.OpenStatistics(member);
                }
                break;
        }
        services.Screen.SelectCursor(ScreenOpening.DefaultCursor, 1);
    }
}
