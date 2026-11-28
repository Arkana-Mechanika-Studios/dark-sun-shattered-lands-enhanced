namespace DarkSun.Core.Frontend;

/// <summary>
/// The clip regions the GUI keeps in its data segment, and the drawing state it sets aside while a widget draws: the saved clip list and origin of the context, the
/// region of the open menus, and the region of the desktop below the windows.
/// </summary>
/// <param name="context">the drawing context the state is saved from and restored into</param>
// orig: the cells DS:9FBA (mechanic_item_N_63e37c, the saved clip list), DS:A044 and DS:A046 (mechanic_item_N_788e4e and mechanic_item_N_eecb72, the saved origin x and y,
// two adjacent words that the restore reads as one dword), DS:9F30 (mechanic_item_N_c2f640, the menus' region) and DS:9EA6 (the desktop region), read from the code of sub_36F72,
// sub_36F9E, sub_382CD and sub_35ECE; tests: GuiClipStateTests
// UNCERTAIN: the names of DS:9F30 and DS:9EA6; the window clip pass (GuiWindowClips) builds the first from the open menus and the second is the region it cuts the windows from
public sealed class GuiClipState(IGuiDrawContext context)
{
    private readonly IGuiDrawContext _context = context ?? throw new ArgumentNullException(nameof(context));

    /// <summary>The clip list saved by <see cref="Save"/> (DS:9FBA).</summary>
    public GuiRegion SavedClip { get; } = new();

    /// <summary>The origin x saved by <see cref="Save"/> (the word at DS:A044).</summary>
    public short SavedOriginX { get; set; }

    /// <summary>The origin y saved by <see cref="Save"/> (the word at DS:A046).</summary>
    public short SavedOriginY { get; set; }

    /// <summary>The region of the open menus, cut to the desktop (DS:9F30); <see cref="Suspend"/> makes it the clip list.</summary>
    public GuiRegion MenuClip { get; } = new();

    /// <summary>The desktop region the window clips are cut from (DS:9EA6).</summary>
    public GuiRegion Desktop { get; } = new();

    /// <summary>Sets the context's origin and clip list aside: the origin goes to the two saved words, the clip list to the saved region.</summary>
    // orig: save_ui_state sub_36F72 exe 0x2C372 matched; tests: GuiClipStateTests
    // C: the origin is read through two pointers to the adjacent words DS:A044 (x) and DS:A046 (y), then the clip list is stored; the routine answers nothing.
    public void Save()
    {
        (SavedOriginX, SavedOriginY) = _context.GetOrigin();
        _context.StoreClip(SavedClip);
    }

    /// <summary>Puts back what <see cref="Save"/> set aside: the origin, then the clip list.</summary>
    // orig: restore_ui_state sub_36F9E exe 0x2C39E matched; tests: GuiClipStateTests
    // C: the original passes the dword at DS:A044 to the origin setter, whose first argument is its low word (x, DS:A044) and second its high word (y, DS:A046); then it loads the
    // clip list from the saved region. It restores whatever was saved last, also when nothing was (the words are then zero and the region empty).
    public void Restore()
    {
        _context.SetOrigin(SavedOriginX, SavedOriginY);
        _context.LoadClip(SavedClip);
    }

    /// <summary>Sets the drawing state aside and clips to the region of the open menus, before a control is redrawn.</summary>
    // orig: sub_382CD exe 0x2D6CD matched; tests: GuiClipStateTests
    // C: it is <see cref="Save"/> followed by loading DS:9F30 as the clip list; the origin is not changed. Paired with <see cref="Resume"/>.
    // UNCERTAIN: the name; the callers (the menu and control redraws) draw under the menus' clip between the pair
    public void Suspend()
    {
        Save();
        _context.LoadClip(MenuClip);
    }

    /// <summary>Puts the drawing state back after <see cref="Suspend"/>.</summary>
    // orig: sub_382EE exe 0x2D6EE matched; tests: GuiClipStateTests
    // C: the whole routine is a call of sub_36F9E (<see cref="Restore"/>).
    public void Resume() => Restore();
}
