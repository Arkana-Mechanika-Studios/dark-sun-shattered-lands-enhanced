using DarkSun.Content.Gff;
using DarkSun.Content.Items;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;

namespace DarkSun.Persistence;

/// <summary>
/// The object store of a saved game: the handle catalog (bank 0 block 3: 524 handles of three bytes), the item,
/// combatant and character pools (blocks 7, 5 and 6), and the name and item-template pools the game loads from
/// GPLDATA.GFF (NAME/1, IT1R/1), with the object layout of GPLX/1.
/// </summary>
// orig: the catalog 3972:0C36 and the pool pointers DS:53E1; save blocks 3, 5, 6, 7
// C: the catalog's source block is block 3 by its size (1,572 bytes: 524 x 3); a static check of the block table (entry 3's initial pointer 3972:0C36) would confirm it
public static class SavedObjects
{
    public const int Catalog = 3;
    public const int Combatants = 5;
    public const int Characters = 6;
    public const int Items = 7;

    public static ObjectStore Read(SaveBank bank, GffArchive gplData)
    {
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(gplData);
        byte[] Block(int number) => bank.Blocks.TryGetValue(number, out var b) ? (byte[])b.Clone()
            : throw new InvalidDataException($"The save has no block {number}.");
        return new ObjectStore(new ScriptLibrary(gplData).ReadObjectLayout(), Block(Catalog),
        [
            Block(Items),
            Block(Combatants),
            gplData.ReadChunk(ItemTable.NameType, ItemTable.NameId),
            Block(Characters),
            gplData.ReadChunk(ItemTable.TableType, ItemTable.TableId),
        ]);
    }

    /// <summary>The bank with the catalog and the saved pools taken from the store.</summary>
    public static SaveBank Write(ObjectStore store, SaveBank bank)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(bank);
        return new SaveBank(bank.Number, new Dictionary<int, byte[]>(bank.Blocks)
        {
            [Catalog] = store.Catalog.ToArray(),
            [Items] = (byte[])store.Pool(ObjectKind.Item)!.Clone(),
            [Combatants] = (byte[])store.Pool(ObjectKind.Combatant)!.Clone(),
            [Characters] = (byte[])store.Pool(ObjectKind.Character)!.Clone(),
        });
    }
}
