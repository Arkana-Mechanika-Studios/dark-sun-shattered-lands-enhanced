namespace DarkSun.Core.World;

/// <summary>
/// The table that gives a creature template its combat track: template ids in words, the track of each in the byte at the same
/// place of the next array, and a default track after them.
/// </summary>
// orig: the cells 3931:0263 (ids), 3931:0277 (tracks, two bytes apart) and 3931:028B (the default) read by sub_6CA7A exe 0x62F2A. They lie inside the region's RDAT block
// (3931:025D, 0x31 bytes, read by sub_6C5C1), so every region's resource fills them: RegionTransition copies the block's bytes from 6 on into Cells
// UNCERTAIN: the executable's image holds zeros there; until a region's block is read no template matches and the default track is 0, which the driver refuses
public sealed class CombatMusicTable
{
    public const int Entries = 14;

    /// <summary>Where the cells begin in the region's RDAT block (3931:0263 - 3931:025D).</summary>
    public const int BlockOffset = 6;
    private const int TracksAt = 0x14;
    private const int DefaultAt = 0x28;
    private const int Length = 0x40;

    /// <summary>The bytes from 3931:0263: <see cref="Length"/> of them, zero beyond what a host sets.</summary>
    public byte[] Cells { get; } = new byte[Length];

    /// <summary>
    /// The track for a template id: the scan stops at the first id that is 0 or equal, over 14 words (the last four lie in the
    /// track bytes); an equal nonzero id gives its track byte, anything else the default.
    /// </summary>
    // C: the scan runs through 14 words although the table is 10 long; the track read is the byte of word position 2 * index
    public byte TrackFor(short template)
    {
        var index = 0;
        while (index < Entries && Word(index) != 0 && Word(index) != template)
        {
            index++;
        }
        return index >= Entries || Word(index) == 0 ? Cells[DefaultAt] : Cells[TracksAt + 2 * index];
    }

    private short Word(int index) => (short)(Cells[2 * index] | Cells[2 * index + 1] << 8);
}
