namespace DarkSun.Core.Frontend;

/// <summary>
/// What the individual-creation screen shows: the control states the screen's code sets (its buttons light, press and dim) and the points where
/// the whole sheet is redrawn. The host draws; the rules never read the screen back.
/// </summary>
// orig: sub_3A8EA exe 0x2FCEA (window, control, state) on the creation window (WIND3011), as the class buttons 0x7D2..0x7D9, the chosen-class marks
// 0x7D1 + class and the DONE button 0x7D0 use it
public interface ICreationScreen
{
    /// <summary>A control of the creation window changes state (0 normal, 1 dimmed, 2 chosen, 3 refreshed, 4 and 5 the press flash).</summary>
    // UNCERTAIN: the state numbers are the original's; the names are the observed uses (the class toggle dims 1 / enables 0, then refreshes 3; a chosen
    // class is 0 then 2; the press flash is 4 then 5)
    void ControlState(int control, int state);

    /// <summary>The sheet changed in a way a host that draws it should redraw (the scores, the points, the name, the portrait).</summary>
    // DIVERGENCE: a screen that draws the original's way (<see cref="SheetPart"/>, <see cref="DrawDie"/>, <see cref="PicturesChanged"/>) ignores this; it stays for the screens that redraw everything
    void Changed();

    /// <summary>The window is set up: the page, the creation window, its panels and the surfaces that keep the sheet's background (the part of the open before the first picture).</summary>
    /// <param name="slot">the party slot</param>
    /// <param name="isNew">a new character is made (the edit slot is the "new" value)</param>
    // orig: sub_6F48F exe 0x65C3F after the scratch records: sub_27B2A, DS:3CD4 = 0, sub_356B8 (5, 0x34), sub_7BC93 (picture 1 at (0, 0)), sub_6BCD2 (WIND 3011 at (0, 0), the callback
    // sub_6FA5E), sub_3572A (the same callback as the global handler), sub_70E80 for the five panels (BMP 20083..20087), the four surfaces and ten sub-surfaces with their backups
    // (sub_1C02D, sub_1BFA8, sub_2D163), the class marker BMP 20047 and the dice BMP 20048..20058
    // DIVERGENCE (default): nothing is made
    void WindowOpening(int slot, bool isNew)
    {
    }

    /// <summary>Draws a die face (the opening picture, or a frame of the roll) on the page.</summary>
    /// <param name="die">the index 0..10 into the loaded dice BMP 20048..20058</param>
    // orig: gfx_draw_bitmap_checked (1, 139, 66, 0, the die bitmap, 0) in sub_6F48F and sub_6DDAA exe 0x6435A
    void DrawDie(int die)
    {
    }

    /// <summary>Draws the race picture and the portrait box of the character being made, and the NAME: label (the end of the open's drawing).</summary>
    // orig: sub_6F48F: sub_7BDAA (combat word +0x18 + 0x12 at (50, 60)), sub_70F54 (the scratch combat record at (145, 22)), window_format_text (4, 125) "NAME:"
    void OpeningPictures()
    {
    }

    /// <summary>The picture arrows moved the picture: the race picture and the portrait are drawn again.</summary>
    // orig: sub_6CCB3 exe 0x63263; UNCERTAIN: the routine's code is not at hand; the portrait panel and the strip behind the race picture are restored from their backup surfaces and both pictures redrawn
    void PicturesChanged()
    {
    }

    /// <summary>The name field takes a text (the generated name, the default name).</summary>
    // orig: sub_3D896 (window, 0xFA3, text)
    void WriteName(string name)
    {
    }

    /// <summary>The text of the name field, at most fifteen characters, or null when the screen has no field.</summary>
    // orig: sub_3D914 (window, 0xFA3, buffer, 15)
    string? ReadName() => null;

