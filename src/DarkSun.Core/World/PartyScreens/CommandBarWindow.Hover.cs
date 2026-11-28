using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The hover handling of the command bar (overlay 165): the help line is cleared when the pointer leaves the buttons and written when it is over one.
public sealed partial class CommandBarWindow
{
    /// <summary>The control of the whole bar (0x27D9): the pointer is over the bar while it is inside this control's rectangle.</summary>
    public const int BarControl = 0x27D9;

    /// <summary>The first and last control of the buttons in the first row (0x27DA to 0x27E3).</summary>
    public const int FirstButton = 0x27DA;
    public const int LastButton = 0x27E3;

    /// <summary>The first and last control of the buttons in the second row (0x27E5 to 0x27EB).</summary>
    public const int FirstSecondButton = 0x27E5;
    public const int LastSecondButton = 0x27EB;

    /// <summary>The control the help text is for (0x2843).</summary>
    // UNCERTAIN: ShowHelp does not read the control; the number is the callers'
    public const int HelpControl = 0x2843;


    // the help texts: the tables of far pointers in the data segment, indexed by the control less the first one of their row (the first row's table at DS:0C46 starts at the
    // control 0x27D9, which no help is shown for)
    private const int FirstRowTexts = 0x0C46;
    private const int SecondRowTexts = 0x3272;
    private const int TextStride = 4;

    // the interface mode word sub_29C89 is given when the pointer enters the bar
    private const int EnteredMode = 0;

    /// <summary>The bar's window, or null while there is none.</summary>
    // orig: the far pointer 38CC:0000
    public IWindowCanvas? Window { get; set; }

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private IWindowCanvas Bar => Window ?? throw new InvalidOperationException("The command bar's window is not open (38CC:0000 is null).");

    /// <summary>
    /// Clears the help line once: nothing happens while it already shows the default (cleared) text; otherwise the control's text is set to the empty string, the display is
    /// exchanged and the line is marked as cleared.
    /// </summary>
    /// <param name="window">The window the line is in.</param>
    /// <param name="control">The control: the description line (0x2C06) is written through <see cref="HudText.DrawDescription"/>, any other through the window's control text.</param>
    // orig: sub_6BB32 exe 0x61ED2 (matched C; a0 the window, a4 the control)
    // DS:497C equal to 1 returns; the control 0x2C06 gets sub_7914D (HudText.DrawDescription) with the
    // empty string DS:0C7D, any other control sub_3A9CA (the window's SetControlText) with it; sub_3F3B7 (the display exchange); DS:497C = 1
    // C: the cell DS:497C is a word compared with 1 (HudText.DescriptionIsDefault holds it as a flag)
    // DIVERGENCE: sub_3F3B7 (exe 0x347B7) is the display exchange, the host's present (replaced.csv, rows sub_284FD and sub_71403); it is IWindowCanvas.Refresh
    public void ClearHelp(IWindowCanvas window, int control)
    {
        ArgumentNullException.ThrowIfNull(window);
        var hud = World.HudText;
        if (hud.DescriptionIsDefault)
        {
            return;
        }
        var empty = Data.Text(EmptyText);
        if (control == HudText.DescriptionControl)
        {
            hud.DrawDescription(window, control, empty);
        }
        else
        {
            window.SetControlText(control, empty);
        }
        window.Refresh();
        hud.DescriptionIsDefault = true;
    }

    /// <summary>
    /// The hover callback of the bar's controls. The pointer entering the bar's control clears the help line and gives the input control mode 0. A moving pointer finds the
    /// button it is over (the first button of the first row, or the last of the second row that contains the point, in that order of preference) and shows its help text,
    /// or clears the help line when it is over the bar and no button, or outside the bar. Other messages do nothing.
    /// </summary>
    /// <param name="message">The notification: the control in word 1, the action in word 2 (<see cref="GuiPointerAction.Enter"/> or <see cref="GuiPointerAction.Leave"/>) and the pointer's screen position in words 6 and 7.</param>
    /// <returns>0.</returns>
    // orig: sub_6B91D exe 0x61CBD (matched C; the callback of the bar's controls, message by value)
    // action 2 for the control 0x27D9 only: sub_6BB32 (38CC:0000, 0x2843) and
    // sub_29C89 (0); action 4: the rectangle of 0x27D9 (sub_3B0F1) is tested with sub_79212 (GuiGeometry.InRectangle) against the pointer less the window's corner (the words
    // +150 and +152); inside, the controls 0x27DA to 0x27E3 are tested in turn and the first that contains the point is the button; if none, the controls 0x27E5 to 0x27EB are
    // all tested and the last that contains the point is the button; a button of the second row shows the text of the far pointer at DS:3272 + 4 * (control - 0x27E5), one of the
    // first row the far pointer at DS:0C46 + 4 * (control - 0x27D9) (sub_6BB1A, CommandBarWindow.ShowHelp); no button, or the point outside the bar, clears the line (sub_6BB32)
    // C: the rectangle is a local: a control the window does not have leaves the zero rectangle; the point and the rectangle are compared as signed 16-bit ints
    // DORMANT: the first row's text of the control 0x27D9 itself (the table's first entry): the control is the bar, which is never taken for a button
    public int Hover(GuiMessage message)
    {
        var window = Bar;
        switch (message[2])
        {
            case GuiPointerAction.Enter:
                if (message.ControlId == BarControl)
                {
                    ClearHelp(window, HelpControl);
                    World.Engine.Input.Apply(EnteredMode);
                }
                return 0;
            case GuiPointerAction.Leave:
                var x = message[6] - window.Left;
                var y = message[7] - window.Top;
                var rectangle = default(GuiRectangle);
                var button = BarControl;
                var found = false;
                ScreenWindow.QueryRectangle(window.Controls, BarControl, ref rectangle);
                if (Inside(rectangle, x, y))
                {
                    for (button = FirstButton; button <= LastButton && !found; button++)
                    {
                        ScreenWindow.QueryRectangle(window.Controls, button, ref rectangle);
                        found = Inside(rectangle, x, y);
                    }
                    if (found)
                    {
                        button--;
                    }
                    else
                    {
                        for (var second = FirstSecondButton; second <= LastSecondButton; second++)
                        {
                            ScreenWindow.QueryRectangle(window.Controls, second, ref rectangle);
                            if (Inside(rectangle, x, y))
                            {
                                button = second;
                                found = true;
                            }
                        }
                    }
                }
                if (!found)
                {
                    ClearHelp(window, HelpControl);
                }
                else if (button is >= FirstSecondButton and <= LastSecondButton)
                {
                    ShowHelp(window, HelpControl, Data.Text(Data.Word(SecondRowTexts + TextStride * (button - FirstSecondButton))));
                }
                else if (button is >= BarControl and <= LastButton)
                {
                    ShowHelp(window, HelpControl, Data.Text(Data.Word(FirstRowTexts + TextStride * (button - BarControl))));
                }
                return 0;
            default:
                return 0;
        }
    }

    // sub_79212 over a rectangle: the point is inside when it lies between the corners, edges included
    private static bool Inside(GuiRectangle rectangle, int x, int y) => GuiGeometry.InRectangle(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom, x, y);

    // the empty string at DS:0C7D
    private const int EmptyText = 0x0C7D;
}
