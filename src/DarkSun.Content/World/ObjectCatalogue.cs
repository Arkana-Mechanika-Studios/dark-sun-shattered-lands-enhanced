using DarkSun.Content.Gff;
using DarkSun.Content.Records;

namespace DarkSun.Content.World;

/// <summary>
/// The game's object database (SEGOBJEX.GFF RDFF chunks): creatures (a combat and a character record, with their
/// items) and items or scenery (an item record and marker blocks), by object id. GPL NAME(-N) operands, ETAB
/// placements and item instances name these ids (negated).
/// </summary>
// orig: RDFF read by sub_7BF4B exe 0x7359B, sub_2F087 exe 0x24487 and others; tests: ItemTableTests
public static class ObjectCatalogue
{
    public static readonly GffTag ObjectType = GffTag.Parse("RDFF");

    public static IReadOnlyDictionary<int, RdffObject> Read(GffArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        return archive.Chunks(ObjectType).ToDictionary(c => c.Id, c => RdffObject.Read(c.Id, archive.Read(c)));
    }
}
