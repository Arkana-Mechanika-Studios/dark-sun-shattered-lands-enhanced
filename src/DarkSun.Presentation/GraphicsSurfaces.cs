namespace DarkSun.Presentation;

/// <summary>
/// The resident graphics surface table: 256 slots with the paragraph base, the size in paragraphs, the four corners and the flags, and the arena the
/// planar storage is carved from. A surface is a handle (the slot number); its pixels are the renderer's business, so only the bookkeeping is modelled.
/// </summary>
// orig: the tables gfx_surface_{base_or_parent,aux,left,top,right,bottom,flags}_table CS:0004..0C04 (exe 0xEC04..), the arena cells CS:0E4C (limit) and CS:0E4E (next free paragraph)
// orig: gfx_surface_create sub_1BFA8 exe 0x113A8 asm; setters sub_1DA3F/58/71/8A exe 0x12E3F/58/71/8A asm; getters sub_1DAA3/B9/CF/E5 exe 0x12EA3/B9/CF/E5 asm;
// gfx_release_surface sub_2D205 exe 0x22605 matched; tests: PrimitivesReplayTests, SurfaceTests
public sealed class GraphicsSurfaces
{
    /// <summary>The number of slots in every table.</summary>
    public const int SlotCount = 256;

    private const ushort FreeFlag = 0x80;
    private const ushort SubSurfaceFlag = 0x40;
    private const ushort ReservedFlag = 0x20;
    private const ushort MaxPlanarBytes = 0x3E80;

    private readonly ushort[] _base = new ushort[SlotCount];
    private readonly ushort[] _size = new ushort[SlotCount];
    private readonly short[] _left = new short[SlotCount];
    private readonly short[] _top = new short[SlotCount];
    private readonly short[] _right = new short[SlotCount];
    private readonly short[] _bottom = new short[SlotCount];
    private readonly ushort[] _flags = new ushort[SlotCount];

    /// <summary>
    /// A table with the slots free except the first two (the visible and the working screen, which a release keeps).
    /// </summary>
    /// <param name="arenaNext">the next free paragraph of the arena (CS:0E4E)</param>
    /// <param name="arenaLimit">the arena limit in paragraphs (CS:0E4C)</param>
    /// <param name="move">called by <see cref="Delete"/> when it slides a surface down: (source paragraph, destination paragraph, size in paragraphs)</param>
    // UNCERTAIN: the original builds the table elsewhere (a surface setup routine not ported); the first two slots are taken to be the screen pages the
    // release leaves alone (handles <= 1), the rest free (bit 0x80 of the flags is what the slot search looks for).
    public GraphicsSurfaces(ushort arenaNext, ushort arenaLimit, Action<ushort, ushort, ushort>? move = null)
    {
        ArenaNext = arenaNext;
        ArenaLimit = arenaLimit;
        Move = move;
        Array.Fill(_flags, FreeFlag);
        _flags[0] = _flags[1] = 0;
    }

    /// <summary>The next free paragraph of the arena.</summary>
    public ushort ArenaNext { get; private set; }

    /// <summary>The arena limit.</summary>
    public ushort ArenaLimit { get; }

    private Action<ushort, ushort, ushort>? Move { get; }

