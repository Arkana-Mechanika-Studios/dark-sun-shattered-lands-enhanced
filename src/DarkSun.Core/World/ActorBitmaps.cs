namespace DarkSun.Core.World;

/// <summary>What the animation stepping needs to know about a sprite bitmap: how many frames it has and each frame's size.</summary>
// orig: the bitmap header words read by sub_1FF06 exe 0x1F306 (frame count at +4), gfx_bitmap_width sub_20EC2 exe 0x202C2 and
// gfx_bitmap_height sub_20F1C exe 0x2031C (the frame record's first two words); the host supplies them from the game's BMP resources
public interface IBitmapSizes
{
    /// <summary>The number of frames of a bitmap resource, or null when the resource is missing.</summary>
    int? FrameCount(int bitmap);

    /// <summary>The width and height of a frame, or null when the frame does not exist.</summary>
    (int Width, int Height)? FrameSize(int bitmap, int frame);

    /// <summary>The size in bytes of a bitmap resource, or null when the host does not know it (the bitmap cache then takes any size).</summary>
    // orig: vm_resource_size, called by the bitmap cache sub_30BA6 exe 0x25FA6
    int? ResourceSize(int bitmap) => null;

    /// <summary>The size in bytes of a wall art resource (WALL, GPLDATA.GFF), or null when the game has none.</summary>
    // orig: vm_resource_size('WALL', id), called by the bitmap cache sub_30BA6 exe 0x25FA6 for the region's wall art (sub_2F243 exe 0x24643)
    int? WallSize(int wall) => null;
}

/// <summary>Bitmaps nobody supplies: no actor can load a sprite.</summary>
// DIVERGENCE: the world starts with these; the host replaces them with the game's bitmaps
public sealed class NoBitmapSizes : IBitmapSizes
{
    public static NoBitmapSizes Instance { get; } = new();

    // orig: sub_1FF06 exe 0x15306 (mapped by the gap audit: this reproduces it)
    public int? FrameCount(int bitmap) => null;

    public (int Width, int Height)? FrameSize(int bitmap, int frame) => null;
}

/// <summary>
/// Loading an actor's sprite bitmap: the actor's bitmap slot, its frame, and the frame's width and height (bytes +15, +17, +18, +19
/// of its record). The slot only says that a bitmap is loaded; the pixels are the renderer's.
/// </summary>
// orig: sub_30AFF exe 0x25EFF (the bitmap preparation) over the bitmap cache sub_30BA6 exe 0x25FA6 and its 300 sixteen-byte slots
// at 3E60:0000
// DIVERGENCE: the bitmap cache's memory management (eviction, reloading, the per-slot flags) is not modelled: a bitmap keeps the slot
// it first got; a bitmap that does not exist gets no slot (-1) as in a failed load
public sealed class ActorBitmaps(ActorTable actors, Func<IBitmapSizes> sizes, Func<uint> clock, Func<bool>? resourcesEnabled = null) : IActorBitmaps
{
    private const int Slots = 300;
    private const int NoResource = -1;
    private const int NoBitmapWord = 0xFFFF;
    private const int LargestResource = 60000;
    private const int AlternateOffset = 1;

    private readonly int[] _bitmap = Enumerable.Repeat(-1, Slots).ToArray();

    // the slots the region's wall art holds (LoadRegionWalls); the Fixed mode never gives them up
    private readonly bool[] _wall = new bool[Slots];

    /// <summary>The game's mode, read when the cache is full (none: <see cref="GameplayMode.Classic"/>).</summary>
    public Func<GameplayMode>? ModeSource { get; set; }

    /// <summary>The bitmap resource a slot holds, or -1.</summary>
    public int BitmapOf(int slot) => (uint)slot < Slots ? _bitmap[slot] : -1;

    /// <summary>Puts a bitmap resource in a slot (a replay's start state: the cache the original had when the case was taken).</summary>
    internal void Bind(int slot, int bitmap) => _bitmap[slot] = bitmap;

    /// <summary>The number of frames of the bitmap in a slot (0 when none).</summary>
    // orig: sub_1FF06 exe 0x1F306
    public int FrameCount(int slot) => BitmapOf(slot) is var id and >= 0 ? sizes().FrameCount(id) ?? 0 : 0;

    /// <summary>The width and height bytes of a frame; a frame that does not exist gives the word FFFF narrowed to FF.</summary>
    // orig: sub_20EC2 / sub_20F1C, narrowed to a byte by their callers
    public (byte Width, byte Height) FrameBytes(int slot, int frame) =>
        BitmapOf(slot) is var id and >= 0 && sizes().FrameSize(id, frame) is { } size ? ((byte)size.Width, (byte)size.Height) : ((byte)0xFF, (byte)0xFF);

    /// <summary>
    /// Loads the actor's bitmap (the next one when <paramref name="actorFlag4"/> is set) into a slot; with <paramref name="noAnimation"/>
    /// (the original's reset argument) the frame, the animation state and the tick restart; then the frame's size is written.
    /// </summary>
    // orig: sub_30AFF exe 0x25EFF; an actor above 320 is ignored (the original's test lets 320 through to read past its table)
    public void Prepare(int actor, bool noAnimation, int actorFlag4)
    {
        if ((ushort)actor > ActorTable.Capacity)
        {
            return;
        }
        var id = (ushort)(actors.BitmapId(actor) + (actorFlag4 != 0 ? AlternateOffset : 0));
        var slot = Slot(id);
        actors.SetBitmapSlot(actor, (short)slot);
        if (slot == -1)
        {
            return;
        }
        if (noAnimation)
        {
            actors.SetBitmapFrame(actor, 0);
            actors.SetAnimationState(actor, 0);
            actors.SetAnimationTick(actor, clock());
        }
        var (width, height) = FrameBytes(slot, actors.BitmapFrame(actor));
        actors.SetBitmapSize(actor, width, height);
    }

