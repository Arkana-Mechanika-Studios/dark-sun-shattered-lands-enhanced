using DarkSun.Core.Frontend;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The events of the psionic power picker (overlay 196): its window's events, its list buttons' events and the taking down of the picker window, which the spell picker
// shares.
public sealed partial class PowerPicker
{
    /// <summary>The control of the group title button (0x2C38): pressing it shows the next group of powers.</summary>
    public const int GroupControl = HudText.LevelControl;

    /// <summary>The control of the picks-left label (0x2C37).</summary>
    public const int PicksControl = PartyStripControls.HeaderLabelA;

    /// <summary>The control of the exit button (0x4396).</summary>
    public const int ExitControl = ScreenIds.CloseControl;


    /// <summary>The groups the title button cycles through.</summary>
    public const int Groups = 3;

    // the data-segment texts the events use
    private const int GroupTitles = 0x30FA;
    private const int ExitText = 0x300C;
    private const int CancelText = 0x3011;
    private const int MoreTitle = 0x303C;
    private const int LearnText = 0x2FE7;
    private const int EnhanceFormat = 0x304A;
    private const int EnhancedText = 0x305E;
    private const int LearnedText = 0x306A;
    private const int PickText = 0x3026;
    private const int PicksFormat = 0x3021;

    // the label the buttons write: the line, the width it is centred in and its colours
    private const int LabelY = 0x46;
    private const int LabelWidth = 0x9F;
    private const int LabelForeground = 0xD3;
    private const int LabelShade = 0xFE;
    private const int LabelErase = 0xD0;

    // the frames of the frame set a button draws over itself: the hover look and the plain one
    private const int HoverFrame = 8;
    private const int PlainFrame = 5;

    // the item description the right button opens: the power's number plus this is the counter whose icon and text it shows
    private const int DescriptionBase = 0x8B;

    // the power record: the byte that names the ability and the adjustment, and the combat record's name
    private const int AbilityByte = 0;
    private const int AbilityMask = 7;
    private const int AdjustmentShift = 3;

    // the status bits the right button gives every list button back
    private const int RestoredMask = 0x66;

    /// <summary>
    /// Takes the picker window down (shared by the power picker and the spell picker): the item details window is closed when it is open, the picker's window is
    /// closed, the frame set is given up, the window pointers are cleared, the scene is resumed and the display refreshed.
    /// </summary>
    // orig: sub_8D3FA exe 0x85C4A (matched C)
    // sub_92316 when 40DF:0000 is set; sub_6BC8F (40B0:0000, 1) when that is set; the frame set 3931:002F freed (sub_3FB3C) and
    // cleared when set; 40B0:0000 = DS:11A4 = 0; sub_27CC9 (GameWorld.ResumeScene) and sub_39A8E (GuiManager.RefreshDisplay)
    // DIVERGENCE: the memory of the frame set is the runtime's (replaced.csv sub_3FB3C), so it is only forgotten; DS:11A4 (the active window) is not held by the rewrite's
    // screens (the picker's window is Window), so clearing it has no counterpart; without a GUI manager (World.PartyGui) the display is not refreshed
    public void Close()
    {
        if (World.ItemUse.DetailsOpen)
        {
            World.ItemUse.CloseDetails();
        }
        if (Window is not null)
        {
            Presentation.ClosePickerWindow();
        }
        World.ScreenWindow.Frames = null;
        Window = null;
        World.ResumeScene();
        World.PartyGui?.RefreshDisplay();
    }

    /// <summary>The entry the picker's callbacks close it through: the picker window is taken down.</summary>
    // orig: sub_8DA5D exe 0x862AD (mechanical asm, 9 bytes): push cs and the near call of sub_8D3FA (<see cref="Close"/>)
    public void CloseWindow() => Close();

