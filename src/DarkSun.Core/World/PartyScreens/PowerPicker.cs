using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The window in which a psionic member picks powers to learn or to raise (overlay 196): the list of powers of one group with an icon button for each, and the
/// two-line label that names the power under the pointer.
/// </summary>
// orig: overlay 196: sub_8D8B7 exe 0x86107 (the list's draw hook) and sub_8D479 exe 0x85CC9 (the label), mechanical asm, checked against it; the window is 40B0:0000
// (also DS:11A4 while the picker is up), the member 3931:025B (InventoryState.SelectedActor), the frame set 3931:002F (ScreenWindow.Frames), the group
// DS:9CE2 + slot and the list DS:9B86 (SpellScreenState); the picker's openers are in PowerPicker.Open.cs; its window events, its button events and its closer are in
// PowerPicker.Events.cs; tests: PowerPickerTests, PickerEventsTests
public sealed partial class PowerPicker(GameWorld world)
{
    /// <summary>The powers there are (the table of 3FB9 holds records for powers 0 to 0x21).</summary>
    public const int Powers = SpellScreenRules.Powers;

    /// <summary>The control of the first list button (0x2BCD); the buttons follow, 0x15 of them.</summary>
    public const int FirstControl = ScreenWindow.FirstListControl;

    /// <summary>The list buttons the picker's window has (the controls 0x2BCD to 0x2BE1).</summary>
    public const int Buttons = 0x15;

    /// <summary>The ICON chunk of the first power.</summary>
    public const int FirstPowerIcon = QuickSpellPanel.FirstPsionicIcon;

    /// <summary>The frame of the frame set that is drawn over the button under the pointer when the list is drawn.</summary>
    public const int ListFrame = 5;

    /// <summary>The level at which a member holds a power as high as it goes: the powers at it are not offered again.</summary>
    public const int TopLevel = 0x1E;

    /// <summary>The callback a list button takes: sub_8DB29 (exe 0x86379), the picker's button action handler, reached through the stub 430A:0052.</summary>
    public const uint ButtonCallback = 0x86379;

    // the events the callback takes are the button mask 0x66 (enter, leave, press and right press)
    private const int ButtonMask = 0x66;

    // the byte at +3 of a power's record: the low six bits are the group
    private const int GroupByte = 3;
    private const int GroupMask = 0x3F;

    // the top five bits of the byte of a member's power flags are its level
    private const int LevelShift = 3;
    private const int LevelMask = 0x1F;

    // the label: the text format DS:3018 ("%C%C%C%s"), the line height, the font colour words and the vertical room the shown rectangle takes
    private const int LabelFormat = 0x3018;
    private const int LineHeight = 7;
    private const int ShownTop = 2;
    private const int ShownBottom = 0x10;

    /// <summary>The world whose member picks.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The picker's window, or null while there is none.</summary>
    // orig: the far pointer 40B0:0000
    public IWindowCanvas? Window { get; set; }

    /// <summary>The first line of the label as last drawn, or null when there is none.</summary>
    // orig: the far pointer DS:9B7E (the original keeps the pointer and draws whatever it then points at to erase the line)
    public string? LabelFirst { get; set; }

    /// <summary>The second line of the label as last drawn, or null when there is none.</summary>
    // orig: the far pointer DS:9B7A
    public string? LabelSecond { get; set; }

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private IWindowCanvas Picker => Window ?? throw new InvalidOperationException("The picker's window is not open (40B0:0000 is null).");

    private IPartyPresentation Presentation => World.PartyPresentation;

    private SpellScreenState State => World.SpellScreenState;

