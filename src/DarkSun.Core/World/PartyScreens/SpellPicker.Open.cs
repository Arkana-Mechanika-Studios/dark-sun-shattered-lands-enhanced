using DarkSun.Core.Frontend;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The opening of the spell picker (overlay 196) and the run that wraps it for a member who has spells to learn.
public sealed partial class SpellPicker
{
    /// <summary>The window template of the spell picker and its position.</summary>
    // orig: the operands of sub_6BCD2 in sub_8CF21 (0x445C, the dword 0x290041)
    public const int Template = 0x445C;
    public const int WindowX = 0x41;
    public const int WindowY = 0x29;

    /// <summary>The ICON chunk the picker's frame set is read from, and the input mode it is opened in.</summary>
    // orig: vm_resource_read('ICON', 0x3B00) into 3931:002F
    public const int FrameIcon = 0x3B00;
    public const int InputMode = 6;

    /// <summary>The status from which a member can no longer learn.</summary>
    public const int FirstUnableStatus = (int)CombatStatus.Dead;

    private const int NameControl = 0x4394;

    /// <summary>
    /// Opens the picker for a member: the member becomes the one the screens work on, the frame set is read, the label's lines are forgotten, the scene is suspended and the window
    /// comes up with the window events and the list's draw; the highest spell level the member can learn is written on the level button (hidden at level 1), the window is shown, the
    /// label drawn and the display presented.
    /// </summary>
    /// <param name="member">the party slot</param>
    /// <param name="services">what the opener works through</param>
    // orig: sub_8CF21 exe 0x85771 (symbolic assembly read against the disassembly; far 430A:0025): 3931:025B = the member, DS:119C / DS:11A0 = its records, the ICON 0x3B00 read into
    // 3931:002F (vm_resource_read), DS:9B7A / 9B7E = 0, sub_27B2A, sub_29D26(6), sub_6BCD2(0x445C, 0x41, 0x29, 430A:0070) into 40B0:0000 and DS:11A4, sub_36BD7 (430A:006B), DS:4AEC =
    // (sub_6872F(member, 0xB) + 1) as a byte shifted right once (arithmetic), "LEVEL %d" (DS:2FCE) of it in the control 0x4394 (sub_3A9CA) and its state 1 (sub_3A8EA) when it is 1,
    // sub_364D8, the label (sub_8D479: y 0x51, width 0xBD, colours 0x81, 0x96, 0x99; the text DS:2FD7 and the member's name), sub_284FD(1), the cursor sub_6C103(0x11771), sub_284BD(1)
    // C: the level is a signed byte shifted arithmetically
    // DIVERGENCE: the records DS:119C / 11A0 are the slot's (CharacterScreens.ActiveActor); the release sub_284BD is the host's. After the window opener's fatal exit returned the picker
    // is not set up
    public void Open(int member, ScreenOpenServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var world = World;
        var picker = world.PowerPicker;
        world.Inventory.State.SelectedActor = (short)member;
        world.Screens.ActiveActor = (short)member;
        world.ScreenWindow.Frames = Presentation.LoadIcon(FrameIcon);
        picker.LabelFirst = null;
        picker.LabelSecond = null;
        world.SuspendScene();
        services.SetInputMode(InputMode);
        var window = services.OpenWindow(Template, WindowX, WindowY, WindowEvent);
        picker.GuiWindow = window;
        if (window is null)
        {
            return;
        }
        var canvas = services.Canvas(window);
        picker.Window = canvas;
        GuiWindowCallbacks.SetAfterControlsCallback(window, _ => BuildList());
        var level = unchecked((sbyte)(CombatStats.SkillLevel(world.Objects, member, LevelClass) + 1));
        world.HudText.LevelOrPicks = (sbyte)(level >> 1);
        canvas.SetControlText(NameControl, PrintfFormatter.Format(Data.Text(LevelFormat), (short)world.HudText.LevelOrPicks));
        if (world.HudText.LevelOrPicks == 1)
        {
            window.Controls.SetState(NameControl, GuiButtonState.Disable);
        }
        services.Gui.ShowWindow(window);
        picker.DrawLabel(canvas, LabelY, LabelWidth, LabelForeground, LabelShade, LabelErase, Data.Text(PickText), GameText.CString(world.CombatRecords.Combatant(member)[CombatRecords.NameOffset..]));
        services.Display.Present();
        services.SelectCursor(ScreenOpening.DefaultCursor, 1);
    }

    /// <summary>
    /// Runs the picker for a member who has spells to learn: a member in condition whose highest spell level with something to learn is found gets the picker, and its messages are
    /// polled and dispatched until it is taken down.
    /// </summary>
    /// <param name="member">the party slot</param>
    /// <param name="services">what the opener works through</param>
    /// <param name="poll">the GUI's message poll</param>
    // orig: sub_8CD10 exe 0x85560 (matched C, far 430A:005C): 3931:025B = the member; the level r = sub_6872F(member, 0xB), nothing for 0 or less; nothing for a status (the combat record's byte
    // +28, signed) of 5 or more; from r down to 1 the first level with sub_67D61 (SpellLists.LearnableCount, kind 1) nonzero; none: nothing; then sub_8CF21 and, while 40B0:0000 is set,
    // a poll (sub_35C75) that answers 0 dispatches its message (sub_35A17); sub_67D61 is given the picker's list buffer
    // C: the level is a signed int; the group passed on is its low byte
    public void Run(int member, ScreenOpenServices services, GuiPollMessage poll)
    {
        ArgumentNullException.ThrowIfNull(poll);
        var world = World;
        world.Inventory.State.SelectedActor = (short)member;
        var level = CombatStats.SkillLevel(world.Objects, member, LevelClass);
        if (level <= 0 || (sbyte)world.CombatRecords.Combatant(member)[CombatRecords.Status] >= FirstUnableStatus)
        {
            return;
        }
        var found = false;
        while (level != 0 && !found)
        {
            // orig: sub_8CD10 passes the picker's own list (3931:0007) to sub_67D61, so each level it tries leaves its spells there; the list of the level the picker then builds
            // overwrites only its own count of entries (a tail of a higher level's list stays, as in the original's memory)
            if (world.SpellLists.Learnable(member, Spells, SpellKinds, (sbyte)level) != 0)
            {
                found = true;
                break;
            }
            level--;
        }
        if (!found)
        {
            return;
        }
        Open(member, services);
        do
        {
            if (world.PowerPicker.GuiWindow is { } running && poll(running, out var message) == 0)
            {
                services.Dispatcher.DispatchAndPresent(message, services.Display);
            }
        }
        while (world.PowerPicker.Window is not null);
    }
}