    /// <summary>The sheet's fixed parts are drawn: the six ability labels, the square bullets beside them and the markers.</summary>
    // orig: sub_6F48F after the name: sub_6EB6F (the window, 0xF62 - 0x17, 0xF64 - 2), 421D:00B1 = sub_6EA3F (0xF62 - 0x1E, 0xF64, 1), 421D:00B6 = sub_6EAC1 (0xF72 - 7, 0xF74, 0xF92 - 7, 0xF94, 1)
    void SheetFrame()
    {
    }

    /// <summary>The marker of a chosen class is drawn beside its button.</summary>
    /// <param name="cls">the creation class id (1..8)</param>
    /// <param name="y">the top of the marker (the table word at 38D4:0x199 + 2 * class, plus one)</param>
    // orig: sub_6D650 exe 0x63C00: gfx_draw_bitmap_checked (1, 0xDA, the table word + 1, 0, the BMP 20047 at DS:0F32, frame 1), then the control 0x7D1 + class goes to states 0 and 2
    void DrawClassMark(int cls, int y)
    {
    }

    /// <summary>A part of the sheet is drawn after the page behind it was restored.</summary>
    /// <param name="part">which part</param>
    // orig: sub_6F00B exe 0x657BB and the step handlers sub_6D1E9, sub_6D248, sub_6D474: sub_2D163 (the backup of the part's rectangle to its sub-surface), then the part's draw
    void SheetPart(CreationSheetPart part)
    {
    }

    /// <summary>A sub-window (the sphere or the element window) is made over the creation window, or freed.</summary>
    // orig: sub_711C7 exe 0x67BD7 (WIND 3012 at (210, 88), callback sub_6DD47) and sub_6DB34 exe 0x640E4 (WIND 3013 at (210, 88), callback sub_6DCE6); sub_368F1 frees one
    void SubWindow(CreationSubWindow which, bool open)
    {
    }

    /// <summary>The page is shown (the end of the open, a frame of the roll).</summary>
    // orig: sub_71403 exe 0x67413 (the display exchange) with, at the end of the open, the arrow cursor sub_6C103 (0x11771)
    void Present()
    {
    }

    /// <summary>The creation window and its sub-windows, the surfaces and the pictures are freed, the callbacks taken away.</summary>
    // orig: sub_6FCEC exe 0x6649C: sub_29D26 (0), sub_2D205 for the surfaces, sub_6BC8F for the windows DS:0EA2, DS:0EA6 and DS:11A4, the pictures, sub_3572A / sub_3575A / sub_35742 (0)
    void WindowClosing()
    {
    }
}

/// <summary>The parts of the creation sheet that are drawn one at a time over their saved background.</summary>
public enum CreationSheetPart
{
    /// <summary>The gender and the race (421D:002A).</summary>
    GenderAndRace,

    /// <summary>The alignment (421D:002F).</summary>
    Alignment,

    /// <summary>The class names (421D:0034).</summary>
    Classes,

    /// <summary>The class levels (421D:0039).</summary>
    Levels,

    /// <summary>The experience line (4239:004D).</summary>
    Experience,

    /// <summary>The six ability scores (421D:00BB, sub_6EBB8: the page behind them is restored by the routine).</summary>
    Abilities,

    /// <summary>The hit points (sub_6E6BB).</summary>
    HitPoints,

    /// <summary>The psionic points (sub_6E73D).</summary>
    PsionicPoints,

    /// <summary>The armour class (sub_6E7C0).</summary>
    ArmourClass,

    /// <summary>The damage (421D:004D).</summary>
    Damage,
}

/// <summary>The two windows that open over the creation window's lower right panel.</summary>
public enum CreationSubWindow
{
    /// <summary>The psionic disciplines (WIND 3012: three sphere buttons and the element opener).</summary>
    Sphere,

    /// <summary>The element window (WIND 3013: four elements and its close button).</summary>
    Element,
}

/// <summary>A screen that shows nothing.</summary>
public sealed class NullCreationScreen : ICreationScreen
{
    /// <summary>The one instance.</summary>
    public static NullCreationScreen Instance { get; } = new();

