using DarkSun.Core.Frontend;
using DarkSun.Core.World.Combat;
using DarkSun.Core.Text;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The help line of the main window: what the pointer is over in the party strip and on the screen buttons, written into the description line. It also
/// closes the item details when the strip is entered with the details open.
/// </summary>
// orig: overlay 176 sub_78B2D exe 0x6FE3D (named symbolic assembly, read against it; the shared tails of the overlay are at link 0341 = no control found,
// 03E5 = clear the description, 0561 / 0568 / 056C = draw a text, 057C = the end, 068D = sub_7914D, 0752 = sub_79212); tests: HudHelpTests
public sealed class HudHelp(GameWorld world, HudText text)
{
    /// <summary>The control of the whole party strip.</summary>
    public const int StripControl = 0x2BC0;

    /// <summary>The control the pointer must have left for the strip's hover to be tested again.</summary>
    public const int HoverControl = 0x2C05;

    private const int FirstPortrait = 0x2BC1;
    private const int FirstLeaderButton = 0x2BC5;
    private const int FirstComputerButton = 0x2BC9;
    private const int LastStripButton = 0x2BCC;
    private const int FirstScreenButton = 0x27E5;
    private const int LastScreenButton = 0x27EB;
    private const int FirstStatButton = 0x2BFD;
    private const int LastStatButton = 0x2C02;
    private const int FirstPowerButton = 0x2C03;
    private const int LastPowerButton = 0x2C04;
    private const int SceneSuspended = 2;
    private const int MoveMessage = 3;
    private const int PointerAt = 6;
    private const int LockedFlag = 0x40;
    private const int ComputerFlag = 0x20;
    private const int AppendLimit = 0x1E;

    // the data segment: the help texts of the screen buttons (seven far pointers) and of the statistics buttons (three), and the strings
    private const int ScreenHelp = 0x3272;
    private const int StatHelp = 0x328E;
    private const int SelectFormat = 0x1A7F;
    private const int PressRight = 0x1A8A;
    private const int LeaderFormat = 0x1AA3;
    private const int MakeLeaderFormat = 0x1AB1;
    private const int Inactive = 0x1AC1;
    private const int ComputerControl = 0x1AD4;
    private const int Locked = 0x1AE9;
    private const int On = 0x1AA0;
    private const int Off = 0x1AF1;

    /// <summary>The world whose party the strip shows.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>Whether the pointer is in the party strip (the byte DS:5434): set when a move finds it over the strip, cleared when the strip is pressed.</summary>
    public bool Hovering { get; set; }

    /// <summary>Whether the inventory window exists (the far pointer 3B6A:003C is not null).</summary>
    public bool InventoryWindowOpen { get; set; }

    /// <summary>The help text of the first power button (the far pointer DS:4AED), or null.</summary>
    // UNCERTAIN: the pointers DS:4AED and DS:4AF1 are set by the cast screens (SpellScreenOpener, SpellScreenMessage); they are taken to be the help of the controls 0x2C03 and 0x2C04
    public string? FirstPowerHelp { get; set; }

    /// <summary>The help text of the second power button (the far pointer DS:4AF1), or null.</summary>
    public string? SecondPowerHelp { get; set; }

