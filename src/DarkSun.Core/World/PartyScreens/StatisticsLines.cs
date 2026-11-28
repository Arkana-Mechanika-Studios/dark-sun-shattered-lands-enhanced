using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The lines of the character statistics screen (overlay 199) that name a member's classes and show the member's weapons: the class names in the colours of
/// their classes, and the three weapon lines (a ranged weapon and two melee weapons) with each weapon's picture in a frame.
/// </summary>
// orig: overlay 199: sub_91AF4 exe 0x8A8B4 (matched C) and sub_91C14 exe 0x8A9D4 (mechanical asm, checked against it); the window is 40DE:0000; tests:
// StatisticsLinesTests
public sealed class StatisticsLines(GameWorld world, PieceBitmaps pieces)
{
    /// <summary>The control of the first weapon line (0x2BCF); the second and third follow.</summary>
    public const int FirstLineControl = 0x2BCF;

    /// <summary>The picture table index of the frame set the weapon lines draw their frames from.</summary>
    public const int FrameSet = PieceBitmaps.ScreenFrames;

    /// <summary>The frame of that set that is drawn behind a weapon's picture.</summary>
    public const int WeaponFrame = 2;

    /// <summary>The side of the square a weapon's picture is fitted into.</summary>
    public const int PictureSize = 16;

    // the data-segment table of the class names: far pointers, four bytes each, the classes 1 to 20 (the table DS:1200 holds 20 names: the Thief, class 17, is the first past 16; the original indexes it unchecked, sub_7B881)
    private const int ClassNames = 0x1200;
    private const int ClassCount = 20;

    // the item record's words and bytes: the picture (+0x0C), the slot (+0x11) and the name (+0x12)
    private const int ItemPicture = 0x0C;
    private const byte OffhandSlot = 0x0A;

    // the weapon lines: a ranged weapon, then two melee weapons
    private const int Lines = 3;

    private readonly PieceBitmaps _pieces = pieces ?? throw new ArgumentNullException(nameof(pieces));

    /// <summary>The world whose party the screen shows.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The statistics window, or null while there is none.</summary>
    // orig: the far pointer 40DE:0000; the window the weapon lines are drawn into and the one whose presence turns the class colours on
    public IWindowCanvas? Window { get; set; }

    private PartsData Data => World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");

    private IWindowCanvas Statistics => Window ?? throw new InvalidOperationException("The statistics window is not open (40DE:0000 is null).");

    private IPartyPresentation Presentation => World.PartyPresentation;

    /// <summary>Writes the names of a character's classes with slashes between them at a point of a window, each in the colour of its class.</summary>
    /// <param name="window">The window drawn into.</param>
    /// <param name="character">The character record (71 bytes).</param>
    /// <param name="x">The left edge of the line.</param>
    /// <param name="y">The top of the line.</param>
    // orig: sub_91AF4 exe 0x8A8B4 (matched C; a0 the window, a4 the character, a8 and a10 the point): sub_7B881 (ClassLine.Draw) with the window, the character, the
    // point and the class name table DS:1200 (the call's other word, 0xFE, is not read by it)
    // C: the colours are on while the window 40DE:0000 is open (ClassLine reads its far pointer for a null)
    public void DrawClassLine(IWindowCanvas window, ReadOnlySpan<byte> character, int x, int y) =>
        new ClassLine(Data).Draw(window, character, x, y, Data.Texts(ClassNames, ClassCount), Window is not null);

