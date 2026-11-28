namespace DarkSun.Core.World;

/// <summary>
/// A region's cell grid (the GMAP layer): 128 x 98 cells, one byte each, row-major. Bits 0..4 are a wall index
/// (0: none), bits 5..7 are flags the game reads and sets. The game also works with no grid loaded; the flag rules
/// below take a nullable grid for that reason.
/// </summary>
// UNCERTAIN: the code shows what the flags do (a cell with 0x40 is not stepped onto, one with 0x80 blocks the line of sight, an actor's footprint
// sets 0x20 and 0x40 together and a region load clears 0x20), not what the original calls them. save_pack_visibility_bits keeps the blocked bit
// where the occupied bit is clear, and the sight bit.
public sealed class RegionGrid
{
    /// <summary>The columns of the grid.</summary>
    public const int Width = 128;

    /// <summary>The rows of the grid.</summary>
    public const int Height = 98;

    /// <summary>The cells of the grid.</summary>
    public const int Cells = Width * Height;

    /// <summary>The shift from a pixel to its cell: a cell is 16 pixels wide and tall.</summary>
    public const int TileShift = 4;

    /// <summary>The width and height of a cell in pixels.</summary>
    public const int TileSize = 1 << TileShift;

    /// <summary>The bits of a cell that hold its wall index.</summary>
    public const byte WallMask = 0x1F;

    /// <summary>The cell bit (0x20) an actor's footprint sets while it stands there (<c>ActorPlacer.OccupiedMask</c> sets it with <see cref="Blocked"/>); loading a region clears it from every cell.</summary>
    public const byte Occupied = 0x20;

    /// <summary>The cell bit (0x40) that stops walks and placements (a wall, or an actor's footprint); outside the grid counts as blocked.</summary>
    public const byte Blocked = 0x40;

    /// <summary>The cell bit (0x80) that blocks the line of sight.</summary>
    public const byte BlocksSight = 0x80;

    // The first names of the three bits, kept for the oracle's replay program and the tests, which spell them so; new code uses the names above.
    /// <summary>The old name of <see cref="Occupied"/>.</summary>
    public const byte Flag20 = Occupied;

    /// <summary>The old name of <see cref="Blocked"/>.</summary>
    public const byte Flag40 = Blocked;

    /// <summary>The old name of <see cref="BlocksSight"/>.</summary>
    public const byte Flag80 = BlocksSight;

    private readonly byte[] _cells;

    public RegionGrid(byte[] cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Length != Cells)
        {
            throw new ArgumentException($"A region grid has {Cells} cells.", nameof(cells));
        }
        _cells = cells;
    }

    /// <summary>The cells' bytes, row by row.</summary>
    public ReadOnlySpan<byte> Bytes => _cells;

    /// <summary>The byte of a cell.</summary>
    public byte this[int x, int y] => _cells[y * Width + x];

    /// <summary>The wall index of a cell (0 for none).</summary>
    public int Wall(int x, int y) => this[x, y] & WallMask;

    /// <summary>The <see cref="Blocked"/> bit of a cell; 1 when no grid is loaded or the cell is outside the region.</summary>
    // orig: sub_243CC exe 0x197CC matched; tests: RegionTests
    // C: x and y are compared unsigned (x < 0x80, y < 0x62), so negative coordinates are outside too.
    public static int GetFlag40(RegionGrid? grid, int x, int y) => Inside(grid, x, y) ? grid![x, y] & Blocked : 1;

    /// <summary>The <see cref="BlocksSight"/> bit of a cell; 0 when no grid is loaded or the cell is outside the region.</summary>
    // orig: sub_24404 exe 0x19804 matched; tests: RegionTests
    public static int GetFlag80(RegionGrid? grid, int x, int y) => Inside(grid, x, y) ? grid![x, y] & BlocksSight : 0;

    /// <summary>The <see cref="Occupied"/> bit of a cell; 0 when no grid is loaded or the cell is outside the region.</summary>
    // orig: sub_2443B exe 0x1983B matched; tests: RegionTests
    public static int GetFlag20(RegionGrid? grid, int x, int y) => Inside(grid, x, y) ? grid![x, y] & Occupied : 0;

    /// <summary>Sets a flag; nothing happens when no grid is loaded or the cell is outside the region.</summary>
    // orig: sub_24472 exe 0x19872 matched (40); sub_244A1 exe 0x198A1 matched (80); sub_244D0 exe 0x198D0 matched (20);
    // tests: RegionTests
    // orig: sub_24342 exe 0x19742 (mapped by the gap audit: this reproduces it)
    public static void SetFlag(RegionGrid? grid, int x, int y, byte flag)
    {
        if (Inside(grid, x, y))
        {
            grid!._cells[y * Width + x] |= flag;
        }
    }

    /// <summary>Clears a flag; nothing happens when no grid is loaded or the cell is outside the region.</summary>
    // orig: sub_244FF exe 0x198FF matched (40); sub_2452E exe 0x1992E matched (80); tests: RegionTests
    // orig: sub_24373 exe 0x19773 (mapped by the gap audit: this reproduces it)
    public static void ClearFlag(RegionGrid? grid, int x, int y, byte flag)
    {
        if (Inside(grid, x, y))
        {
            grid!._cells[y * Width + x] &= (byte)~flag;
        }
    }

    private static bool Inside(RegionGrid? grid, int x, int y) => grid is not null && (uint)x < Width && (uint)y < Height;
}
