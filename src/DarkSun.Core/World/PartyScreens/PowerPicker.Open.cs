using DarkSun.Core.Frontend;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The opening of the power picker (overlay 196) and the run that wraps it for a member who has powers to pick.
public sealed partial class PowerPicker
{
    /// <summary>The window template of the power picker and its position.</summary>
    // orig: the operands of sub_6BCD2 in sub_8D71E (0x445D, the dword 0x2B0050)
    public const int Template = 0x445D;
    public const int WindowX = 0x50;
    public const int WindowY = 0x2B;

    /// <summary>The frame set the picker draws its buttons from, and the input mode it is opened in.</summary>
    public const int FrameSet = PieceBitmaps.ScreenFrames;
    public const int InputMode = 4;

    /// <summary>The class whose level says how many powers there are to pick.</summary>
    public const int PowerClass = 0xC;

    private const int NameControl = PartyStripControls.HeaderLabelB;
    private const int FirstWord = 0x30FA;

    /// <summary>The picker's window as a GUI window while it is open, or null.</summary>
    // orig: the far pointer 40B0:0000 (Window holds the same window as the host's canvas)
    public GuiOpenWindow? GuiWindow { get; set; }

    /// <summary>
    /// Opens the picker for a member: the member becomes the one the screens work on, the frame set is loaded, the label's lines are forgotten, the scene is suspended and the window
    /// comes up with the window events and the list's draw; the picks left and the name of the member's power group are written on it, the window is shown, the label drawn and the
    /// display presented.
    /// </summary>
    /// <param name="member">the party slot</param>
    /// <param name="services">what the opener works through</param>
    // orig: sub_8D71E exe 0x85F6E (symbolic assembly read against the disassembly; far 430A:0020): 3931:025B = the member, DS:119C / DS:11A0 = its records, sub_7BD24(8) into 3931:002F,
    // DS:9B7A / 9B7E = 0, sub_27B2A, sub_29D26(4), sub_6BCD2(0x445D, 0x50, 0x2B, 430A:0048) into 40B0:0000 and DS:11A4, sub_36BD7 (430A:0061), the picks "%d" (DS:3021, the byte DS:4AEC)
    // in the control 0x2C37 (sub_3A9CA) at state 1 (sub_3A8EA), the power group's name (the table DS:30FA, four bytes an entry, indexed by DS:9CE2 + the member) in the control 0x2C38,
    // sub_364D8, the label (sub_8D479: y 0x46, width 0x9F, colours 0xD3, 0xFE, 0xD0; the text DS:3026 and the member's name), sub_284FD(1), the cursor sub_6C103(0x11771), sub_284BD(1)
    // C: the picks are the signed byte DS:4AEC
    // DIVERGENCE: the records DS:119C / 11A0 are the slot's (CharacterScreens.ActiveActor); the release sub_284BD is the host's. After the window opener's fatal exit returned the picker
    // is not set up
    public void Open(int member, ScreenOpenServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var world = World;
        world.Inventory.State.SelectedActor = (short)member;
        world.Screens.ActiveActor = (short)member;
        world.ScreenWindow.Frames = services.LoadPieces(FrameSet);
        LabelFirst = null;
        LabelSecond = null;
        world.SuspendScene();
        services.SetInputMode(InputMode);
        var window = services.OpenWindow(Template, WindowX, WindowY, WindowEvent);
        GuiWindow = window;
        if (window is null)
        {
            return;
        }
        var canvas = services.Canvas(window);
        Window = canvas;
        GuiWindowCallbacks.SetAfterControlsCallback(window, _ => RedrawList());
        canvas.SetControlText(PicksControl, PrintfFormatter.Format(Data.Text(PicksFormat), (short)(sbyte)world.HudText.LevelOrPicks));
        window.Controls.SetState(PicksControl, 1);
        canvas.SetControlText(NameControl, Data.Text(Data.Word(FirstWord + ((sbyte)State.PowerGroup[member] << 2))));
        services.Gui.ShowWindow(window);
        DrawLabel(canvas, LabelY, LabelWidth, LabelForeground, LabelShade, LabelErase, Data.Text(PickText), GameText.CString(world.CombatRecords.Combatant(member)[CombatRecords.NameOffset..]));
        services.Display.Present();
        services.SelectCursor(ScreenOpening.DefaultCursor, 1);
    }

    /// <summary>
    /// Runs the picker for a member who has powers to pick: the picks to make come from the member's level in the power class (one, two when it is 4, and one more when it is odd),
    /// the picker opens, and its messages are polled and dispatched until it is taken down.
    /// </summary>
    /// <param name="member">the party slot</param>
    /// <param name="services">what the opener works through</param>
    /// <param name="poll">the GUI's message poll</param>
    // orig: sub_8D69C exe 0x85EEC (matched C, far 430A:0057): r_dx = sub_6872F(member, 0xC); a nonzero level sets DS:4AEC to 1, 2 more... (4 adds one, an odd one adds one) and opens the
    // picker (sub_8D71E); then, while 40B0:0000 is set, a poll (sub_35C75) that answers 0 dispatches its message (sub_35A17)
    public void Run(int member, ScreenOpenServices services, GuiPollMessage poll)
    {
        ArgumentNullException.ThrowIfNull(poll);
        var level = CombatStats.SkillLevel(World.Objects, member, PowerClass);
        if (level != 0)
        {
            World.HudText.LevelOrPicks = 1;
            if (level == 4)
            {
                World.HudText.LevelOrPicks++;
            }
            if ((level & 1) != 0)
            {
                World.HudText.LevelOrPicks++;
            }
            Open(member, services);
        }
        while (GuiWindow is { } running && Window is not null)
        {
            if (poll(running, out var message) == 0)
            {
                services.Dispatcher.DispatchAndPresent(message, services.Display);
            }
        }
    }
}