    /// <summary>
    /// The events of the power picker's window. A close request takes the picker down and answers -1. The group title button shows the next group of powers
    /// (0, 1, 2 and 0 again) and draws the window again; the exit button asks to confirm, closes the picker on the first answer and draws the window again on any other.
    /// Every other message does nothing.
    /// </summary>
    /// <param name="message">The GUI message: the event in word 0 and the control in word 1.</param>
    /// <returns>-1 when the picker was closed by a close request, else 0.</returns>
    // orig: sub_8DA66 exe 0x862B6 (mechanical asm; the window callback)
    // event 1 closes (sub_8DA5D) and answers 0xFFFF; event 2 with the control 0x2C38: the byte
    // DS:9CE2 + 3931:025B is incremented and set to 0 when it is 3 or more (a signed compare), the control 0x2C38 of DS:11A4 is given the text of the far pointer at
    // DS:30FA + 4 * the byte (sub_3A9CA), then the window is drawn again (sub_364D8); with the control 0x4396 the button menu sub_5F861 (x 0x5C, y 0x47, the title
    // DS:303C, cancel allowed, the labels DS:300C and DS:3011 and a null third) is asked: 1 closes the picker (sub_8DA5D) and goes on, any other answer draws the window
    // again; every message ends with sub_29325 and the answer 0 except the close request
    // sub_29325 flushes the keyboard queue (sub_3FCAD) after every message but the close request, the ignored ones included (the differential oracle,
    // contracts/differential/party-v1-20: 6,704 cases); the host gives it as FlushInput. The host's event queue is not touched. DIVERGENCE: the menu is the world's button menu (GameWorld.AskButtons: the host's popup, else ICombatHost.Menu,
    // "sub_5F861"; sub_5F861 itself is not ported): its place (x 0x5C, y 0x47), the cancel button and the missing third button are the host's
    public int WindowEvent(GuiMessage message)
    {
        var answer = HandleWindowEvent(message);
        if (message.Event != GuiEvent.Close)
        {
            FlushInput?.Invoke();
        }
        return answer;
    }

    /// <summary>Empties the keyboard queue (sub_29325, <c>InputQueue.FlushInput</c>); the host's, null for none.</summary>
    // orig: sub_29325 (InputQueue.FlushInput)
    public Action? FlushInput { get; set; }

