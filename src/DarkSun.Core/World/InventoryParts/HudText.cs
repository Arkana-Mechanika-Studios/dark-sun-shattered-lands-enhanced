using DarkSun.Core.Frontend;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The text lines of the main window's party strip: the description line under the portraits, the header with the member's name, the caption bar the
/// description is drawn in, the level label of the cast screens, and the selection of a portrait.
/// </summary>
// orig: overlay 176 sub_7914D exe 0x7045D, sub_79238 exe 0x70548, sub_7A98F exe 0x71C9F (matched), sub_79C75 exe 0x70F85 (matched), sub_79042 exe 0x70352
// (matched); tests: HudTextTests
public sealed class HudText(GameWorld world)
{
    /// <summary>The control of the description line.</summary>
    public const int DescriptionControl = 0x2C06;

    /// <summary>The control of the level label on the cast screens.</summary>
    public const int LevelControl = PartyStripControls.HeaderLabelB;

    /// <summary>The first portrait control; the member's number is added.</summary>
    public const int FirstPortraitControl = PartyStripControls.FirstPortrait;

    private const int MaxDescription = 30;
    private const int DescriptionLimit = 0x1F;
    private const int HeaderLimit = 0x15;
    private const int CaptionOffset = 0x57;
    private const int CaptionForeground = 0x1B;
    private const int CaptionShade = 0x11;
    private const int CaptionFill = 0x15;
    private const int CaptionFormat = 0x1CEA;
    private const int HeaderColor = 5;
    private const int HeaderMode = 4;
    // a portrait's control states: pressed when it is the selected member, released otherwise
    private const int Selected = GuiButtonState.Press;
    private const int Unselected = GuiButtonState.Release;
    private const int LevelFormat = 0x1BF6;
    private const int DefaultText = 0x1A8A;

    /// <summary>The world whose party the strip shows.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The main window the strip is in (the far pointer DS:11A4).</summary>
    public IWindowCanvas? Window { get; set; }

    /// <summary>The sum of the characters of the description last drawn (the word DS:5435); a text with the same sum is not drawn again.</summary>
    public short DescriptionSum { get; set; }

    /// <summary>The width of the description last drawn (the word DS:5437), the width the next one clears.</summary>
    public short DescriptionWidth { get; set; }

    /// <summary>Whether the description line shows the default text (the word DS:497C): drawing a caption clears it.</summary>
    // orig: DS:497C, set by sub_6BB32 (CommandBarWindow.ClearHelp) and cleared by sub_7A98F
    public bool DescriptionIsDefault { get; set; }

    /// <summary>
    /// One scratch byte (DS:4AEC) the original shares: the page level the spell screens show in the level label, the picks left in the power picker and the
    /// level shown by the spell picker.
    /// </summary>
    public sbyte LevelOrPicks { get; set; }

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private IWindowCanvas Hud => Window ?? throw new InvalidOperationException("The main window is not set (DS:11A4 is null).");

