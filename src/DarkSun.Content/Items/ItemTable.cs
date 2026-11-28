using System.Buffers.Binary;
using System.Text;
using DarkSun.Content.Gff;
using DarkSun.Core.Items;

namespace DarkSun.Content.Items;

/// <summary>One IT1R row: an <see cref="ItemDefinition"/> and the bytes the engine never reads (+1, +6, +7, +19).</summary>
public sealed record ItemTableRow(ItemDefinition Definition, byte Unused1, byte Unused6, byte Unused7, byte Unused19)
{
    public const int Size = 20;

    public static ItemTableRow Read(ReadOnlySpan<byte> b)
    {
        if (b.Length != Size)
        {
            throw new InvalidDataException($"An item table row has {Size} bytes, not {b.Length}.");
        }
        var d = new ItemDefinition
        {
            EquipClass = b[0],
            DamageType = BinaryPrimitives.ReadUInt16LittleEndian(b[2..]),
            Weight = BinaryPrimitives.ReadUInt16LittleEndian(b[4..]),
            Material = b[8],
            Slot = b[9],
            Range = b[10],
            Attacks = b[11],
            DieSides = b[12],
            DiceCount = b[13],
            Bonus = (sbyte)b[14],
            Flags = b[15],
            LegalClasses = BinaryPrimitives.ReadUInt16LittleEndian(b[16..]),
            BaseArmorClass = (sbyte)b[18],
        };
        return new ItemTableRow(d, b[1], b[6], b[7], b[19]);
    }

    public byte[] ToBytes()
    {
        var d = Definition;
        var b = new byte[Size];
        b[0] = (byte)d.EquipClass;
        b[1] = Unused1;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), d.DamageType);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), d.Weight);
        (b[6], b[7]) = (Unused6, Unused7);
        (b[8], b[9], b[10], b[11], b[12], b[13]) = (d.Material, d.Slot, d.Range, d.Attacks, d.DieSides, d.DiceCount);
        b[14] = (byte)d.Bonus;
        b[15] = d.Flags;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(16), d.LegalClasses);
        b[18] = (byte)d.BaseArmorClass;
        b[19] = Unused19;
        return b;
    }
}

/// <summary>
/// The item base-stat table (GPLDATA.GFF IT1R/1, 20-byte rows) and the item names (GPLDATA.GFF NAME/1, 25-byte
/// zero-padded names). An item instance's ItemIndex selects a row, its NameIndex a name.
/// </summary>
// orig: both loaded by sub_60CF5 exe 0x565F5 matched (IT1R at exe 0x56603, NAME at exe 0x56661); tests: ItemTableTests
// UNCERTAIN: the equip-class field is read as its low byte (+1 is always 0); +0 may be a word.
public static class ItemTable
{
    public static readonly GffTag TableType = GffTag.Parse("IT1R");
    public static readonly GffTag NameType = GffTag.Parse("NAME");
    public const int TableId = 1;
    public const int NameId = 1;
    public const int NameLength = 25;

    public static IReadOnlyList<ItemTableRow> ReadRows(ReadOnlySpan<byte> table)
    {
        if (table.Length % ItemTableRow.Size != 0)
        {
            throw new InvalidDataException($"The item table is not a whole number of {ItemTableRow.Size}-byte rows.");
        }
        var rows = new ItemTableRow[table.Length / ItemTableRow.Size];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = ItemTableRow.Read(table.Slice(i * ItemTableRow.Size, ItemTableRow.Size));
        }
        return rows;
    }

    public static IReadOnlyList<string> ReadNames(ReadOnlySpan<byte> names)
    {
        if (names.Length % NameLength != 0)
        {
            throw new InvalidDataException($"The name pool is not a whole number of {NameLength}-byte names.");
        }
        var list = new string[names.Length / NameLength];
        for (var i = 0; i < list.Length; i++)
        {
            var name = names.Slice(i * NameLength, NameLength);
            var end = name.IndexOf((byte)0);
            list[i] = Encoding.Latin1.GetString(end < 0 ? name : name[..end]);
        }
        return list;
    }
}
