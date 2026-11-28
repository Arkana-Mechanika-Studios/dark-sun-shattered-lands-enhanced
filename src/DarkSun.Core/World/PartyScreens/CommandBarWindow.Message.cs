using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World.PartyScreens;

// The command bar's message callback (overlay 165): what each of its buttons does.
public sealed partial class CommandBarWindow
{
    /// <summary>The buttons of the bar.</summary>
    public const int StatisticsButton = ScreenButton.Statistics;
    public const int GameMenuButton = 0x283D;
    public const int FileMenuButton = 0x283E;
    public const int OptionsButton = 0x283F;
    public const int MapButton = 0x2841;
    public const int CentreButton = 0x2842;
    public const int ExitButton = ScreenButton.Exit;
    public const int ExploreButton = 0x2846;
    public const int ScenesButton = 0x2847;
    public const int CombatButton = 0x2848;
    public const int InventoryButton = ScreenButton.Inventory;
    public const int SpellsButton = ScreenButton.Spells;
    // see HudCallbacks.BarEffectsButton: 0x2C2A here, 0x2C2B in the character screens' button row
    public const int BarEffectsButton = 0x2C2A;

    /// <summary>The key (a BIOS key word) the bar leaves alone: Tab.</summary>
    public const int IgnoredKey = 0xF09;

    private const int MenuX = 0x5C;
    private const int MenuY = 0x47;
    private const int GameMenuTitle = 0xCFB;
    private const int GameMenuCombatTitle = 0xCF0;
    private const int GameMenuFirst = 0xD0C;
    private const int GameMenuSecond = 0xD11;
    private const int GameMenuThird = 0xD16;
    private const int FileMenuTitle = 0xC7E;
    private const int FileMenuCombatTitle = 0xD1D;
    private const int FileMenuFirst = 0xD2F;
    private const int FileMenuSecond = 0xD0C;
    private const int FileMenuThird = 0xD34;
    private const int HoverPasses = 3;

    // the input modes the three mode buttons set
    private const int ExploreMode = 1;
    private const int ScenesMode = 2;
    private const int CombatMode = 4;

    /// <summary>
    /// The bar's message callback. A close request takes the bar away. A key other than Tab goes to the interface's common callback. A control message presses the button and does what
    /// it is for: the followers' toggle, the game menu and the file menu (pop-ups), the options, the map, the three input modes, the party's screens, the exit and the centring on the
    /// leader. Every path but the close request ends with the input flushed and the answer 0 (a menu that quits answers -1).
    /// </summary>
    /// <param name="message">the GUI message: the event in word 0, the control in word 1 and the key in word 6</param>
    /// <param name="services">what the callback works through</param>
    // orig: sub_6B2B0 exe 0x61650 (symbolic assembly read against the disassembly; the jump table at overlay offset 0x46F read from the executable: the controls 0x283C, 0x283D, 0x283E, 0x283F,
    // 0x2841, 0x2842, 0x2844, 0x2846, 0x2847, 0x2848, 0x2849, 0x2C28, 0x2C29 and 0x2C2A): event 1 closes the bar (sub_6B8E7) and answers -1; event 6 passes every key but 0xF09 on to 4272:0020 with
    // the bar's closer 420D:002F; event 2: a control other than 0 and 0x2849 gets the state 4 and the display is exchanged; the cases below
    // DIVERGENCE: the display release sub_284BD(1) after the mode buttons' and the exit button's close is the host's (replaced.csv)
    // C: the pop-up menus' first label is the null pointer in combat; the answer 2 of the game menu answers -1 for the whole callback
    // UNCERTAIN: the names of the buttons (the bar has none in the original); that DS:54FE set to 1 before the save selector is the "stopped" word of ISaveMenuServices (CommandBarServices.Stop)
    // C: the file menu's third answer sets DS:116A (GameWorld.GameOver); `_main` tests it on every pass of its loop and goes back to the title (the host's WorldWindow.QuitToTitle)
    public int Message(GuiMessage message, CommandBarServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var screen = services.Screen;
        switch (message.Event)
        {
            case GuiEvent.Close:
                Close();
                return -1;
            case GuiEvent.Key:
                if (message.KeyWord != IgnoredKey)
                {
                    services.Hud(message, Close);
                }
                break;
            case GuiEvent.Control:
                var control = message.ControlId;
                if (control != 0 && control != FollowersControl)
                {
                    Bar.Controls.SetState(control, GuiButtonState.Press);
                    screen.Display.Present();
                }
                if (Control(control, services) is { } answer)
                {
                    return answer;
                }
                break;
        }
        screen.Input.FlushInput();
        return 0;
    }