    /// <summary>Puts the description line back to its default text (sub_6BB32 of overlay 165, called through 420D:002A with the window and the control); by default
    /// the command bar's <see cref="PartyScreens.CommandBarWindow.ClearHelp"/>, which is that function; a test may set its own.</summary>
    // Until 2026-11-21 the hook was null in every host (the comment said the host attaches it; none did), so leaving a control left its help text on the line
    public Action<IWindowCanvas, int>? ClearDescription { get; set; }

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// Handles a message of the main window's help callback. A move (kind 3) with the strip entered is tested again for where the pointer is; an action of 2
    /// on the strip control presses it (the held item is described, or the description cleared); an action of 4 tests the pointer; an action of 0x40 on the
    /// strip control closes an open item details window.
    /// </summary>
    /// <param name="message">the message: the kind, the control, the action, and from word 6 the pointer's x and y</param>
    // orig: sub_78B2D exe 0x6FE3D: kind 3 with DS:5434 nonzero: sub_411AE writes the pointer into the message's words 6 and 7; sub_79212 over the rectangle of
    // control 0x2C05 (sub_3B0F1) and the pointer less the window's origin (+0x96, +0x98): inside ends it; else the scan below. Other kinds: action 2 with
    // the control 0x2BC0: DS:5434 = 0, then the held item is described (sub_772EA(0) through 4265:002F) or the description cleared (sub_6BB32) when the
    // inventory window 3B6A:003C is open and sub_7BEE0 answers true, cleared otherwise; action 4: the scan; action 0x40 with the details window DS:40DF open
    // and the control 0x2BC0: sub_92316; any other: nothing. Answers 0.
    // The scan: the strip control 0x2BC0 must hold the pointer (else nothing is found); DS:5434 = 1; the controls 0x2BC1..0x2BCC (the first one that holds
    // it), then 0x27E5..0x27EB, 0x2BFD..0x2C02 and 0x2C03..0x2C04 (the last one that holds it) when none did; a control that cannot be found ends its own
    // group. With none found the description is cleared unless the inventory window is open. A found control writes its text with sub_7914D at 0x2C06.
    // C: the scan of the screen buttons applies the scene-mode test only to the first button, 0x27E5, the others show their text in every mode (the test
    // sits before the shared tail only for the first)
    public int Callback(ReadOnlySpan<short> message)
    {
        // DIVERGENCE: with DS:11A4 null the original reads the control rectangles through a null far pointer (real mode: the interrupt vector table) and finds nothing to
        // describe; here the callback does nothing. A help line left behind with no main window had stopped the game (GitHub issues #10 and #12)
        if (text.Window is not { } hud)
        {
            return 0;
        }
        int x;
        int y;
        if (message[0] == MoveMessage)
        {
            if (!Hovering)
            {
                return 0;
            }
            (x, y) = hud.PointerPosition();
            hud.Controls.GetRectangle(HoverControl, out var hoverRectangle);
            if (Holds(hud, hoverRectangle, x, y))
            {
                return 0;
            }
        }
        else
        {
            switch ((ushort)message[2])
            {
                case GuiPointerAction.Enter:
                    if ((short)(message[1] - StripControl) != 0)
                    {
                        return 0;
                    }
                    Hovering = false;
                    if (InventoryWindowOpen && World.ItemTrade.HasHeldItem)
                    {
                        World.ItemHover.Describe(ItemHover.HeldCell);
                    }
                    else
                    {
                        (ClearDescription ?? World.CommandBar.ClearHelp)(hud, HudText.DescriptionControl);
                    }
                    return 0;
                case GuiPointerAction.Press:
                    if (World.ItemUse.DetailsOpen && message[1] == StripControl)
                    {
                        World.ItemUse.CloseDetails();
                    }
                    return 0;
                case GuiPointerAction.Leave:
                    break;
                default:
                    return 0;
            }
            x = message[PointerAt];
            y = message[PointerAt + 1];
        }
        Scan(hud, x, y);
        return 0;
    }

