namespace DarkSun.Content.Gff;

/// <summary>
/// Builds a new archive: the 28-byte header, the payloads in the order added, then the directory (type list at 8,
/// empty free list). Types are listed in order of first appearance, as in the installed files, unless an order is
/// given (archives the game writes keep the type order of their history).
/// </summary>
public sealed class GffBuilder
{
    /// <summary>Version 3, as in every installed archive.</summary>
    public const uint Version = 0x0003_0000;

    private readonly List<(GffTag Type, int Id, byte[] Bytes)> _chunks = [];

    public GffBuilder Add(GffTag type, int id, ReadOnlySpan<byte> bytes)
    {
        if (_chunks.Exists(c => c.Type == type && c.Id == id))
        {
            throw new ArgumentException($"Chunk {type}/{id} added twice.", nameof(id));
        }
        _chunks.Add((type, id, bytes.ToArray()));
        return this;
    }

    /// <param name="flags">header word at +20 (role not established; 0 in most installed files)</param>
    /// <param name="extra">header word at +24 (role not established; 1 or 3 in installed files)</param>
    /// <param name="typeOrder">the directory's type order; types it leaves out follow in order of first appearance</param>
    public GffArchive Build(uint flags = 0, uint extra = 1, IReadOnlyList<GffTag>? typeOrder = null)
    {
        var payload = _chunks.Sum(c => (long)c.Bytes.Length);
        var offset = (uint)GffHeader.Size;
        var entries = new Dictionary<GffTag, List<GffEntry>>();
        var order = new List<GffTag>();
        foreach (var (type, id, bytes) in _chunks)
        {
            if (!entries.TryGetValue(type, out var list))
            {
                entries[type] = list = [];
                order.Add(type);
            }
            list.Add(new GffEntry(id, offset, (uint)bytes.Length));
            offset += (uint)bytes.Length;
        }
        if (typeOrder is not null)
        {
            order = [.. typeOrder.Where(order.Contains), .. order.Where(t => !typeOrder.Contains(t))];
        }
        var directory = GffDirectory.Create(order.Select(t => (GffType)new OrdinaryGffType(t, entries[t])).ToList()).Encode();
        var file = new byte[GffHeader.Size + payload + directory.Length];
        var span = file.AsSpan();
        new GffHeader(GffHeader.ArchiveMagic, Version, GffHeader.Size, offset, (uint)directory.Length, flags, extra).Write(span);
        var at = GffHeader.Size;
        foreach (var (_, _, bytes) in _chunks)
        {
            bytes.CopyTo(span[at..]);
            at += bytes.Length;
        }
        directory.CopyTo(span[at..]);
        return GffArchive.Parse(file);
    }
}