    /// <summary>
    /// Writes a line into the description control: the text is cut to 30 characters and written in capitals in the caption bar, only when it differs from
    /// the one last drawn (by the sum of its characters).
    /// </summary>
    /// <param name="window">the window the control is in</param>
    /// <param name="control">the control whose rectangle gives the bar's position</param>
    /// <param name="text">the text</param>
    // orig: sub_7914D exe 0x7045D: the text cut at 30 characters (the caller's buffer is written), the sum of its signed characters compared with DS:5435; on a
    // change the sum is stored, the text is copied within 31 (sub_2D2EB), the control's rectangle read (sub_3B0F1), the copy upper-cased (strupr) and drawn by
    // sub_7A98F at the rectangle's left plus 0x57 and its top, colours 0x1B, 0x11, 0x15 and the width DS:5437, which then becomes the text's width
    // (sub_295F1)
    // C: the sum is a 16-bit int of signed characters, so a text of accented letters adds negative amounts
    // DIVERGENCE: the original cuts the caller's own buffer at 30 characters; a text here is not changed. A control with no rectangle leaves the left and
    // top at what the stack held; here they are 0
    public void DrawDescription(IWindowCanvas window, int control, string text)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxDescription)
        {
            text = text[..MaxDescription];
        }
        var sum = 0;
        foreach (var character in text)
        {
            sum = (short)(sum + (sbyte)(byte)character);
        }
        if (DescriptionSum == (short)sum)
        {
            return;
        }
        DescriptionSum = (short)sum;
        var line = ToUpper(BoundedText.Append(string.Empty, text, DescriptionLimit));
        window.Controls.GetRectangle(control, out var rectangle);
        DrawCaption(window, line, rectangle.Left + CaptionOffset, rectangle.Top, CaptionForeground, CaptionShade, CaptionFill, DescriptionWidth);
        DescriptionWidth = (short)window.TextWidth(line);
        (DescriptionWindow, _descriptionControl, _descriptionLine) = (window, control, line);
    }

    /// <summary>The window the description line was last drawn in, or null before the first; <see cref="RedrawDescription"/> draws the line there again.</summary>
    public IWindowCanvas? DescriptionWindow { get; private set; }

    private int _descriptionControl;
    private string _descriptionLine = string.Empty;

    /// <summary>
    /// Draws the last description line again in its window, without showing it or changing the state of the line: the host's frame, which draws the windows again on a cleared
    /// page, calls it after the window, so that the line stays as the original's video page kept it. Nothing is drawn while the line is cleared (<see cref="DescriptionIsDefault"/>).
    /// </summary>
    // DIVERGENCE: the original draws the line once on the video page, where it stays until something draws over it; the host composes every frame from the world and the windows
    // (GuiInterface.Draw), which would leave the line blank (GitHub issue #8: the command bar's button names and the USE screen's help)
    public void RedrawDescription()
    {
        if (DescriptionWindow is not { } window || _descriptionLine.Length == 0 || DescriptionIsDefault)
        {
            return;
        }
        window.Controls.GetRectangle(_descriptionControl, out var rectangle);
        var centerX = rectangle.Left + CaptionOffset;
        var textWidth = window.TextWidth(_descriptionLine);
        window.FillRectangle(centerX - textWidth / 2, rectangle.Top + 1, centerX + textWidth / 2, rectangle.Top + 8, CaptionFill);
        window.FormatText(centerX - textWidth / 2, rectangle.Top, Data.Text(CaptionFormat), 0, 0xFF, 0xFE, CaptionForeground, 0x14, CaptionShade, _descriptionLine);
    }

    /// <summary>Sets the header control to a name in capitals, 20 characters at most.</summary>
    // orig: sub_79238 exe 0x70548: the name copied within 21 (sub_2D2EB), sub_29D26(4), sub_356B8(5, DS:326E), strupr, sub_3A9CA(window, control, name),
    // sub_29D26(4)
    public void DrawHeader(IWindowCanvas window, int control, string name)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(name);
        var text = BoundedText.Append(string.Empty, name, HeaderLimit);
        window.SetMode(HeaderMode);
        window.Colors.Set(HeaderColor, (short)window.TextColor);
        window.SetControlText(control, ToUpper(text));
        window.SetMode(HeaderMode);
    }

    /// <summary>
    /// Draws a caption centred on a point: the bar the previous caption filled is cleared (a rectangle one pixel below the line, as wide as that caption),
    /// the text is written centred, and the screen region it covers is shown.
    /// </summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="text">the caption</param>
    /// <param name="centerX">the x the caption is centred on, in window coordinates</param>
    /// <param name="y">the top of the line</param>
    /// <param name="foreground">the text colour</param>
    /// <param name="shade">the shade colour</param>
    /// <param name="fill">the colour the bar is cleared with</param>
    /// <param name="clearWidth">the width of the bar to clear (the previous caption's)</param>
    // orig: sub_7A98F exe 0x71C9F: window_fill_rect(centre - width / 2, y + 1, centre + width / 2, y + 8, fill); window_format_text with DS:1CEA at centre minus
    // half the text's width (sub_295F1), the colours 0, 0xFF, 0xFE, foreground, 0x14, shade; the wider of the two widths is shown by sub_3F440 over the
    // bar's rows (y + 1 .. y + 8) with DS:3CD6 set around it; DS:38D2 and DS:497C are cleared
    // C: halves are C divisions of a signed int (towards zero)
    // DIVERGENCE: the words DS:3CD6 and DS:38D2 belong to the display (sub_3F440's bracket and a pending-text flag); only DS:497C is kept here
    public void DrawCaption(IWindowCanvas window, string text, int centerX, int y, int foreground, int shade, int fill, int clearWidth)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(text);
        var width = clearWidth;
        window.FillRectangle(centerX - width / 2, y + 1, centerX + width / 2, y + 8, fill);
        var textWidth = window.TextWidth(text);
        window.FormatText(centerX - textWidth / 2, y, Data.Text(CaptionFormat), 0, 0xFF, 0xFE, foreground, 0x14, shade, text);
        if (textWidth > width)
        {
            width = textWidth;
        }
        window.Present(centerX + window.Left - width / 2, y + window.Top + 1, centerX + window.Left + width / 2, y + window.Top + 8);
        DescriptionIsDefault = false;
    }

    /// <summary>Sets the level label of the cast screens: "LEVEL n".</summary>
    // orig: sub_79C75 exe 0x70F85: the display hold, sub_2D532(DS:1BF6, DS:4AEC as a signed char), sub_3A9CA(DS:11A4, 0x2C38, text), sub_284FD(0)
    public void DrawLevel()
    {
        var hud = Hud;
        hud.SetControlText(LevelControl, PrintfFormatter.Format(Data.Text(LevelFormat), LevelOrPicks));
        hud.Refresh();
    }

    /// <summary>
    /// Selects the party member whose portrait was clicked: the old portrait's button is released and the new one pressed, the window is drawn again, and
    /// the description line shows the member's name (or the hint when the slot is empty).
    /// </summary>
    /// <param name="control">the portrait control that was pressed: 0x2C24 + the member</param>
    // orig: sub_79042 exe 0x70352: nothing when 3931:025B already is control - 0x2C24; the display hold; sub_3A8EA(DS:11A4, selected + 0x2C24, 5); 3931:025B =
    // control - 0x2C24; sub_3A8EA(.., 4); the record pointers DS:119C / DS:11A0 are set to the member's character and combat records; sub_364D8; the
    // character record's word +16 nonzero: sub_7914D(0x2C06, the combat record's name, +40), else the text DS:1A8A; sub_284FD(0)
    // DIVERGENCE: the record pointers are CharacterScreens.ActiveActor (set once a screen made an actor active). The display hold counter (sub_2853B) belongs to the display
    public void SelectPortrait(int control)
    {
        var state = World.Inventory.State;
        var member = (short)(control - FirstPortraitControl);
        if (state.SelectedActor == member)
        {
            return;
        }
        var hud = Hud;
        hud.Controls.SetState(state.SelectedActor + FirstPortraitControl, Unselected);
        state.SelectedActor = member;
        // the record pointers DS:119C / DS:11A0 (CharacterScreens.ActiveActor, the member a screen shows) are the member's now
        if (World.Screens.ActiveActor >= 0)
        {
            World.Screens.ActiveActor = member;
        }
        hud.Controls.SetState(state.SelectedActor + FirstPortraitControl, Selected);
        hud.Redraw();
        DescribeMember(member);
    }

    /// <summary>The description line of the window shows a member's name (or the hint when the slot is empty), and the display is exchanged: <see cref="SelectPortrait"/>'s tail.</summary>
    // orig: sub_79042 exe 0x70352 after sub_364D8: the character record's word +16 nonzero: sub_7914D(0x2C06, the combat record's name, +40), else the text DS:1A8A; sub_284FD(0)
    public void DescribeMember(short member)
    {
        var hud = Hud;
        var records = World.CombatRecords;
        DrawDescription(hud, DescriptionControl,
            CombatRecords.Word(records.Character(member), CombatRecords.CharacterExternalId) != 0 ? GameText.CString(records.Combatant(member)[CombatRecords.NameOffset..]) : Data.Text(DefaultText));
        hud.Refresh();
    }

    // the C runtime's strupr: only the letters of the C locale change
    private static string ToUpper(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = source[i] is >= 'a' and <= 'z' ? (char)(source[i] - 32) : source[i];
            }
        });
}