    /// <summary>
    /// Draws the three weapon lines of the member: a frame at each line's control, then for each line that has a weapon the weapon's picture (fitted into the
    /// frame, centred when it is small and cut when it is large), and records which item and which name each line shows.
    /// </summary>
    // orig: sub_91C14 exe 0x8A9D4 (mechanical asm): sub_91F93 (StatisticsHover.Reset); the display hold; the frame set sub_7BD24(8); when it is loaded, frame 2 is
    // drawn at each of the controls 0x2BCF to 0x2BD1 (their rectangle in the window 40DE:0000 plus the origin of DS:11A4); the member's object graph is collected
    // (sub_2BACD); for each of the three lines the weapon is the first ranged weapon (sub_6362A from -2 with reach 2), the first melee weapon (from -2, reach 1) and
    // the next melee weapon after it; a line with none stays empty; the weapon's item record (DS:165D + 0x15 * item) gives its name (word +0x12) and its
    // picture, the word +0x0C, which is made by sub_7B837 (ContainerInventory.ItemIcon) and stored when it is 0; the BMP of that picture is read; the line's place is
    // 0 for the first line, 2 when the item's slot byte (+0x11) is 0xA and 1 for any other; D_9CEC and D_9CE6 of that place take the item and the name; the place's
    // control rectangle is read, and when the control is not there the picture is dropped; a picture over 16 by 16 is drawn into a sub-surface cut to the square
    // (sub_1C02D, gfx_draw_bitmap_checked, sub_2D205), a smaller one centred in it; the screen is flushed (sub_284FD(0)) at the end
    // C: the rectangle of a failed control query is what the last query left (zeros before any); the centring halves are C divisions of a signed int; a failed sub-surface
    // ends the function at once, without the flush
    // C: the second and third lines can land on the same place, as a weapon of slot 0xA takes place 2 whichever line it is on
    // DIVERGENCE: the frame set, the pictures and the sub-surface are the host's bitmaps (the originals' buffers are freed by the host); a world without an open window
    // raises InvalidOperationException (the original reads through a null pointer)
    public void DrawWeaponLines()
    {
        var window = Statistics;
        var hover = World.StatisticsHover;
        var records = World.CombatRecords;
        hover.Reset();
        var rectangle = default(GuiRectangle);
        if (_pieces.Load(FrameSet) is { } frames)
        {
            for (var line = 0; line < Lines; line++)
            {
                ScreenWindow.QueryRectangle(window.Controls, FirstLineControl + line, ref rectangle);
                frames.Draw(unchecked((short)(rectangle.Left + window.Left)), unchecked((short)(rectangle.Top + window.Top)), WeaponFrame);
            }
        }
        var list = new AttackList();
        list.Collect(World, World.Inventory.State.SelectedActor);
        var weapon = WeaponLines.None;
        for (var line = 0; line < Lines; line++)
        {
            weapon = WeaponLines.Next(list, records, line, weapon);
            if (weapon == WeaponLines.None)
            {
                continue;
            }
            var item = list.Index(weapon);
            var record = records.Item(item);
            var name = CombatRecords.Word(record, CombatRecords.ItemName);
            var picture = CombatRecords.Word(record, ItemPicture);
            if (picture == 0)
            {
                picture = (short)World.Containers.ItemIcon(item);
                CombatRecords.SetWord(record, ItemPicture, picture);
            }
            var bitmap = picture != 0 ? Presentation.LoadBitmap(picture) : null;
            if (bitmap is null)
            {
                continue;
            }
            var place = line == 0 ? 0 : record[CombatRecords.ItemSlot] == OffhandSlot ? 2 : 1;
            hover.Items[place] = item;
            hover.Texts[place] = name;
            if (ScreenWindow.QueryRectangle(window.Controls, FirstLineControl + place, ref rectangle) != 0)
            {
                continue;
            }
            var left = unchecked((short)(rectangle.Left + window.Left));
            var top = unchecked((short)(rectangle.Top + window.Top));
            var width = unchecked((short)bitmap.Width(0));
            var height = unchecked((short)bitmap.Height(0));
            if (width > PictureSize || height > PictureSize)
            {
                if (!Presentation.DrawBitmapClipped(bitmap, left + 1, top + 1, left + 1, top + 1, left + PictureSize, top + PictureSize))
                {
                    return;
                }
            }
            else
            {
                bitmap.Draw(unchecked((short)(left + (PictureSize - width) / 2 + 1)), unchecked((short)(top + (PictureSize - height) / 2 + 1)), 0);
            }
        }
        window.Refresh();
    }
}
