using DarkSun.Core.Frontend;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The events of the spell picker (overlay 196): its window's events and its list buttons' events. The window, the frame set and the taking down are the power picker's.
public sealed partial class SpellPicker
{
    /// <summary>The control of the level button (0x4394): pressing it shows the next level of spells.</summary>
    public const int LevelControl = 0x4394;

    /// <summary>The control of the exit button (0x4395).</summary>
    public const int ExitControl = 0x4395;

    /// <summary>The class level whose count limits the spell levels (sub_6872F with 0xB).</summary>
    public const int LevelClass = 0xB;

    // the data-segment texts the events use
    private const int LevelFormat = 0x2FCE;
    private const int ExitText = 0x300C;
    private const int CancelText = 0x3011;
    private const int NotChosenTitle = 0x2FF9;
    private const int LearnText = 0x2FE7;
    private const int LearnedText = 0x2FED;
    private const int PickText = 0x2FD7;

    // the label the buttons write: the line, the width it is centred in and its colours
    private const int LabelY = 0x51;
    private const int LabelWidth = 0xBD;
    private const int LabelForeground = 0x81;
    private const int LabelShade = 0x96;
    private const int LabelErase = 0x99;

    // the frames of the frame set a button draws over itself: the hover look and the plain one
    private const int HoverFrame = 1;
    private const int PlainFrame = 0;

    // the interface mode the exit refusal puts back
    private const int RefusedMode = 6;

    // the pause after a spell is learned, in the host's ticks
    private const int LearnedPause = 100;

    // the item description the right button opens: the spell's number plus one is the counter whose icon and text it shows
    private const int DescriptionBase = 1;


    // the status bits the right button gives every list button back
    private const int RestoredMask = 0x66;

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private IWindowCanvas Picker => World.PowerPicker.Window ?? throw new InvalidOperationException("The picker's window is not open (40B0:0000 is null).");

