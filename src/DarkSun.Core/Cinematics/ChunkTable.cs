namespace DarkSun.Core.Cinematics;

/// <summary>
/// The movie's table of registered stream segments: for each of up to 256 entries the size in bytes of its bitmap container and the number of frames in it.
/// </summary>
// orig: the far array DS:9D3C (256 four-byte entries, allocated by the initialiser sub_98D33): the word at +0 is the size and the word at +2 the frame
// count, as the script's register-stream operation stores them (the script interpreter sub_98640); tests: CinematicsTests
public sealed class ChunkTable
{
    /// <summary>The entries the original allocates.</summary>
    public const int Entries = 256;

    // DIVERGENCE: one entry more than the original's block: the register operation accepts index 256 and the player's chunk counter can run past the
    // last registered entry, so the original reads (and may write) the heap beyond the block; here that cell exists and starts at zero like the
    // calloc'd ones, and an index beyond it reads zero and ignores writes.
    private readonly ushort[] _sizes = new ushort[Entries + 1];
    private readonly ushort[] _frames = new ushort[Entries + 1];

    /// <summary>The size in bytes of an entry's bitmap container (zero for an index outside the table).</summary>
    public ushort Size(int index) => (uint)index < _sizes.Length ? _sizes[index] : (ushort)0;

    /// <summary>The number of frames of an entry (zero for an index outside the table).</summary>
    public ushort Frames(int index) => (uint)index < _frames.Length ? _frames[index] : (ushort)0;

    /// <summary>Registers an entry (an index outside the table is ignored).</summary>
    public void Set(int index, ushort size, ushort frames)
    {
        if ((uint)index < _sizes.Length)
        {
            _sizes[index] = size;
            _frames[index] = frames;
        }
    }
}