    /// <summary>
    /// Creates a surface from four inclusive corners: the first free slot, planar storage of ((right >> 2) - (left >> 2) + 1) * (bottom - top + 1) bytes
    /// (rejected when the product needs more than 16 bits or exceeds 0x3E80), rounded up to paragraphs and checked against the arena limit.
    /// </summary>
    /// <returns>the handle, or 0xFFFF when there is no free slot, the size is rejected or the arena is full</returns>
    // orig: sub_1BFA8 exe 0x113A8 asm; the slot search is the near routine CS:2707 exe 0x11307; tests: PrimitivesReplayTests
    // C: the column count and the row count are 16-bit (shr is logical, so a negative corner counts as a large unsigned one) and the multiplication is
    // mul ax,bx with a nonzero DX rejecting; the paragraph sum is 16-bit and compared unsigned with the limit; the fields are written only after every check.
    // UNVERIFIED: only the rectangle (4,6,19,17) has an original case; malformed or reversed corners follow the code, not an observation.
    public ushort Create(short left, short top, short right, short bottom)
    {
        var slot = FreeSlot();
        if (slot < 0)
        {
            return 0xFFFF;
        }
        var columns = (ushort)(((ushort)right >> 2) - ((ushort)left >> 2) + 1);
        var rows = (ushort)(bottom - top + 1);
        var product = (uint)columns * rows;
        if ((product >> 16) != 0 || (ushort)product > MaxPlanarBytes)
        {
            return 0xFFFF;
        }
        var paragraphs = (ushort)(((ushort)product + 0xF) >> 4);
        var next = (ushort)(ArenaNext + paragraphs);
        if (next > ArenaLimit)
        {
            return 0xFFFF;
        }
        _base[slot] = ArenaNext;
        ArenaNext = next;
        _size[slot] = paragraphs;
        _left[slot] = left;
        _top[slot] = top;
        _right[slot] = right;
        _bottom[slot] = bottom;
        _flags[slot] = 0;
        return (ushort)slot;
    }

    /// <summary>
    /// Creates a sub-surface: a window onto a rectangle of a parent surface that shares the pixels of the root surface the parent chain ends in.
    /// The rectangle is in the parent's coordinates and must lie inside the parent's four corners; nothing is allocated from the arena.
    /// </summary>
    /// <returns>the handle, or 0xFFFF when there is no free slot or a corner lies outside the parent</returns>
    // orig: sub_1C02D exe 0x1142D asm; the slot search is the near routine CS:2707 exe 0x11307; tests: SurfaceTests
    // C: the corners are compared signed, left and top against the parent's left and top, right and bottom against its right and bottom; a rectangle
    // with right < left or bottom < top is not refused. The slot's link word is written before the checks and each corner as it passes, so a refused
    // rectangle leaves the free slot with a link, a size of 0 and the corners that passed; its flags stay free (0x80), only a success sets 0x40.
    // UNVERIFIED: no original case; ported from the symbolic assembly.
    // DIVERGENCE: a parent handle of 256 or more reads into the neighbouring table in the original; here it throws, as the getters do.
    public ushort CreateSub(ushort parent, short left, short top, short right, short bottom)
    {
        var slot = FreeSlot();
        if (slot < 0)
        {
            return 0xFFFF;
        }
        _base[slot] = (ushort)(Root(parent) * 2);
        _size[slot] = 0;
        if (left < _left[parent])
        {
            return 0xFFFF;
        }
        _left[slot] = left;
        if (top < _top[parent])
        {
            return 0xFFFF;
        }
        _top[slot] = top;
        if (right > _right[parent])
        {
            return 0xFFFF;
        }
        _right[slot] = right;
        if (bottom > _bottom[parent])
        {
            return 0xFFFF;
        }
        _bottom[slot] = bottom;
        _flags[slot] = SubSurfaceFlag;
        return (ushort)slot;
    }

    /// <summary>The root surface of a handle: the handle itself, or the surface at the end of its chain of sub-surface links.</summary>
    // orig: the parent walk of sub_1C02D exe 0x1142D (test flags & 0x40, load the link): a sub-surface's link word is the byte offset of its root, twice the handle
    public ushort Root(ushort handle)
    {
        while ((_flags[handle] & SubSurfaceFlag) != 0)
        {
            handle = (ushort)(_base[handle] >> 1);
        }
        return handle;
    }

