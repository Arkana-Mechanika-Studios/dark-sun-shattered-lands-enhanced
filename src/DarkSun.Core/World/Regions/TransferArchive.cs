namespace DarkSun.Core.World.Regions;

/// <summary>
/// The chunks a region change leaves in the working archive for the party and for single actors that cross regions: each actor's 32-byte record
/// (tag 3), its object graph (a tag made from the destination region), and the count of the transfers waiting in a region (RGTP).
/// </summary>
// orig: gff_write_chunk / vm_resource_read on DARKRUN.GFF by sub_7287E exe 0x6930E, sub_72C33 exe 0x696C3 and sub_72D40 exe 0x697D0; the graph's tag
// is sub_71F94 exe 0x68A24 (region, n)
// DIVERGENCE: the chunks are held in memory and written into a saved game by the save disk (SaveMenuDisk) and read back by GameSetup.Load
public sealed class TransferArchive
{
    private readonly Dictionary<(string Tag, int Region, int Id), byte[]> _chunks = [];

    public const string Actor = "ACTR";
    public const string Graph = "GRPH";
    public const string Waiting = "RGTP";

    public void Put(string tag, int region, int id, byte[] bytes) => _chunks[(tag, tag == Graph || tag == Waiting ? region : 0, id)] = (byte[])bytes.Clone();

    public byte[]? Get(string tag, int region, int id) => (byte[]?)_chunks.GetValueOrDefault((tag, tag == Graph || tag == Waiting ? region : 0, id))?.Clone();

    /// <summary>Forgets every chunk (a loaded game's working archive holds only its own).</summary>
    public void Clear() => _chunks.Clear();

    public void Delete(string tag, int region, int id) => _chunks.Remove((tag, tag == Graph || tag == Waiting ? region : 0, id));

    /// <summary>The GFF type tag a chunk is written under: an actor record under the tag 3, a graph under "RG" and the destination region's two hexadecimal digits.</summary>
    // orig: sub_71F94 exe 0x68A24 (region, n): itoa(region, 16) upper-cased and padded to two digits, behind the two characters of a pair of the table DS:13D2 (the saved
    // game of the regional replay holds "RG05" for the four graphs of region 5); the actor records are written under the tag value 3 (the same save)
    // C: the DS:13D2 pairs are RD, OJ, RG and OT for n = 0..3; the graphs (n = 2) are "RG" (the replay's four chunks have ids 1 to 4 under "RG05")
    public static uint TagValue(string tag, int region) =>
        tag == Actor ? 3u : (uint)('R' | 'G' << 8 | HexDigit(region >> 4 & 0xF) << 16 | HexDigit(region & 0xF) << 24);

    private static int HexDigit(int value) => value < 10 ? '0' + value : 'A' + value - 10;

    /// <summary>The chunks a saved game carries: actor records and graphs (the waiting counts are not written: no original save shows them).</summary>
    public IEnumerable<(uint Tag, int Id, byte[] Bytes)> Saved() =>
        _chunks.Where(c => c.Key.Tag is Actor or Graph).Select(c => (TagValue(c.Key.Tag, c.Key.Region), c.Key.Id, c.Value));

    /// <summary>Takes a chunk of a loaded game back, when its tag is one of the transfer tags.</summary>
    public bool Restore(uint tag, int id, byte[] bytes)
    {
        if (tag == 3)
        {
            Put(Actor, 0, id, bytes);
            return true;
        }
        if ((tag & 0xFFFF) == ('R' | 'G' << 8) && Hex(tag >> 16 & 0xFF) is { } high && Hex(tag >> 24) is { } low)
        {
            Put(Graph, high << 4 | low, id, bytes);
            return true;
        }
        return false;
    }

    private static int? Hex(uint c) => c is >= '0' and <= '9' ? (int)c - '0' : c is >= 'A' and <= 'F' ? (int)c - 'A' + 10 : null;
}
