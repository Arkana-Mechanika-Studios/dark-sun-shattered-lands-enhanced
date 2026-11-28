using DarkSun.Content.Gff;
using DarkSun.Content.Items;
using DarkSun.Content.World;

namespace DarkSun.Content.Tests;

public sealed class ItemTableTests
{
    [Fact]
    public void RowsReadTheirFieldsAndKeepTheUnreadBytes()
    {
        byte[] b = [0x01, 0, 0x10, 0, 30, 0, 0xAA, 0xBB, 2, 5, 1, 1, 8, 1, 0xFF, 0x40, 0x34, 0x12, 0xFE, 0xCC];
        var row = ItemTableRow.Read(b);
        Assert.Equal((1, 0x10, 30), (row.Definition.EquipClass, row.Definition.DamageType, row.Definition.Weight));
        Assert.Equal((8, 1, (sbyte)-1, 0x40, 0x1234, (sbyte)-2),
            (row.Definition.DieSides, row.Definition.DiceCount, row.Definition.Bonus, row.Definition.Flags,
             row.Definition.LegalClasses, row.Definition.BaseArmorClass));
        Assert.Equal(b, row.ToBytes());
    }

    [Fact]
    public void NamesAreZeroPadded()
    {
        var pool = new byte[2 * ItemTable.NameLength];
        "Bone Dagger"u8.ToArray().CopyTo(pool, 0);
        "Chatkcha"u8.ToArray().CopyTo(pool, ItemTable.NameLength);
        Assert.Equal(["Bone Dagger", "Chatkcha"], ItemTable.ReadNames(pool));
    }

    /// <summary>
    /// The player's object database and item tables (only read): every object comes back byte for byte from its typed
    /// records, every table row comes back, and every item instance names an existing row (or none) and an existing name.
    /// </summary>
    [Fact]
    public void TheInstalledObjectsAndItemsRead()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var objectArchive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF")));
        var objects = ObjectCatalogue.Read(objectArchive);
        Assert.NotEmpty(objects);
        foreach (var o in objects.Values)
        {
            Assert.Equal(objectArchive.ReadChunk(ObjectCatalogue.ObjectType, o.Id), o.ToChunk());
        }
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var table = gpl.ReadChunk(ItemTable.TableType, ItemTable.TableId)!;
        var rows = ItemTable.ReadRows(table);
        Assert.Equal(table, rows.SelectMany(r => r.ToBytes()).ToArray());
        var names = ItemTable.ReadNames(gpl.ReadChunk(ItemTable.NameType, ItemTable.NameId)!);
        foreach (var item in objects.Values.SelectMany(o => o.Items).Select(i => i.Item))
        {
            Assert.True(item.ItemIndex == Core.Items.ItemStack.NoDefinition || item.ItemIndex < rows.Count);
            Assert.InRange(item.NameIndex, 0, names.Count - 1);
        }
        Assert.Contains(objects.Values, o => o.Combatant is not null && o.Character is not null);   // creatures
    }
}
