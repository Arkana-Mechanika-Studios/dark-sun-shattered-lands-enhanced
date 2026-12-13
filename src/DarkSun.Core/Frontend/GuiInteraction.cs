namespace DarkSun.Core.Frontend;

/// <summary>The display exchange the window routines end with: it shows what was drawn.</summary>
// orig: the display exchange sub_3F3B7 exe 0x347B7 (replaced.csv row sub_71403; the hold counter sub_284FD that calls it is DisplayHold: the host present of the frame, WorldWindow.Present / the SDL renderer; it releases a pending
// bitmap, hides and restores the cursor, flips the page and copies it)
public interface IGuiDisplay
{
    /// <summary>Shows what was drawn (the display exchange).</summary>
    void Present();
}

/// <summary>
/// The cursor and mouse cells the pointer routines read and write, over the software cursor. <c>GuiCursor&lt;TBitmap&gt;</c> is the implementation.
/// </summary>
public interface IGuiMouseCursor : IGuiCursor
{
    /// <summary>The drawing page (DS:A05D).</summary>
    short Page { get; }

    /// <summary>Whether the display flips between two pages (DS:3C4A).</summary>
    short PageFlipping { get; }

    /// <summary>The first page of the flipping pair (DS:3CD0).</summary>
    short ShownPage { get; }

    /// <summary>The second page of the flipping pair (DS:3CD2).</summary>
    short WorkPage { get; }

    /// <summary>The word the drawing routines set to ask for a redraw (DS:38D2).</summary>
    short RedrawPending { get; set; }

    /// <summary>The cursor's x (DS:43F766).</summary>
    short X { get; set; }

    /// <summary>The cursor's y (DS:A139).</summary>
    short Y { get; set; }

    /// <summary>The mouse's x (DS:5396F9).</summary>
    short MouseX { get; set; }

    /// <summary>The mouse's y (DS:CE1D89).</summary>
    short MouseY { get; set; }

    /// <summary>Brings the shown page in line with the work page after the cursor moved (the page-flipped repaint).</summary>
    void RepaintPageFlipped();
}

/// <summary>
/// The live state of the GUI that the window, menu and pointer routines share: what is under the pointer, the menu that is open, the GUI flag word. Each member is a cell of the
/// original's data segment.
/// </summary>
// orig: the cells DS:A14F (state_4356_A14F_dwo_N_98143e), DS:A153 (state_4356_A153_dwo_N_f032c1), DS:A157 (state_4356_A157_wor_N_ed1079), DS:A14B (mechanic_item_N_c6fa1f), DS:9E18
// (state_4356_9E18_wor_N_3e7565), DS:A1BD, DS:A195 (mechanic_item_N_3c8cf0), DS:A197 (mechanic_item_N_0b8136) and DS:048017 (the hover word GuiMenuHover.Flag), read and written by the
// routines of GuiManager
// UNCERTAIN: the names; MenuOpen and OpenRoot are read from the menu routines that write them (MenuOpen is set to 1 when a submenu is opened and to 0 when a top-level menu is closed;
// OpenRoot is the top-level menu of the chain being drawn)
public sealed class GuiInteraction
{
    /// <summary>The bit of <see cref="Flags"/> the redraw chain sets while it draws the windows: the windows are not moved to the head of the list.</summary>
    public const ushort ChainRedrawFlag = GuiWindowClips.KeepContextFlag;

    /// <summary>The bit of <see cref="Flags"/> the popup close sets around the redraw of a closed submenu.</summary>
    // UNCERTAIN: the meaning; only the popup close (sub_38186) sets and clears it, and the recolour gate and the poll test other bits
    public const ushort PopupClosingFlag = 0x8000;

    /// <summary>The object under the pointer (DS:A14F): a control record, a text box, a menu, or null.</summary>
    public object? Target { get; set; }

    /// <summary>The tag of <see cref="Target"/> as the original caches it (DS:A153), or null.</summary>
    public string? TargetTag { get; set; }

    /// <summary>The entry of <see cref="Target"/> under the pointer (DS:A157): a menu entry's index, -1 for none.</summary>
    public short Index { get; set; } = -1;

    /// <summary>The window the pointer is in (DS:A14B), or null.</summary>
    public GuiOpenWindow? HitWindow { get; set; }

    /// <summary>The GUI flag word (DS:9E18).</summary>
    public ushort Flags { get; set; }

    /// <summary>The word the menu selection sets to 1 when a submenu opens and the popup close clears for a top-level menu (DS:A195).</summary>
    public short MenuOpen { get; set; }

    /// <summary>The top-level menu of the chain the menu routines draw (DS:A197), or null.</summary>
    public GuiMenu? OpenRoot { get; set; }

    /// <summary>The word the menu entry draw tests for the value 1 before it shows the hover colour (DS:048017).</summary>
    public int HoverFlag { get; set; }

    /// <summary>The word the mouse handler sets to 1 while it works and to 0 when it is done (DS:3CD6).</summary>
    // orig: DS:3CD6 (state_4356_3CD6_wor_N_4a6e17); also set around the text bar of the HUD (sub_3F440)
    // UNCERTAIN: the name; the display exchange is the reader that would give it a meaning
    public short DisplayLocked { get; set; }

    /// <summary>The window the pointer was in when a button went down (DS:A159); cleared when the button comes up.</summary>
    // orig: DS:A159 (mechanic_item_N_0045a5), A15D (mechanic_item_N_73c899), A161 (mechanic_item_N_2a5fb4) and A165 (mechanic_item_N_c9228d), written together by sub_38D14
    // UNCERTAIN: the names (Press*); nothing ported reads them
    public GuiOpenWindow? PressWindow { get; set; }

    /// <summary>The object the pointer was on when a button went down (DS:A15D).</summary>
    public object? PressTarget { get; set; }

    /// <summary>The tag of <see cref="PressTarget"/> (DS:A161).</summary>
    public string? PressTag { get; set; }

    /// <summary>The entry of <see cref="PressTarget"/> the pointer was on when a button went down (DS:A165), -1 for none.</summary>
    public short PressIndex { get; set; } = -1;

    /// <summary>The button the pointer was on when the mouse button went down over a button (DS:A189); the release only counts on the same button.</summary>
    public object? PressedButton { get; set; }

    /// <summary>The entry the pointer was on at that time (DS:A18D).</summary>
    public short PressedButtonIndex { get; set; } = -1;

    /// <summary>The word the release of a button sets: 0 when the button's checked flag (0x8000) is set after the toggle, 1 when it is clear (DS:A1BD).</summary>
    // UNCERTAIN: the name; the polarity (0 for checked) is as the release code stores it
    public short ButtonToggleResult { get; set; }

    /// <summary>The hover state the menu entry draw takes: the object under the pointer, its entry and the hover word.</summary>
    public GuiMenuHover Hover => new(Target, Index, HoverFlag);
}
