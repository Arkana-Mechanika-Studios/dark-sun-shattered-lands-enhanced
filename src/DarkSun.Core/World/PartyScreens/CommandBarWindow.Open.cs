using DarkSun.Core.Frontend;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>What the command bar's opener and message callback work through.</summary>
/// <param name="Screen">the window opener, the GUI manager, the display, the input queue, the cursor and the party mode (the same services the party screens' openers use)</param>
/// <param name="Handles">the handlers of the bar: its message callback (sub_6B2B0), the value its buttons hold as their user field (sub_6B91D) and its draw hook (sub_7BE47)</param>
/// <param name="InterfaceFrame">draws a frame of the interface frame picture on a surface: the surface, the frame and whether both pages get it (<c>InterfaceFrame.Draw</c>)</param>
/// <param name="Menu">runs a button menu (<c>ButtonMenu.Run</c>): the left and top edges, the title, whether cancel is allowed and the labels; the answer</param>
/// <param name="Hud">the interface's common callback (sub_79E43), which takes the message and the function that closes the window the message came from</param>
/// <param name="Spells">opens the spell and psionic screen of a party slot</param>
/// <param name="Effects">opens the effect screen of a party slot</param>
/// <param name="Options">opens the options window</param>
/// <param name="LoadGame">opens the selector to load</param>
/// <param name="SaveGame">opens the selector to save</param>
/// <param name="Stop">sets the word that tells the selectors the game was stopped (DS:54FE)</param>
/// <param name="Highlight">the hover highlight's update for an actor (<c>HoverHighlight.Update</c>)</param>
// orig: the calls sub_6B757 exe 0x61AF7 and sub_6B2B0 exe 0x61650 make: 191F:037E, sub_6BCD2, sub_36C07, sub_3B1F6, sub_79C49, 4272:0020, 41B4:0025, sub_8F535, sub_866C7, 42DB:0048,
// sub_7CBF0, 428A:0025 and sub_28D26
public sealed record CommandBarServices(ScreenOpenServices Screen, ScreenHandles Handles, Action<int, int, int> InterfaceFrame, Func<int, int, string, int, string?[], int> Menu, Func<GuiMessage, Action?, int> Hud,
    Action<short> Spells, Action<short> Effects, Action Options, Action LoadGame, Action SaveGame, Action Stop, Action<short> Highlight);

// The command bar's opener (overlay 165).
public sealed partial class CommandBarWindow
{
    /// <summary>The window template of the bar and its position.</summary>
    // orig: the operands of sub_6BCD2 in sub_6B757 (0x2904, the dword 0x2A0037)
    public const int Template = 0x2904;
    public const int WindowX = 0x37;
    public const int WindowY = 0x2A;

    /// <summary>The frame of the interface frame picture the bar's background is, and the surface it is drawn on.</summary>
    // orig: 191F:037E(1, 1, 0)
    public const int BackgroundFrame = 1;
    public const int ScreenSurface = 1;

    /// <summary>The input mode the bar is opened in.</summary>
    public const int InputMode = 2;

    /// <summary>The message of the fatal exit when the window cannot be made.</summary>
    public const int OpenFailedMessage = 0xD3C;

    /// <summary>The button that gathers the party after the leader or lets it go (the followers' button).</summary>
    public const int FollowersControl = 0x2849;

    private const int WaitCursor = 1;

    /// <summary>The bar's window as a GUI window, or null while there is none.</summary>
    // orig: the far pointer 38CC:0000 (and DS:11A4 while the bar is the active window)
    public GuiOpenWindow? GuiWindow { get; set; }

    /// <summary>
    /// Opens the bar: the scene is suspended, the background frame is drawn, the window comes up with its message callback and draw hook, the buttons get the hover callback, the
    /// help line is cleared, the window is shown and the followers' button is put in the state the party's mode asks for.
    /// </summary>
    /// <param name="services">what the opener works through</param>
    // orig: sub_6B757 exe 0x61AF7 (symbolic assembly read against the disassembly; far 420D:0020): sub_27B2A, the hold counter, 191F:037E(1, 1, 0), sub_29D26(2), sub_6BCD2(0x2904, 0x37,
    // 0x2A, 420D:0039) into 38CC:0000 and DS:11A4, sub_36C07 (4272:0098); a null window ends in the fatal exit sub_520A4(0xD3C); sub_79C49(420D:0039); the user field 420D:0034 (sub_3B1F6) of the
    // controls 0x27D9..0x27E3 and 0x27E5..0x27EB; sub_6BB32 (ClearHelp, 0x2843); sub_364D8; the followers' button 0x2849: the states 1 then 0 with DS:1168 set, else 4 then 5 (sub_3A8EA), and the
    // state 1 with the party mode word DS:09039C set; sub_284FD(1); the cursor sub_6C103(0x11771); sub_284BD(1)
    // DIVERGENCE: the hold counter, the registration of the callback (sub_79C49) and the release are the host's (replaced.csv). The bar is marked open (IsOpen)
    public void Open(CommandBarServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var screen = services.Screen;
        World.SuspendScene();
        services.InterfaceFrame(ScreenSurface, BackgroundFrame, 0);
        screen.SetInputMode(InputMode);
        var window = screen.OpenWindow(Template, WindowX, WindowY, services.Handles.Message);
        GuiWindow = window;
        if (window is null)
        {
            ScreenOpening.Fatal(screen, OpenFailedMessage);
            return;
        }
        Window = screen.Canvas(window);
        IsOpen = true;
        GuiWindowCallbacks.SetBeforeControlsCallback(window, services.Handles.BeforeControls);
        for (var control = BarControl; control <= LastButton; control++)
        {
            window.Controls.SetUserData(control, services.Handles.ListButton);
        }
        for (var control = FirstSecondButton; control <= LastSecondButton; control++)
        {
            window.Controls.SetUserData(control, services.Handles.ListButton);
        }
        ClearHelp(Window, HelpControl);
        screen.Gui.ShowWindow(window);
        ShowFollowers(window.Controls);
        if (screen.PartyMode() != 0)
        {
            window.Controls.SetState(FollowersControl, GuiButtonState.Disable);
        }
        screen.Display.Present();
        screen.SelectCursor(ScreenOpening.DefaultCursor, WaitCursor);
    }

    // the followers' button as the party's mode shows it: hidden then shown while the followers are placed, else pressed then released
    private void ShowFollowers(GuiControls controls)
    {
        if (World.PlaceFollowers)
        {
            controls.SetState(FollowersControl, GuiButtonState.Disable);
            controls.SetState(FollowersControl, GuiButtonState.Enable);
        }
        else
        {
            controls.SetState(FollowersControl, GuiButtonState.Press);
            controls.SetState(FollowersControl, GuiButtonState.Release);
        }
    }
}
