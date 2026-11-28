using System.Buffers.Binary;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>The table of effect kind names and icons, read from the player's DSUN.EXE.</summary>
// orig: the six-byte records of 3F8D:FFFA + 6 * kind, so kind 1 is the first record at 3F8D:0000 (exe 0x44CD0); the table is 0x4A records (444 bytes, the bound of
// EffectListOperations.MaxKinds), the last one empty. Each record is the near offset of the name text in the data segment, the segment word (the data segment) and the ICON chunk id
public static class EffectKindTable
{
    private const int TableAt = 281808;
    private const int RecordSize = 6;
    private const int IconAt = 4;

    /// <summary>The entries of the table, the entry of kind k at index k - 1 (<see cref="EffectScreen.Kinds"/>); the names are the game's own text, read here and never copied.</summary>
    /// <param name="exe">the whole DSUN.EXE</param>
    public static EffectKindEntry[] FromExecutable(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        var end = TableAt + EffectListOperations.MaxKinds * RecordSize;
        if (exe.Length < end)
        {
            throw new InvalidDataException("The executable is too short for the effect kind table.");
        }
        var data = PartsData.FromExecutable(exe);
        var kinds = new EffectKindEntry[EffectListOperations.MaxKinds];
        for (var i = 0; i < kinds.Length; i++)
        {
            var record = exe.AsSpan(TableAt + i * RecordSize, RecordSize);
            var name = BinaryPrimitives.ReadUInt16LittleEndian(record);
            // C: a record of zeros (the last one) has no name text
            kinds[i] = new EffectKindEntry(name == 0 ? null : data.Text(name), BinaryPrimitives.ReadUInt16LittleEndian(record[IconAt..]));
        }
        return kinds;
    }
}