    private int HandleWindowEvent(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Close:
                CloseWindow();
                return -1;
            case GuiEvent.Control when message.ControlId == GroupControl:
                var actor = World.Inventory.State.SelectedActor;
                var groups = State.PowerGroup;
                groups[actor]++;
                if ((sbyte)groups[actor] >= Groups)
                {
                    groups[actor] = 0;
                }
                Picker.SetControlText(GroupControl, Data.Text(Data.Word(GroupTitles + 4 * (sbyte)groups[actor])));
                Picker.Redraw();
                return 0;
            case GuiEvent.Control when message.ControlId == ExitControl:
                if (World.AskButtons(Data.Text(MoreTitle), [Data.Text(ExitText), Data.Text(CancelText)]) == 1)
                {
                    CloseWindow();
                }
                else
                {
                    Picker.Redraw();
                }
                return 0;
            default:
                return 0;
        }
    }

    /// <summary>
    /// The events of a power button of the list. The pointer entering shows the power's name with "LEARN" or, for a power the member knows, "ENHANCE TO LEVEL n"; the
    /// pointer leaving draws the plain frame and the prompt; a press learns or enhances the power, writes the result, counts a pick off and closes the picker when none is
    /// left; the right button shows the power's description.
    /// </summary>
    /// <param name="message">The button's message: the control in word 1 and the action in word 2 (<see cref="GuiPointerAction.Enter"/>, <see cref="GuiPointerAction.Leave"/>, <see cref="GuiPointerAction.Release"/>, <see cref="GuiPointerAction.RightRelease"/>).</param>
    /// <returns>-1 when the last pick closed the picker, else 0.</returns>
    // orig: sub_8DB29 exe 0x86379 (mechanical asm; the callback sub_8D8B7 stores for the buttons, 430A:0052)
    // the control less 0x2BCD indexes the list DS:9B86; the action
    // word is looked up in the table 2, 4, 0x20, 0x80 at overlay offset 0x1157 and the jump table behind it (the targets read from the executable)
    // enter: the control's rectangle (sub_3B0F1) and the frame 8 of the frame set drawn at the window's corner plus it (sub_78AC0); a power the member knows (sub_66A82):
    // sub_68B7C (member, the ability named by the low three bits of the power record's byte 0) plus the signed top five bits of that byte plus sub_66AB7 (the level) is
    // formatted into [EnhanceToLevelFormat] (DS:304A) and drawn with the name (sub_677CC) by sub_8D479 at y 0x46, width 0x9F, colours 0xD3, 0xFE and 0xD0; any other power
    // draws "LEARN" (DS:2FE7) and the name
    // leave: the rectangle again and frame 5, then [PickPower] (DS:3026) and the member's name (the combat record DS:1665 + 0x3A * member + 0x28)
    // press: sub_67005 (Enhance) for a known power with [IsEnhanced] (DS:305E), else sub_67145 (LearnPower) with [IsLearned] (DS:306A), the name and the text drawn;
    // DS:4AEC is decremented: at 0 the picker closes (sub_8DA5D) and the answer is 0xFFFF, else "  %d" (DS:3021) of it is the text of the control 0x2C37 of DS:11A4,
    // the window is drawn again and the prompt label is drawn as for leave
    // right press: when 40DF:0000 is set sub_92316 and the picker window is drawn again (sub_364D8); sub_936D6 shows the description of the counter power + 0x8B; then
    // every control from 0x2BCD to 0x2BE1 is given the user field 0 and the status bits 0x66 (sub_6BD48)
    // C: the number of the enhance label is a 16-bit word: the ability, the signed adjustment and the level added; the level word is DS:4AEC, a signed byte
    // C: the rectangle is a local: a control the window does not have leaves the zero rectangle
    // UNCERTAIN: that the right press clears the user fields of the list buttons (and with them the callbacks sub_8D8B7 gave them) is read as the asm has it: the call passes the
    // value 0, the original's description window may be modal and the list built again by the caller
    // DIVERGENCE: the old label lines are kept as strings (see <see cref="DrawLabel"/>)
    public int ButtonEvent(GuiMessage message)
    {
        var window = Picker;
        var control = message.ControlId;
        var power = State.Entries[(short)(control - FirstControl)];
        var actor = World.Inventory.State.SelectedActor;
        switch (message[2])
        {
            case GuiPointerAction.Enter:
                DrawFrame(window, control, HoverFrame);
                if (World.Psionics.Knows(actor, power))
                {
                    var record = World.PowerTable?.PsionicRecordByte(power, AbilityByte) ?? 0;
                    var score = CombatStats.AbilityScore(World.Objects, actor, record & AbilityMask);
                    var number = (short)(score + ((sbyte)record >> AdjustmentShift) + World.Spells.Level(actor, power));
                    DrawLabel(window, LabelY, LabelWidth, LabelForeground, LabelShade, LabelErase, PrintfFormatter.Format(Data.Text(EnhanceFormat), (int)number),
                        NameOf(power));
                }
                else
                {
                    DrawLabel(window, LabelY, LabelWidth, LabelForeground, LabelShade, LabelErase, Data.Text(LearnText), NameOf(power));
                }
                return 0;
            case GuiPointerAction.Leave:
                DrawFrame(window, control, PlainFrame);
                DrawPrompt(window);
                return 0;
            case GuiPointerAction.Release:
                string result;
                if (World.Psionics.Knows(actor, power))
                {
                    World.Spells.Enhance(actor, power);
                    result = Data.Text(EnhancedText);
                }
                else
                {
                    World.Spells.LearnPower(actor, power);
                    result = Data.Text(LearnedText);
                }
                DrawLabel(window, LabelY, LabelWidth, LabelForeground, LabelShade, LabelErase, NameOf(power), result);
                var hud = World.HudText;
                hud.LevelOrPicks--;
                if (hud.LevelOrPicks == 0)
                {
                    CloseWindow();
                    return -1;
                }
                window.SetControlText(PicksControl, PrintfFormatter.Format(Data.Text(PicksFormat), (int)hud.LevelOrPicks));
                window.Redraw();
                DrawPrompt(window);
                return 0;
            case GuiPointerAction.RightRelease:
                if (World.ItemUse.DetailsOpen)
                {
                    World.ItemUse.CloseDetails();
                    window.Redraw();
                }
                (World.ItemDescriptionWindow ?? throw new InvalidOperationException("The item description window is not set (ItemDescriptionWindow).")).Show(power + DescriptionBase);
                for (var id = FirstControl; id < FirstControl + Buttons; id++)
                {
                    GuiControls.SetControlData(window.Controls, id, 0, RestoredMask);
                }
                return 0;
            default:
                return 0;
        }
    }

    // the frame of the frame set drawn over the control, at the window's corner plus the control's rectangle, and shown
    private void DrawFrame(IWindowCanvas window, int control, int frame)
    {
        var rectangle = default(GuiRectangle);
        ScreenWindow.QueryRectangle(window.Controls, control, ref rectangle);
        if (World.ScreenWindow.Frames is { } frames)
        {
            Presentation.DrawBitmap(frames, unchecked((short)(rectangle.Left + window.Left)), unchecked((short)(rectangle.Top + window.Top)), frame, present: true);
        }
    }

    // the label that asks for a power: the prompt and the member's name
    private void DrawPrompt(IWindowCanvas window)
    {
        var name = GameText.CString(World.CombatRecords.Combatant(World.Inventory.State.SelectedActor)[CombatRecords.NameOffset..]);
        DrawLabel(window, LabelY, LabelWidth, LabelForeground, LabelShade, LabelErase, Data.Text(PickText), name);
    }

    // the name of a power
    private string NameOf(int power) => World.Spells.PowerName(power) ?? string.Empty;
}
