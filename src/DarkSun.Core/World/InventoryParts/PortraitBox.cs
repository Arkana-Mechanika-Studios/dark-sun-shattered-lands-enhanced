namespace DarkSun.Core.World.Inventory;

/// <summary>A character's portrait picture drawn in the 30 by 30 box of the inventory and creation windows.</summary>
/// <param name="pieces">the interface's table of pictures (the portraits are the entries 32 to 45)</param>
// orig: overlay 170 sub_70F54 exe 0x67964 (symbolic TASM, read against the disassembly); tests: PortraitBoxTests
public sealed class PortraitBox(PieceBitmaps pieces)
{
    /// <summary>The side of the box in pixels.</summary>
    public const int Size = 30;

    private const int PictureOffset = 0x18;
    private const int FirstPortrait = 0x20;
    private const int TallPicture = 0x20;

    private readonly PieceBitmaps _pieces = pieces ?? throw new ArgumentNullException(nameof(pieces));

    /// <summary>The table index of a portrait: the picture word of the combat record plus 32.</summary>
    public static int PieceIndex(ReadOnlySpan<byte> combatRecord) => (ushort)(combatRecord[PictureOffset] | combatRecord[PictureOffset + 1] << 8) + FirstPortrait;

    /// <summary>Draws the portrait of a combat record in the box whose top left corner is one pixel right of and below a point.</summary>
    /// <param name="combatRecord">the combat record (the first argument, a far pointer): the portrait picture is its word at +0x18</param>
    /// <param name="x">the box's left, less one</param>
    /// <param name="y">the box's top, less one</param>
    // orig: sub_70F54 exe 0x67964 (record, x, y): the picture is the piece sub_7BD24 (<see cref="PieceBitmaps.Load"/>) loads at the record's word +0x18 plus 0x20; the
    // frame 0 is as wide and high as gfx_bitmap_width and _height say; it is centred across the box, (30 - width) / 2 + x + 1, and stands on the box's bottom, y + 31 -
    // height (or at its top, y + 1, when it is more than 32 high); a picture wider or higher than 30 is drawn through a sub-surface of the screen that holds the
    // box from (x + 1, y + 1) to (x + 30, y + 30) (sub_1C02D, gfx_draw_bitmap_checked, sub_2D205), else on the screen (surface 1); the picture is then freed (sub_3FB3C)
    // C: the sums are 16-bit words; the halving of the margin truncates towards zero, so a picture wider than 30 starts left of the box
    // DIVERGENCE: a picture that cannot be loaded makes the original ask for the size of a null bitmap; here nothing is drawn. The free is the managed lifetime
    public void Draw(ReadOnlySpan<byte> combatRecord, int x, int y)
    {
        if (_pieces.Load(PieceIndex(combatRecord)) is not { } picture)
        {
            return;
        }
        var width = (short)picture.Width(0);
        var height = (short)picture.Height(0);
        var left = unchecked((short)(x + (Size - width) / 2 + 1));
        var top = unchecked((short)(height > TallPicture ? y + 1 : y + Size + 1 - height));
        if (width > Size || height > Size)
        {
            picture.DrawClipped(left, top, 0, x + 1, y + 1, x + Size, y + Size);
            return;
        }
        picture.Draw(left, top, 0);
    }
}