    /// <summary>The surface the drawing routines work on: its own corners and, separately, those of the root surface its pixels live in.</summary>
    /// <param name="Base">the slot's base word (the link to the root, twice its handle, for a sub-surface)</param>
    /// <param name="Aux">the slot's size word</param>
    /// <param name="Left">the left corner in pixels</param>
    /// <param name="Top">the top corner</param>
    /// <param name="Right">the right corner</param>
    /// <param name="Bottom">the bottom corner</param>
    /// <param name="Pitch">the width in groups of four pixels: (right >> 2) - (left >> 2) + 1</param>
    /// <param name="Height">the rows: bottom - top + 1</param>
    /// <param name="Flags">the slot's flags</param>
    // orig: the gfx_active_* cells and the gfx_backing_* cells that sub_1DAFB exe 0x12EFB asm fills (and every drawing routine fills for itself in the same way)
    public readonly record struct SurfaceView(ushort Base, ushort Aux, short Left, short Top, short Right, short Bottom, ushort Pitch, ushort Height, ushort Flags);

    /// <summary>The active surface of the last <see cref="Select"/>: the drawing target.</summary>
    public SurfaceView Active { get; private set; }

    /// <summary>The backing surface of the last <see cref="Select"/>: the root of the active surface's sub-surface chain (the active surface itself when it has no parent).</summary>
    public SurfaceView Backing { get; private set; }

    /// <summary>
    /// Makes a surface the active drawing target: its slot is copied into the active cells, the root its sub-surface links lead to into the backing cells, and the
    /// backing surface's base is the answer.
    /// </summary>
    /// <returns>the base word of the backing surface (the segment its pixels start at)</returns>
    // orig: sub_1DAFB exe 0x12EFB asm: for the handle, base / size / left / top / right / bottom / flags into the active cells (the width in four-pixel groups
    // and the height derived), then while the flags have 0x40 follow the link word to the parent's slot, and the same copy into the backing cells; the answer is the backing base
    // UNVERIFIED: no original case; ported from the symbolic assembly. The routine for the same selection without an answer (sub_1CB7C exe 0x11F7C) is the same load
    // DIVERGENCE: the drawing routines take the surface explicitly, so the cells are only a record of the last selection (the text routines read it as the original does);
    // a handle of 256 or more reads into the neighbouring table in the original; here it throws, as the getters do.
    public ushort Select(ushort handle)
    {
        Active = ViewOf(handle);
        Backing = ViewOf(Root(handle));
        return Backing.Base;
    }

    // C: the width in groups is (right >> 2) - (left >> 2) + 1 with logical shifts of the 16-bit words, so a negative corner counts as a large one; the height is a 16-bit difference
    private SurfaceView ViewOf(ushort handle) =>
        new(_base[handle], _size[handle], _left[handle], _top[handle], _right[handle], _bottom[handle],
            (ushort)(((ushort)_right[handle] >> 2) - ((ushort)_left[handle] >> 2) + 1), (ushort)(_bottom[handle] - _top[handle] + 1), _flags[handle]);

    /// <summary>The slot's left word; the getters index the tables by the handle and never validate it.</summary>
    // orig: sub_1DAA3 exe 0x12EA3 asm; tests: PrimitivesReplayTests
    // DIVERGENCE: a handle of 256 or more reads into the neighbouring table in the original; here it throws.
    public short Left(ushort handle) => _left[handle];

    /// <summary>The slot's right word.</summary>
    // orig: sub_1DAB9 exe 0x12EB9 asm; tests: PrimitivesReplayTests
    public short Right(ushort handle) => _right[handle];

    /// <summary>The slot's top word.</summary>
    // orig: sub_1DACF exe 0x12ECF asm; tests: PrimitivesReplayTests
    public short Top(ushort handle) => _top[handle];

    /// <summary>The slot's bottom word.</summary>
    // orig: sub_1DAE5 exe 0x12EE5 asm; tests: PrimitivesReplayTests
    public short Bottom(ushort handle) => _bottom[handle];