    /// <inheritdoc />
    public void ControlState(int control, int state)
    {
    }

    /// <inheritdoc />
    public void Changed()
    {
    }
}

/// <summary>
/// The services creation reaches outside its screens: the character export file, the party's powers, the starting equipment and the new member's
/// place in the world. Every one has a default that does nothing and says so (a host that has the part wires it).
/// </summary>
public interface ICreationServices
{
    /// <summary>The external id a saved character (CHARSAVE.GFF, CACT chunk 1..19) holds, or null when there is no such chunk.</summary>
    // orig: vm_resource_read(CACT, n) in sub_70866 exe 0x67016; DIVERGENCE (default): no saved characters
    int? SavedCharacterId(int chunk) => null;

    /// <summary>The name text with a TEXT resource id (the random names of a race and gender), or null when the game has no such text.</summary>
    // orig: vm_resource_read(TEXT 0x54584554, n) in sub_71485 exe 0x67E95; DIVERGENCE (default): none, the original's fallback [NumberedDefault] is used
    string? NameText(int id) => null;

    /// <summary>Takes a power away from a member (sub_671DD): one use less of a prepared power.</summary>
    // orig: sub_671DD exe 0x5D10D; UNCERTAIN (default): not applied, the party's spell memory is not modelled here
    void ForgetPower(int slot, int power)
    {
    }

    /// <summary>Gives a member a power (sub_67145): one use more.</summary>
    // orig: sub_67145 exe 0x5D075; UNCERTAIN (default): not applied
    void LearnPower(int slot, int power)
    {
    }

    /// <summary>Sets up a member's spell lists after a preserver or priest level changed (sub_70647's lists).</summary>
    // orig: sub_70647 exe 0x66DF7 (the lists; fpanel's SpellMemory.SetUpSpellLists); default: not applied
    void SetUpSpellLists(int slot, int preserverLevel, int priestClass, bool arcane, bool divine)
    {
    }

    /// <summary>Gives a new member their class's starting equipment (sub_70C51 and sub_70A18).</summary>
    // orig: sub_70C51 exe 0x67401; DIVERGENCE (default): no equipment is given
    void GiveStartingEquipment(int slot)
    {
    }

    /// <summary>Writes the finished character to the character export file (sub_70113): the original updates CHARSAVE.GFF in the game folder.</summary>
    // orig: sub_70113 exe 0x668C3; DIVERGENCE (default): nothing is written (the installed game's folder is never written)
    void ExportCharacter(int slot)
    {
    }

    /// <summary>Makes the new member's object in the world at the party's place (sub_2E48A).</summary>
    // orig: sub_2E48A exe 0x2388A (called by sub_6FCEC); DIVERGENCE (default): no world object
    void PlaceMember(int slot)
    {
    }

    /// <summary>Opens the spell and psionic screen of a member after its creation or edit (the screen the member was last on); false when the host has none.</summary>
    // orig: sub_8F535 (called by sub_6FCEC when DS:4971 + 2 * slot is 3); default: none, the statistics screen opens instead
    bool OpenSpells(int slot) => false;

    /// <summary>Opens the effect screen of a member after its creation or edit; false when the host has none.</summary>
    // orig: sub_866C7 (called by sub_6FCEC when DS:4971 + 2 * slot is 4); default: none, the statistics screen opens instead
    bool OpenEffects(int slot) => false;

    /// <summary>Clears a member's action table (sub_88F90: eleven 12-byte records).</summary>
    // orig: sub_88F90 exe 0x81470; UNCERTAIN (default): the table (mechanic_item_83f98b) is not modelled
    void ClearActionTable(int slot)
    {
    }
}

/// <summary>The default services: all the do-nothing defaults.</summary>
public sealed class DefaultCreationServices : ICreationServices
{
    /// <summary>The one instance.</summary>
    public static DefaultCreationServices Instance { get; } = new();
}