    /// <summary>
    /// The events of the spell picker's window. A close request takes the picker down and answers -1. The level button shows the next level of spells (back to 1 past
    /// half the member's level, rounded up) and draws the window again; the exit button asks to confirm, closes the picker on the first answer and otherwise draws the
    /// window again in the picker's interface mode. Every other message does nothing.
    /// </summary>
    /// <param name="message">The GUI message: the event in word 0 and the control in word 1.</param>
    /// <returns>-1 when the picker was closed by a close request, else 0.</returns>
    // orig: sub_8D2F5 exe 0x85B45 (mechanical asm; the window callback)
    // event 1 closes (sub_8D3FA) and answers 0xFFFF; event 2 with the control 0x4394: the item details
    // window is closed (sub_92316) and the picker window drawn again (sub_364D8) when 40DF:0000 is set; DS:4AEC is incremented and set to 1 when it exceeds (sub_6872F
    // (member, 0xB) + 1) / 2 (a signed compare of the byte), the control 0x4394 of DS:11A4 is given "LEVEL %d" (DS:2FCE) of it and the window is drawn again; with the control
    // 0x4395 the button menu sub_5F861 (x 0x5C, y 0x47, the title DS:2FF9, cancel allowed, the labels DS:300C and DS:3011 and a null third) is asked: 1 closes the picker
    // (sub_8D3FA) and goes on, any other answer sets the interface mode 6 (sub_29D26) and draws the window again; every message ends with sub_29325 and the answer 0
    // except the close request
    // C: the half is an arithmetic shift of a signed int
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
                World.PowerPicker.Close();
                return -1;
            case GuiEvent.Control when message.ControlId == LevelControl:
                var picker = Picker;
                if (World.ItemUse.DetailsOpen)
                {
                    World.ItemUse.CloseDetails();
                    picker.Redraw();
                }
                var hud = World.HudText;
                hud.LevelOrPicks++;
                if (hud.LevelOrPicks > (CombatStats.SkillLevel(World.Objects, World.Inventory.State.SelectedActor, LevelClass) + 1) >> 1)
                {
                    hud.LevelOrPicks = 1;
                }
                picker.SetControlText(LevelControl, PrintfFormatter.Format(Data.Text(LevelFormat), (int)hud.LevelOrPicks));
                picker.Redraw();
                return 0;
            case GuiEvent.Control when message.ControlId == ExitControl:
                if (World.AskButtons(Data.Text(NotChosenTitle), [Data.Text(ExitText), Data.Text(CancelText)]) == 1)
                {
                    World.PowerPicker.Close();
                }
                else
                {
                    Picker.SetMode(RefusedMode);
                    Picker.Redraw();
                }
                return 0;
            default:
                return 0;
        }
    }

    /// <summary>
    /// The events of a spell button of the list. The pointer entering draws the hover frame and "LEARN" with the spell's name; the pointer leaving draws the plain frame and
    /// the prompt; a press learns the spell, writes the result, pauses and closes the picker; the right button shows the spell's description.
    /// </summary>
    /// <param name="message">The button's message: the control in word 1 and the action in word 2 (<see cref="GuiPointerAction.Enter"/>, <see cref="GuiPointerAction.Leave"/>, <see cref="GuiPointerAction.Release"/>, <see cref="GuiPointerAction.RightRelease"/>).</param>
    /// <returns>-1 when the spell was learned (the picker is closed), else 0.</returns>
    // orig: sub_8D0D0 exe 0x85920 (mechanical asm; the callback sub_8CDC9 stores for the buttons)
    // the control less 0x2BCD indexes the
    // list 3931:0007; the action word is looked up in the table 2, 4, 0x20, 0x80 at overlay offset 0x5D5 and the jump table 8 bytes behind it (the targets read from the executable)
    // enter: the control's rectangle (sub_3B0F1) and the frame 1 of the frame set drawn at the window's corner plus it (sub_78AC0), then sub_8D479 draws "LEARN" (DS:2FE7) and
    // the spell's name (sub_68546) at y 0x51, width 0xBD, colours 0x81, 0x96 and 0x99
    // leave: the rectangle and frame 0, then [ChooseSpell] (DS:2FD7) and the member's name (the combat record DS:1665 + 0x3A * member + 0x28)
    // press: sub_683C7 (SpellMemory.Learn) of the member and the spell, the spell's name and [IsLearnedMark] (DS:2FED) drawn, sub_70F38 (100), sub_8D3FA, and the answer 0xFFFF
    // right press: when 40DF:0000 is set sub_92316 and the picker window is drawn again (sub_364D8); sub_936D6 shows the description of the counter spell + 1; then every
    // control from 0x2BCD to 0x2BE1 is given the user field 0 and the status bits 0x66 (sub_6BD48)
    // C: the rectangle is a local: a control the window does not have leaves the zero rectangle
    // UNCERTAIN: that the right press clears the user fields of the list buttons is read as the asm has it (see PowerPicker.ButtonEvent)
    // DIVERGENCE: the pause is the host's (IPartyPresentation.Delay, replaced.csv sub_70F38)
    public int ButtonEvent(GuiMessage message)
    {
        var window = Picker;
        var control = message.ControlId;
        var spell = Spells[(short)(control - FirstControl)];
        var actor = World.Inventory.State.SelectedActor;
        switch (message[2])
        {
            case GuiPointerAction.Enter:
                DrawFrame(window, control, HoverFrame);
                World.PowerPicker.DrawLabel(window, LabelY, LabelWidth, LabelForeground, LabelShade, LabelErase, Data.Text(LearnText), NameOf(spell));
                return 0;
            case GuiPointerAction.Leave:
                DrawFrame(window, control, PlainFrame);
                var name = GameText.CString(World.CombatRecords.Combatant(actor)[CombatRecords.NameOffset..]);
                World.PowerPicker.DrawLabel(window, LabelY, LabelWidth, LabelForeground, LabelShade, LabelErase, Data.Text(PickText), name);
                return 0;
            case GuiPointerAction.Release:
                World.Spells.Learn(actor, spell);
                World.PowerPicker.DrawLabel(window, LabelY, LabelWidth, LabelForeground, LabelShade, LabelErase, NameOf(spell), Data.Text(LearnedText));
                Presentation.Delay(LearnedPause);
                World.PowerPicker.Close();
                return -1;
            case GuiPointerAction.RightRelease:
                if (World.ItemUse.DetailsOpen)
                {
                    World.ItemUse.CloseDetails();
                    window.Redraw();
                }
                (World.ItemDescriptionWindow ?? throw new InvalidOperationException("The item description window is not set (ItemDescriptionWindow).")).Show(spell + DescriptionBase);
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

    // the name of a spell: the text at the near pointer of its record
    private string NameOf(int spell) => Data.Text(World.SpellLists.NamePointer(spell));
}