    /// <summary>Sets the left corner; no clamping, no rectangle check, the storage is not resized.</summary>
    // orig: sub_1DA3F exe 0x12E3F asm; tests: PrimitivesReplayTests
    public void SetLeft(ushort handle, short value) => _left[handle] = value;

    /// <summary>Sets the right corner (no clamping).</summary>
    // orig: sub_1DA58 exe 0x12E58 asm; tests: PrimitivesReplayTests
    public void SetRight(ushort handle, short value) => _right[handle] = value;

    /// <summary>Sets the top corner (no clamping).</summary>
    // orig: sub_1DA71 exe 0x12E71 asm; tests: PrimitivesReplayTests
    public void SetTop(ushort handle, short value) => _top[handle] = value;

    /// <summary>Sets the bottom corner (no clamping).</summary>
    // orig: sub_1DA8A exe 0x12E8A asm; tests: PrimitivesReplayTests
    public void SetBottom(ushort handle, short value) => _bottom[handle] = value;

    /// <summary>Whether a slot is in use (bit 0x80 of its flags clear).</summary>
    public bool IsAllocated(ushort handle) => (_flags[handle] & FreeFlag) == 0;

    /// <summary>The slot's size in paragraphs.</summary>
    public ushort Paragraphs(ushort handle) => _size[handle];

    /// <summary>The slot's base paragraph.</summary>
    public ushort Base(ushort handle) => _base[handle];

    /// <summary>
    /// Releases a surface: a handle of 0 or 1 (or any negative one) is answered as it is and kept; any other handle is deleted and the answer is -1.
    /// </summary>
    /// <returns>the handle itself, or -1 (FFFF)</returns>
    // orig: gfx_release_surface sub_2D205 exe 0x22605 matched; tests: PrimitivesReplayTests
    // C: the comparison is signed, so negative handles are kept too.
    public int Release(short handle)
    {
        if (handle <= 1)
        {
            return handle;
        }
        Delete((ushort)handle);
        return -1;
    }

    /// <summary>
    /// Frees a surface slot. An already free or reserved slot is left alone; a sub-surface only has its flag set; otherwise the arena shrinks by the
    /// surface size and every later surface is slid down over the gap (a sweep over the slots, repeated while a surface starts where the previous one ended).
    /// </summary>
    // orig: gfx_delete_surface sub_1C0C5 exe 0x114C5 asm; tests: SurfaceTests
    // UNVERIFIED: no original case (the release case reaches it with a lone surface, where no slide happens); ported from the symbolic assembly.
    // DIVERGENCE: the original also sets the VGA graphics-controller write mode (ports 3CE/3C4) around the slide for its latch copies; the pixels are the
    // renderer's, which is told of each slide through the move callback.
    public void Delete(ushort handle)
    {
        if ((_flags[handle] & (FreeFlag | ReservedFlag)) != 0)
        {
            return;
        }
        _flags[handle] |= FreeFlag;
        if ((_flags[handle] & SubSurfaceFlag) != 0)
        {
            return;
        }
        var gap = _size[handle];
        ArenaNext = (ushort)(ArenaNext - gap);
        var end = (ushort)(_base[handle] + gap);
        while (true)
        {
            var slid = false;
            for (var k = 0; k < SlotCount; k++)
            {
                if ((_flags[k] & 0xE0) != 0 || _base[k] != end)
                {
                    continue;
                }
                var from = _base[k];
                _base[k] = (ushort)(from - gap);
                Move?.Invoke(from, _base[k], _size[k]);
                end = (ushort)(from + _size[k]);
                slid = true;
                break;
            }
            if (!slid)
            {
                return;
            }
        }
    }

    // orig: the near routine CS:2707 exe 0x11307 (xor si,si; mov cx,100h; test flags,80h): the first slot whose free bit is set, or the carry flag
    private int FreeSlot()
    {
        for (var k = 0; k < SlotCount; k++)
        {
            if ((_flags[k] & FreeFlag) != 0)
            {
                return k;
            }
        }
        return -1;
    }
}