    /// <summary>
    /// The slot that holds a bitmap, loading it when no slot does: a slot that holds it is shared, otherwise it takes the first free one.
    /// -1 when the animation resources are off, for no bitmap (the word FFFF), a bitmap that does not exist or is over 60,000 bytes, or when all 300
    /// slots are taken.
    /// </summary>
    // orig: sub_30BA6 exe 0x25FA6 (named symbolic assembly), the BMP form (the flag word 0; the WALL form is the wall art's)
    // C: the gate DS:1F82 is tested first, then the bitmap FFFF, then the slots already used (DS:1F84 of them) are searched for the id; a
    // new slot is refused at 300 (0x12C) before the resource is asked for; its size is a signed dword, refused above 0xEA60
    // DIVERGENCE: the bitmap cache's memory (the heap block, the read, the eviction and the per-slot flags) is the host's; the slot count
    // DS:1F84 is not reset between regions (sub_2E28E), so slots stay taken until the world is made again
    private int Slot(int bitmap, bool wall = false)
    {
        if (!(resourcesEnabled?.Invoke() ?? true) || bitmap == NoBitmapWord)
        {
            return -1;
        }
        var existing = Array.IndexOf(_bitmap, bitmap);
        if (existing >= 0)
        {
            return existing;
        }
        var free = Array.IndexOf(_bitmap, NoResource);
        if (free < 0)
        {
            free = UnusedSlot(ModeSource?.Invoke() == GameplayMode.Fixed);
        }
        if (free < 0)
        {
            return -1;
        }
        if (wall ? sizes().WallSize(bitmap) is not { } size || size > LargestResource
            : sizes().FrameCount(bitmap) is null || sizes().ResourceSize(bitmap) > LargestResource)
        {
            return -1;
        }
        _bitmap[free] = bitmap;
        _wall[free] = wall;
        return free;
    }

    /// <summary>When every slot is taken: a slot to give up, or -1.</summary>
    // C: the full cache's step of Slot
    // BUG: the 300 slots are given back only when a region is entered, so once a visit has used them all no new picture is drawn
    internal int UnusedSlot(bool fixedMode)
    {
        // FIX(picture-cache-300): a full cache gives up the first slot that no actor's sprite holds and that is not the region's wall art
        if (!fixedMode)
        {
            return -1;
        }
        var held = new bool[Slots];
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            if (actors.BitmapSlot(actor) is var slot and >= 0 and < Slots)
            {
                held[slot] = true;
            }
        }
        for (var slot = 0; slot < Slots; slot++)
        {
            if (!held[slot] && !_wall[slot])
            {
                _bitmap[slot] = NoResource;
                return slot;
            }
        }
        return -1;
    }

    /// <summary>Gives every slot up (the scene's bitmaps are forgotten).</summary>
    // orig: sub_2E28E exe 0x2368E: each slot's id word becomes -1 and the used count DS:1F84 0
    public void Clear()
    {
        Array.Fill(_bitmap, NoResource);
        Array.Clear(_wall);
    }

    /// <summary>
    /// Loads the region's wall art into the first slots: the WALL resources 100 * region and on, until one is missing (at most 31).
    /// </summary>
    // orig: region wall loader sub_2F243 exe 0x24643 (matched): sub_30BA6(100 * region + i, 1) for i below 0x1F, stopping at the first -1;
    // the slots it takes are the cache's first when the scene's bitmaps were just forgotten, which is how the original's actors' slot numbers start after them
    // DIVERGENCE: the walls' pixels, widths and heights (DS:3A0A8 / the per-wall arrays) are the renderer's, not modelled here
    public void LoadRegionWalls(int region)
    {
        const int WallsPerRegion = 0x1F;
        const int IdsPerRegion = 100;
        for (var i = 0; i < WallsPerRegion; i++)
        {
            if (Slot((short)(region * IdsPerRegion + i), wall: true) == -1)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Loads the bitmap of every visible object in record order, before the scene's first draw: a built object's own bitmap id, a template's
    /// from its object definition. A template whose definition cannot be read ends the pass.
    /// </summary>
    /// <param name="templateBitmap">the bitmap id word of an object definition (OJFF +12), or null when it cannot be read</param>
    // orig: sub_315E0 exe 0x269E0: for each of the DS:1F72 visible records with the in-use flag (8): an owner below 0 gives sub_31735(-owner)
    // (the definition's word +12, -1 ends the loop), any other the actor's +24 (no alternate-bitmap offset); then sub_30BA6(id, 0), its result ignored
    public void LoadVisible(VisibleObjects visible, Func<int, int?> templateBitmap)
    {
        ArgumentNullException.ThrowIfNull(visible);
        ArgumentNullException.ThrowIfNull(templateBitmap);
        for (var index = 0; index < visible.Count; index++)
        {
            var record = visible.Get(index);
            if ((record.Flags & VisibleObjects.InUse) == 0)
            {
                continue;
            }
            int id;
            if (record.Owner < 0)
            {
                if (templateBitmap(-record.Owner) is not { } word || (short)word == -1)
                {
                    return;
                }
                id = word;
            }
            else
            {
                id = actors.BitmapId(record.Owner);
            }
            Slot(id);
        }
    }
}
