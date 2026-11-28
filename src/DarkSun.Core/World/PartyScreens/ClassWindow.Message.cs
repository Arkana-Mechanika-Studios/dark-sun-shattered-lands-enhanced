using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The message callback of the class selection window (overlay 196): the buttons that turn into a class number and the element menu some of them ask.
public sealed partial class ClassWindow
{
    /// <summary>The control of the button that closes the window (0x4396); the class buttons are the controls from 0x4397 to 0x439E.</summary>
    public const int CloseControl = ScreenIds.CloseControl;

    /// <summary>The control of the first class button.</summary>
    public const int FirstClassControl = 0x4397;

    /// <summary>The control of the last class button.</summary>
    public const int LastClassControl = 0x439E;


    // the buttons that ask for an element: the first class button, the second and the one before the last
    private const int SecondClassControl = 0x4398;
    private const int TemplarControl = 0x439D;

    // the sums the original adds to the class number of a button (the control less 0x4397, and one, come on top)
    private const int AfterFirstGroup = 3;
    private const int AfterSecondGroup = 6;
    private const int AfterLastButtons = 9;

    // the data-segment texts of the element menu: the title (air is the answer 0), and the three labels
    private const int ElementTitle = 0x30A5;
    private const int EarthText = 0x30B1;
    private const int FireText = 0x30B7;
    private const int WaterText = 0x30BC;

    /// <summary>The adder that gives the member the class; the host sets it.</summary>
    // the rule sub_8E430 (PartyClassAdder.AddClass) that gives the member the class
    public PartyClassAdder? ClassAdder { get; set; }

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    /// <summary>
    /// The message callback of the class selection window. A close request closes the window and ends the dialog (-1). Escape closes the window. The control 0x4396 closes
    /// it too; a class button gives the member that class, after asking the element for the buttons whose classes come in four: the answer 1 to 3 adds that much to the class
    /// (no answer adds nothing) and the window closes. Every other message does nothing.
    /// </summary>
    /// <param name="message">The GUI message: the event in word 0, the control in word 1 and the BIOS key in word 6.</param>
    /// <returns>-1 for a close request, else 0.</returns>
    // orig: sub_8E2EF exe 0x86B3F (mechanical asm; the jump table at overlay offset 0x16AD read from the executable)
    // event 1: sub_8E3CF (Close), DS:11DA = 0, answer
    // 0xFFFF; event 6 with the key 0x011B: Close; event 2 with a control 0x4396 + n, n of 0 to 8: the control 0x4396 closes; 0x4397 is the class 1, 0x4398 the class 5 and 0x439D the class 13, each plus
    // the answer of the button menu sub_5F861 (x 0x5C, y 0x47, the title DS:30A5 [SphereAir], cancel allowed, the labels DS:30B1, DS:30B7 and DS:30BC); 0x4399 to 0x439C the classes
    // 9 to 12 and 0x439E the class 17 without a menu; sub_8E430 (AddClass) of the member 3931:025B and the class, then Close; every message but event 1 ends with sub_29325
    // C: the class is a register int the button arithmetic adds up (the constants 3, 6 and 9, the control less 0x4397, and one)
    // sub_29325 flushes the keyboard queue (sub_3FCAD) after every message but the close request, the ignored ones included (the differential oracle,
    // contracts/differential/party-v1-20: 6,704 cases); the host gives it as FlushInput. The host's event queue is not touched. DIVERGENCE: the menu is the world's button menu (GameWorld.AskButtons: the host's popup, else ICombatHost.Menu,
    // "sub_5F861"; sub_5F861 itself is not ported): its place (x 0x5C, y 0x47) and the cancel button are the host's. Without the adder (ClassAdder) the class is not added
    // C: the class 17 of the last button is read from the arithmetic (3 + 6 + 7 + 1): Thief; AddClass has no range limit
    public int Callback(GuiMessage message)
    {
        var answer = HandleCallback(message);
        if (message.Event != GuiEvent.Close)
        {
            FlushInput?.Invoke();
        }
        return answer;
    }

    /// <summary>Empties the keyboard queue (sub_29325, <c>InputQueue.FlushInput</c>); the host's, null for none.</summary>
    // orig: sub_29325 (InputQueue.FlushInput)
    public Action? FlushInput { get; set; }

    private int HandleCallback(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Close:
                Close();
                World.Inventory.State.CharacterDialog = 0;
                return -1;
            case GuiEvent.Key:
                if (message.KeyWord == BiosKey.Escape)
                {
                    Close();
                }
                return 0;
            case GuiEvent.Control:
                var control = message.ControlId;
                if (control == CloseControl)
                {
                    Close();
                    return 0;
                }
                if ((ushort)(control - CloseControl) > LastClassControl - CloseControl)
                {
                    return 0;
                }
                var number = ClassBase(control) + (control - FirstClassControl) + 1;
                if (control is FirstClassControl or SecondClassControl or TemplarControl)
                {
                    number += World.AskButtons(Data.Text(ElementTitle), [Data.Text(EarthText), Data.Text(FireText), Data.Text(WaterText)]) switch
                    {
                        1 => 1,
                        2 => 2,
                        3 => 3,
                        _ => 0,
                    };
                }
                ClassAdder?.AddClass(World.Inventory.State.SelectedActor, number);
                Close();
                return 0;
            default:
                return 0;
        }
    }

    // the number a button's class starts from: the sums its entry in the jump table adds before the shared tail
    private static int ClassBase(int control) => control switch
    {
        FirstClassControl => 0,
        SecondClassControl => AfterFirstGroup,
        LastClassControl => AfterLastButtons,
        _ => AfterSecondGroup,
    };

    private IPartyPresentation Presentation => World.PartyPresentation;
}