    // the cases of event 2: null to go on to the end of the callback, else the callback's answer
    private int? Control(int control, CommandBarServices services)
    {
        var world = World;
        var screen = services.Screen;
        var selected = world.Registers.SelectedActor;
        switch (control)
        {
            case FollowersControl:
                if (world.Registers.Mode != 0)
                {
                    return null;
                }
                if (world.PlaceFollowers)
                {
                    world.CombatMove.Start.Disband(false);
                }
                else
                {
                    world.CombatMove.Start.Gather(false);
                }
                Bar.Controls.CycleButton(FollowersControl, world.PlaceFollowers ? 0 : 1);
                return null;
            case GameMenuButton:
                var inCombat = world.Registers.Mode != 0;
                var answer = services.Menu(MenuX, MenuY, Text(inCombat ? GameMenuCombatTitle : GameMenuTitle), 1, [inCombat ? null : Text(GameMenuFirst), Text(GameMenuSecond), Text(GameMenuThird)]);
                switch (answer)
                {
                    case 1:
                        Close();
                        services.Stop();
                        services.SaveGame();
                        return null;
                    case 2:
                        Close();
                        world.Screens.ModalLoopRunning = false;
                        return -1;
                    default:
                        Restore(control, services);
                        return null;
                }
            case FileMenuButton:
                var combat = world.Registers.Mode != 0;
                var chosen = services.Menu(MenuX, MenuY, Text(combat ? FileMenuCombatTitle : FileMenuTitle), 1, [Text(FileMenuFirst), combat ? null : Text(FileMenuSecond), Text(FileMenuThird)]);
                switch (chosen)
                {
                    case 1:
                        Close();
                        services.LoadGame();
                        return null;
                    case 2:
                        Close();
                        services.SaveGame();
                        return null;
                    case 3:
                        Close();
                        world.SetGameOverFlag(true);
                        return null;
                    default:
                        Restore(control, services);
                        return null;
                }
            case OptionsButton:
                Bar.Controls.SetState(control, GuiButtonState.Release);
                screen.Display.Present();
                Close();
                services.Options();
                return null;
            case MapButton:
                Close();
                world.Automap.Open();
                return null;
            case ExploreButton:
                Mode(ExploreMode, services);
                return null;
            case ScenesButton:
                Mode(ScenesMode, services);
                return null;
            case CombatButton:
                Mode(CombatMode, services);
                return null;
            case StatisticsButton:
                Close();
                world.Screens.OpenStatistics(selected);
                return null;
            case InventoryButton:
                Close();
                world.Screens.OpenInventory(selected, ObjectStore.NoObject);
                return null;
            case SpellsButton:
                Bar.Controls.SetState(control, GuiButtonState.Press);
                screen.Display.Present();
                Close();
                services.Spells(selected);
                return null;
            case BarEffectsButton:
                Bar.Controls.SetState(control, GuiButtonState.Press);
                screen.Display.Present();
                Close();
                services.Effects(selected);
                return null;
            case ExitButton:
                Close();
                world.ResumeScene();
                screen.Gui.RefreshDisplay();
                return null;
            case CentreButton:
                Close();
                world.ResumeScene();
                screen.Gui.RefreshDisplay();
                world.Engine.View.CenterOn(selected, 1);
                for (var pass = 0; pass < HoverPasses; pass++)
                {
                    services.Highlight(selected);
                }
                return null;
            default:
                return null;
        }
    }

    // a mode button: the input mode is set, the bar is taken away, the scene resumes and the display is refreshed (the release sub_284BD(1) is the host's)
    private void Mode(int mode, CommandBarServices services)
    {
        World.Engine.Input.Set((short)mode);
        Close();
        World.ResumeScene();
        services.Screen.Gui.RefreshDisplay();
    }

    // a menu that was cancelled: the bar is shown again, its button released and the followers' button put back in the state its mode shows
    private void Restore(int control, CommandBarServices services)
    {
        if (GuiWindow is { } window)
        {
            services.Screen.Gui.ShowWindow(window);
        }
        Bar.Controls.SetState(control, GuiButtonState.Release);
        if (World.Registers.Mode != 0)
        {
            Bar.Controls.SetState(FollowersControl, GuiButtonState.Disable);
        }
        else
        {
            ShowFollowers(Bar.Controls);
        }
    }

    private string Text(int offset) => Data.Text(offset);
}