    private void Scan(IWindowCanvas hud, int x, int y)
    {
        if (hud.Controls.GetRectangle(StripControl, out var strip) != 0)
        {
            return;
        }
        var found = false;
        var control = StripControl;
        if (Holds(hud, strip, x, y))
        {
            Hovering = true;
            for (control = FirstPortrait; control <= LastStripButton; control++)
            {
                if (hud.Controls.GetRectangle(control, out var rectangle) != 0)
                {
                    break;
                }
                if (Holds(hud, rectangle, x, y))
                {
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                found = ScanLast(hud, FirstScreenButton, LastScreenButton, x, y, ref control);
            }
            if (!found)
            {
                found = ScanLast(hud, FirstStatButton, LastStatButton, x, y, ref control);
            }
            if (!found)
            {
                found = ScanLast(hud, FirstPowerButton, LastPowerButton, x, y, ref control);
            }
        }
        if (!found)
        {
            if (!InventoryWindowOpen)
            {
                (ClearDescription ?? World.CommandBar.ClearHelp)(hud, HudText.DescriptionControl);
            }
            return;
        }
        Describe(hud, control);
    }

    // the last control of a group that holds the point; a control that cannot be found ends the group
    private static bool ScanLast(IWindowCanvas hud, int first, int last, int x, int y, ref int control)
    {
        var found = false;
        for (var candidate = first; candidate <= last; candidate++)
        {
            if (hud.Controls.GetRectangle(candidate, out var rectangle) != 0)
            {
                break;
            }
            if (Holds(hud, rectangle, x, y))
            {
                control = candidate;
                found = true;
            }
        }
        return found;
    }

    private static bool Holds(IWindowCanvas hud, GuiRectangle rectangle, int x, int y) =>
        GuiGeometry.InRectangle(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom, x - hud.Left, y - hud.Top);

    // the text a control shows on the description line
    private void Describe(IWindowCanvas hud, int control)
    {
        string line;
        if (control == FirstScreenButton)
        {
            if (World.SceneMode != SceneSuspended)
            {
                return;
            }
            line = Data.Texts(ScreenHelp, LastScreenButton - FirstScreenButton + 1)[0];
        }
        else if (control is > FirstScreenButton and <= LastScreenButton)
        {
            line = Data.Texts(ScreenHelp, LastScreenButton - FirstScreenButton + 1)[control - FirstScreenButton];
        }
        else if (control is >= FirstStatButton and <= LastStatButton)
        {
            if (World.SceneMode != SceneSuspended)
            {
                return;
            }
            line = Data.Texts(StatHelp, 3)[(control - FirstStatButton) / 2];
        }
        else if (control is FirstPowerButton or LastPowerButton)
        {
            var help = control == FirstPowerButton ? FirstPowerHelp : SecondPowerHelp;
            if (help is null)
            {
                (ClearDescription ?? World.CommandBar.ClearHelp)(hud, HudText.DescriptionControl);
                return;
            }
            line = help;
        }
        else if (control < FirstLeaderButton)
        {
            line = PortraitLine(control - FirstPortrait);
        }
        else if (control < FirstComputerButton)
        {
            line = LeaderLine(control - FirstLeaderButton);
        }
        else
        {
            line = ComputerLine(control - FirstComputerButton);
        }
        text.DrawDescription(hud, HudText.DescriptionControl, line);
    }

    private bool Present(int member) => CombatRecords.Word(World.CombatRecords.Character(member), CombatRecords.CharacterExternalId) != 0;

    private string MemberName(int member) => GameText.CString(World.CombatRecords.Combatant(member)[CombatRecords.NameOffset..]);

    // "SELECT name", or the name alone for the member already selected, or the hint for an empty slot
    private string PortraitLine(int member)
    {
        if (!Present(member))
        {
            return Data.Text(PressRight);
        }
        return World.Inventory.State.SelectedActor != member ? PrintfFormatter.Format(Data.Text(SelectFormat), MemberName(member)) : MemberName(member);
    }

    // "name IS LEADER" or "MAKE name LEADER"
    private string LeaderLine(int member)
    {
        if (!Present(member))
        {
            return Data.Text(Inactive);
        }
        return PrintfFormatter.Format(Data.Text(World.Registers.SelectedActor == member ? LeaderFormat : MakeLeaderFormat), MemberName(member));
    }

    // "[ComputerControlPrefix][LOCKED ]ON" or "OFF"
    private string ComputerLine(int member)
    {
        if (!Present(member))
        {
            return Data.Text(Inactive);
        }
        var flags = World.CombatRecords.Combatant(member)[CombatRecords.Flags];
        var line = Data.Text(ComputerControl);
        if ((flags & LockedFlag) != 0)
        {
            line = BoundedText.Append(line, Data.Text(Locked), AppendLimit);
        }
        return BoundedText.Append(line, Data.Text((flags & ComputerFlag) != 0 ? On : Off), AppendLimit);
    }
}
