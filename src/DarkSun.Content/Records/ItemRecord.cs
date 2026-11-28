using System.Buffers.Binary;
using DarkSun.Core.Items;

namespace DarkSun.Content.Records;

/// <summary>
/// The 21-byte item record (the project's catalogue of names DsItem21): an <see cref="ItemStack"/>, the transient icon word the
/// game clears on restore, and the last byte, the item's enchantment bonus (<c>CombatRecords.ItemEnchant</c>, which the attack and the sheet add).
/// </summary>
// orig: the item pool DS:165D (SAVE/7, 400 records), stride 21 and item index +10 at exe 0x1D5FE; +12 cleared on restore by
// save_restore_bank sub_7234E exe 0x68DDE; tests: CharacterSaveTests
// UNCERTAIN: only the item index and the transient icon are confirmed from the original's code; the other fields are named from how saved data and the game's screens use them, not from code that reads them.
public sealed record ItemRecord(ItemStack Item, short TransientIcon, byte Enchantment)
{
    /// <summary>The enchantment byte under its old name; the persistence recorder (oracle/persistence) reads it, and the recordings keep the key "unknown14".</summary>
    public byte Unknown14 => Enchantment;

    public const int Size = 21;

    public static ItemRecord Read(ReadOnlySpan<byte> b)
    {
        if (b.Length != Size)
        {
            throw new InvalidDataException($"An item record has {Size} bytes, not {b.Length}.");
        }
        var item = new ItemStack
        {
            Id = BinaryPrimitives.ReadInt16LittleEndian(b),
            Quantity = BinaryPrimitives.ReadUInt16LittleEndian(b[2..]),
            Next = BinaryPrimitives.ReadInt16LittleEndian(b[4..]),
            Value = BinaryPrimitives.ReadUInt16LittleEndian(b[6..]),
            Pack = BinaryPrimitives.ReadInt16LittleEndian(b[8..]),
            ItemIndex = BinaryPrimitives.ReadInt16LittleEndian(b[10..]),
            Charges = BinaryPrimitives.ReadUInt16LittleEndian(b[14..]),
            Special = b[16],
            Slot = b[17],
            NameIndex = b[18],
            Bonus = (sbyte)b[19],
        };
        return new ItemRecord(item, BinaryPrimitives.ReadInt16LittleEndian(b[12..]), b[20]);
    }

    public byte[] ToBytes()
    {
        var i = Item;
        var b = new byte[Size];
        BinaryPrimitives.WriteInt16LittleEndian(b, i.Id);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), i.Quantity);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(4), i.Next);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(6), i.Value);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(8), i.Pack);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(10), i.ItemIndex);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(12), TransientIcon);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(14), i.Charges);
        b[16] = i.Special;
        b[17] = i.Slot;
        b[18] = i.NameIndex;
        b[19] = (byte)i.Bonus;
        b[20] = Enchantment;
        return b;
    }
}