    /// <summary>
    /// Builds the list of powers the member may pick and draws it: the powers of the member's group that the member does not hold, or holds below the top level,
    /// each get a button with the picker's callback, the power's icon one pixel inside the button and the frame set's hover frame over it; the buttons past the
    /// list lose their callbacks.
    /// </summary>
    /// <returns>0.</returns>
    // orig: sub_8D8B7 exe 0x86107 (mechanical asm): for each power 0 to 0x21 whose record byte (3FB9:0003 + 8 * power) & 0x3F equals the group byte DS:9CE2 + slot, and
    // that sub_66A82 (PsionicPermission.Knows) denies the member or whose level (bits 3..7 of 37F0:0077 + 0x22 * slot + power) is below 0x1E, the power goes into the
    // words from DS:9B86; a 0 ends them. For the nth power: sub_6BD48 (GuiControls.SetControlData) gives the control 0x2BCD + n the callback 430A:0052 (sub_8DB29)
    // and the mask 0x66; the ICON 0xBB8 + power is read, and when it is there the control's rectangle (sub_3B0F1) gives the corner, the icon is drawn at the window's
    // origin + the corner + (1, 1) (gfx_draw_bitmap_checked, no flush); with the frame set loaded, its frame 5 is drawn at the window's origin + the corner
    // (sub_78AC0). Then every control from 0x2BCD + n to 0x2BE1 gets the callback 0 and the mask 0
    // C: the rectangle is a local: an icon that cannot be read leaves the last one's, and the first has none (the original reads the stack there; zeros here); the
    // group compares as bytes, the level as the low five bits of the byte shifted
    // C: more than 0x15 powers draw buttons for controls the window does not have; SetControlData ignores them, and nothing is cleared after the list
    public int RedrawList()
    {
        var window = Picker;
        var slot = World.Inventory.State.SelectedActor;
        var entries = State.Entries;
        var count = 0;
        for (var power = 0; power < Powers; power++)
        {
            var group = (World.PowerTable?.PsionicRecordByte(power, GroupByte) ?? 0) & GroupMask;
            if (group != State.PowerGroup[slot])
            {
                continue;
            }
            if (World.Psionics.Knows(slot, power) && (World.Spells.PsionicByte(slot, power) >> LevelShift & LevelMask) >= TopLevel)
            {
                continue;
            }
            entries[count++] = (short)power;
        }
        entries[count] = 0;
        var rectangle = default(GuiRectangle);
        for (var index = 0; index < count; index++)
        {
            var control = FirstControl + index;
            GuiControls.SetControlData(window.Controls, control, ButtonCallback, ButtonMask);
            if (Presentation.LoadIcon(entries[index] + FirstPowerIcon) is { } icon)
            {
                ScreenWindow.QueryRectangle(window.Controls, control, ref rectangle);
                Presentation.DrawBitmap(icon, unchecked((short)(rectangle.Left + window.Left + 1)), unchecked((short)(rectangle.Top + window.Top + 1)), 0, present: false);
            }
            if (World.ScreenWindow.Frames is { } frames)
            {
                Presentation.DrawBitmap(frames, unchecked((short)(rectangle.Left + window.Left)), unchecked((short)(rectangle.Top + window.Top)), ListFrame, present: true);
            }
        }
        for (var index = count; index < Buttons; index++)
        {
            GuiControls.SetControlData(window.Controls, FirstControl + index, 0, 0);
        }
        return 0;
    }

    /// <summary>
    /// Writes the two lines of the label, centred in a width at a height of the window, after erasing the two lines it last wrote, and shows the rectangle they
    /// cover.
    /// </summary>
    /// <param name="window">The window drawn into.</param>
    /// <param name="y">The top of the first line; the second is 7 lower.</param>
    /// <param name="width">The width the lines are centred in.</param>
    /// <param name="foreground">The text colour of the new lines.</param>
    /// <param name="shade">The shade colour of the new lines.</param>
    /// <param name="erase">The colour the old lines are redrawn in (the window's background).</param>
    /// <param name="first">The first line.</param>
    /// <param name="second">The second line.</param>
    // orig: sub_8D479 exe 0x85CC9 (mechanical asm; a0 the window, a4 y, a6 width, a8 foreground, a10 shade, a12 the erasing colour, a14 and a18 the texts): the
    // low and high ends of the touched span start at width / 2 and that + 1; for the old first line (when DS:9B7E is not null), the new first line, the old second line
    // (DS:9B7A) and the new second line in turn: the text's width (sub_295F1) gives the left end width / 2 - width / 2, the span takes it and its right end, and the text
    // is written there (window_format_text, the format DS:3018 with 0, 0xFF, 0xFE, the colour, 0x14, the shade): the old ones in the erasing colour for the colour and
    // the shade, the new ones in the foreground and the shade, the second pair 7 lower; the two texts are stored in DS:9B7E and DS:9B7A and the span, from the window's
    // origin + the span's ends and from y + 2 to y + 0x10, is shown (sub_3F440 with DS:3CD6 set around it, and DS:38D2 cleared)
    // C: every half is a C division of a signed int (towards zero); the span's ends are 16-bit words
    // DIVERGENCE: the old lines are kept as the strings that were drawn; the original redraws whatever its far pointers then point at, and the callers pass a stack
    // buffer for the second line, so the erasure reads stack that has been reused. The display words DS:3CD6 and DS:38D2 belong to the display
    public void DrawLabel(IWindowCanvas window, int y, int width, int foreground, int shade, int erase, string first, string second)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        var format = Data.Text(LabelFormat);
        var half = unchecked((short)width) / 2;
        var low = half;
        var high = half + 1;
        void Write(string text, int lineY, int textColour, int shadeColour)
        {
            var textWidth = window.TextWidth(text);
            var left = half - textWidth / 2;
            low = Math.Min(left, low);
            high = Math.Max(left + textWidth, high);
            window.FormatText(left, lineY, format, 0, GuiColor.Transparent, GuiColor.Font, textColour, GuiColor.FontShade, shadeColour, text);
        }
        if (LabelFirst is { } oldFirst)
        {
            Write(oldFirst, y, erase, erase);
        }
        Write(first, y, foreground, shade);
        if (LabelSecond is { } oldSecond)
        {
            Write(oldSecond, y + LineHeight, erase, erase);
        }
        Write(second, y + LineHeight, foreground, shade);
        LabelFirst = first;
        LabelSecond = second;
        window.Present(window.Left + low, window.Top + y + ShownTop, window.Left + high, window.Top + y + ShownBottom);
    }
}
