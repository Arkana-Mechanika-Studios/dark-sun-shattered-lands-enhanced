using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>The handlers a party screen's opener gives its window.</summary>
/// <param name="Message">the window's message callback</param>
/// <param name="AfterControls">the callback that runs after the window's controls are drawn (it draws the screen's list)</param>
/// <param name="BeforeControls">the callback that runs before the window's controls are drawn (the window's draw hook)</param>
/// <param name="ListButton">the value stored in the user field of the list buttons (the handle of their callback; the exe offset of the function, as the other screens use)</param>
// orig: the far pointers the openers sub_866C7 exe 0x7E8A7 and sub_8F535 exe 0x88015 push: 42D6:002F, 42D6:0043 and 42D6:0034 (effect screen), 4319:003E, 4319:0052 and
// 4319:0043 (spell screen), and 4272:00A2 (both)
// UNCERTAIN: which functions the overlay stubs 42D6:002F / 0043, 4319:003E / 0052 / 0043 and 4272:00A2 reach (the stub tables are not read): the callbacks are supplied by
// the screen's host. The effect screen's list button is sub_86AB7 exe 0x7EC97 (EffectScreen.ButtonCallback)
public sealed record ScreenHandles(Func<GuiMessage, int> Message, Func<GuiOpenWindow, int> AfterControls, Func<GuiOpenWindow, int> BeforeControls, uint ListButton);

/// <summary>What the openers of the effect screen and of the spell and psionic screen work through.</summary>
/// <param name="Gui">the GUI manager, which shows the window</param>
/// <param name="Services">the GUI's shared services (draw services, error state, interaction)</param>
/// <param name="Dispatcher">the GUI dispatcher whose idle callback the screen sets</param>
/// <param name="Input">the input queue</param>
/// <param name="Display">the display exchange</param>
/// <param name="OpenWindow">opens a window of a template at a position with a message callback (<c>WindowOpener.Open</c>)</param>
/// <param name="Canvas">the host's drawing window for a GUI window</param>
/// <param name="SetInputMode">sets the input mode, which names the colours the interface paints with</param>
/// <param name="SelectCursor">chooses the cursor image: the resource and its kind (<c>CursorSelector.Select</c>)</param>
/// <param name="DrawBackdrop">draws the picture behind the screen on the working page</param>
/// <param name="LoadPieces">loads a picture of the interface table (<c>PieceBitmaps.Load</c>)</param>
/// <param name="EnableDisplay">sets the display exchange's enable word</param>
/// <param name="ModeButton">the word of the data segment of overlay 3781 that picks the pressed button of the lower row (DS 3781:489D64)</param>
/// <param name="PartyMode">the party mode word (DS:09039C)</param>
/// <param name="Fatal">the host's fatal-error exit, called with the message number; the default throws</param>
// orig: the calls the two openers make: sub_6BCD2 (WindowOpener.Open), sub_70E80, sub_29D26, sub_6C103, sub_7BD24, sub_364D8, sub_35742, sub_284FD; the word DS:3CD4
public sealed record ScreenOpenServices(GuiManager Gui, GuiManagerServices Services, GuiDispatcher Dispatcher, InputQueue Input, IGuiDisplay Display,
    Func<int, int, int, Func<GuiMessage, int>?, GuiOpenWindow?> OpenWindow, Func<GuiOpenWindow, IWindowCanvas> Canvas, Action<int> SetInputMode, Action<int, int> SelectCursor,
    Action DrawBackdrop, Func<int, IPieceBitmap?> LoadPieces, Action EnableDisplay, Func<int> ModeButton, Func<short> PartyMode, Action<int>? Fatal = null);

/// <summary>The window set-up the two openers share.</summary>
internal static class ScreenOpening
{
    // the window template of both screens and its position
    public const int Template = 0x2CEC;
    public const int WindowX = 0;
    public const int WindowY = 9;

    // the cursor resource the opener leaves (the high word 1 of 0x11771 names the ICON kind), the picture table index of the frame set and the input mode
    public const int DefaultCursor = GuiCursorResource.Default;
    public const int FrameSet = PieceBitmaps.ScreenFrames;
    public const int InputMode = 4;

    // the controls the openers set up
    public const int ListFirst = ScreenIds.FirstListControl;
    public const int ListMask = 0x66;
    public const int StripControl = HudHelp.StripControl;
    public const int FirstStat = 0x2BFD;
    public const int LastStat = 0x2C02;
    public const int FirstScreenButton = 0x27E5;
    public const int LastScreenButton = 0x27EB;
    public const int HeaderControl = PartyStripControls.Header;
    public const int HeaderLabelA = PartyStripControls.HeaderLabelA;
    public const int HeaderLabelB = PartyStripControls.HeaderLabelB;
    public const int FirstPortrait = PartyStripControls.FirstPortrait;
    public const int PressedButton = GuiButtonState.Press;
    public const int HiddenState = GuiButtonState.Disable;
    public const int SceneSuspended = 2;
    public const int FatalOpenFailed = 0x2321;

    // the user-field value of the controls the help line handles (the function sub_78B2D exe 0x6FE3D, HudHelp.Callback)
    public const uint HelpHandle = 0x6FE3D;

    /// <summary>The help line's callback as a GUI callback.</summary>
    public static Func<GuiMessage, int> Help(GameWorld world) =>
        message => world.HudHelp.Callback(message.ToArray().Select(word => (short)word).ToArray());

    /// <summary>The first button a screen's mode-dependent button list starts at: 0x27E5 while the scene is suspended, else 0x27E6.</summary>
    public static int FirstSceneButton(GameWorld world) => world.SceneMode == SceneSuspended ? FirstScreenButton : FirstScreenButton + 1;

    public static void Fatal(ScreenOpenServices services, int message) =>
        (services.Fatal ?? (code => throw new Scripting.ScriptFatalException($"Fatal error, message 0x{code:X}: a screen could not be opened.")))(message);

    /// <summary>The buttons the help line handles get its handle as their user field: the strip, the six stat buttons and the screen buttons.</summary>
    public static void HelpControls(GuiControls controls, GameWorld world)
    {
        controls.SetUserData(StripControl, HelpHandle);
        for (var id = FirstStat; id <= LastStat; id++)
        {
            controls.SetUserData(id, HelpHandle);
        }
        for (var id = FirstSceneButton(world); id <= LastScreenButton; id++)
        {
            controls.SetUserData(id, HelpHandle);
        }
    }

    /// <summary>Sets a button's state in a window.</summary>
    public static void State(GuiOpenWindow window, int control, int state) => window.Controls.SetState(control, state);

    /// <summary>Sets a button's label in a window.</summary>
    public static void Label(ScreenOpenServices services, GuiOpenWindow window, int control, string text) =>
        window.SetButtonLabel(control, text, services.Services.Draw, services.Services.Interaction.Target as GuiControlRecord, services.Services.Errors);
}
