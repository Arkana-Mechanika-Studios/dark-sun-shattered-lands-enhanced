namespace DarkSun.Core.World.Regions;

/// <summary>One colour cycle of a region's palette animation: the palette entries that rotate and how fast.</summary>
/// <param name="Start">the first palette entry of the cycle</param>
/// <param name="Count">how many entries rotate; 0 stops the cycle</param>
/// <param name="Speed">the speed byte as stored (the region setup passes a tenth of it to the colour-cycle service)</param>
// orig: three bytes of the block at DS:653A93 (sub_6BE8E reads bytes 0..2 for cycle 4 and 3..5 for cycle 5)
public readonly record struct ColourCycle(byte Start, byte Count, byte Speed);

/// <summary>The colour-cycle service the region setup starts and stops its two cycles on (slots 4 and 5 of the table the colour-cycle tick runs).</summary>
// orig: vga_start_cycle sub_33307 and vga_stop_cycle sub_3333F (seg_22f8); the implementation is the presentation's PaletteCycles
public interface IColourCycleService
{
    /// <summary>Defines and starts a cycle.</summary>
    /// <param name="slot">the slot of the service's table</param>
    /// <param name="first">the first palette entry</param>
    /// <param name="count">how many entries rotate</param>
    /// <param name="rate">the ticks between two steps</param>
    void Start(int slot, byte first, byte count, ushort rate);

    /// <summary>Stops a cycle and forgets its definition.</summary>
    void Stop(int slot);
}

/// <summary>A host with no screen: the cycles start nowhere.</summary>
public sealed class NullColourCycleService : IColourCycleService
{
    public static NullColourCycleService Instance { get; } = new();

    public void Start(int slot, byte first, byte count, ushort rate)
    {
    }

    public void Stop(int slot)
    {
    }
}

/// <summary>
/// The data of the region now loaded: the region's RDAT resource, kept in a 49-byte block. The first six bytes describe the two cycles the scene starts
/// (water and fire); byte 0x2F is the region's arrival music slot (<see cref="MusicSlot"/>); the bytes between hold the combat music table (CombatMusicTable).
/// </summary>
// orig: the block mechanic_item_653a93 (0x31 bytes) filled by sub_6C5C1 exe 0x62A71 matched. The matched C names it by its resource-read use; the IDA listing of the same function
// (push offset byte_4956D, the memset of 0x31 bytes, 0x6C5F5) shows it is the cells 3931:025D..028D: 3931:0263 (the combat music ids), 0277 (tracks), 028B (default) and 028C (the
// region music) all lie inside it, which is why no instruction of the executable writes them.
public sealed class RegionColourCycles
{
    /// <summary>The size of the block the original reads the resource into.</summary>
    public const int BlockSize = 0x31;

    /// <summary>The block's bytes.</summary>
    public byte[] Block { get; } = new byte[BlockSize];

    /// <summary>
    /// Reads a region's RDAT resource into the block, or clears the block when the region has none.
    /// </summary>
    /// <param name="resource">the RDAT chunk of the region, or null when the resource is missing</param>
    // orig: sub_6C5C1(region) exe 0x62A71 matched: vm_resource_read('RDAT', region, block), and on failure _memset(block, 0, 0x31); the caller reads the chunk (GffArchive.ReadChunk)
    // C: a chunk shorter than the block leaves the rest of the block as it was (the read only fills what the resource holds)
    // DIVERGENCE: a chunk longer than the block is cut at 49 bytes where the original's read overruns the block into the cells after it; the resource lookup over the open
    // archives is the caller's (replaced.csv: sub_6C31A / vm_resource_read).
    // UNVERIFIED: no original case; ported from the matched C. UNCERTAIN: the C passes the read the address of a local pointer to the block; it is read as "read into the block".
    public void Read(byte[]? resource)
    {
        if (resource is null)
        {
            Array.Clear(Block);
            return;
        }
        resource.AsSpan(0, Math.Min(resource.Length, BlockSize)).CopyTo(Block);
    }

    /// <summary>The offset of the region's music slot in the block (3931:028C - 3931:025D).</summary>
    public const int MusicSlotAt = 0x2F;

    /// <summary>The music slot the region setup starts as the arrival music.</summary>
    // orig: byte 3931:028C, read by sub_6BE8E (sub_45F75(0x1388, slot)) and sub_87674 (the options toggle's restart)
    public byte MusicSlot => Block[MusicSlotAt];

    /// <summary>The cycle a region setup starts or stops: 0 is the first (cycle 4 of the colour-cycle service), 1 the second (cycle 5).</summary>
    // orig: sub_6BE8E exe 0x6233E: vga_start_cycle(4, b[0], b[1], b[2] / 10) when b[1] > 0, else vga_stop_cycle(4); bytes 3..5 for cycle 5
    public ColourCycle Cycle(int index) => new(Block[index * 3], Block[index * 3 + 1], Block[index * 3 + 2]);
}
