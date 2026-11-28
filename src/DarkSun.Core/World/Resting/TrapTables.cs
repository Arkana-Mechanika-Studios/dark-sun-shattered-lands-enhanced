namespace DarkSun.Core.World.Resting;

/// <summary>
/// The skill tables and equipment lists of the skill check, read out of the player's own DSUN.EXE (nothing is embedded here): the signed-byte
/// tables at 3FAA:0000 and the lists of overlay data 3FB6:0000 and 3FB7:0000. The lists are one linear image from 3FB6:0000, and the check's two
/// scratch words (3FB7:000A, 3FB7:000E) are written into it as the original writes them.
/// </summary>
// orig: 3FAA:0000 = exe file offset 282272, 3FB6:0000 = 282464, 3FB7:0000 = 282480 (the unpublished C reconstruction's symbol tables _sym_data_3FAA_0000, _mechanic_item_a9c8bb,
// _mechanic_item_f116ea, _mechanic_item_6e5b55, _mechanic_item_c03b9c)
public sealed class SkillTables
{
    private const int TablesAt = 282272;
    private const int TablesLength = 0x100;
    private const int ListsAt = 282464;
    private const int ListsLength = 0x100;

    /// <summary>Offset of 3FB6:0000 in the list image (the list of sub_8802F).</summary>
    public const int ListA = 0;

    /// <summary>Offset of 3FB7:0000 (the list of sub_8804A).</summary>
    public const int ListB = 16;

    /// <summary>Offset of the scratch word 3FB7:000A.</summary>
    public const int ScratchId = 16 + 10;

    /// <summary>Offset of the scratch word 3FB7:000E.</summary>
    public const int ScratchSlot = 16 + 14;

    private readonly byte[] _tables;
    private readonly byte[] _lists;

    /// <summary>Tables from slices already read: the image from 3FAA:0000 and from 3FB6:0000.</summary>
    public SkillTables(byte[] tables, byte[] lists) => (_tables, _lists) = (tables, lists);

    /// <summary>Reads the tables out of an executable image (the whole DSUN.EXE).</summary>
    public static SkillTables FromExecutable(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        byte[] Slice(int at, int length) => at < exe.Length ? exe.AsSpan(at, Math.Min(length, exe.Length - at)).ToArray()
            : throw new InvalidDataException("The executable is too short for the skill tables.");
        return new SkillTables(Slice(TablesAt, TablesLength), Slice(ListsAt, ListsLength));
    }

    /// <summary>A signed byte of the tables at 3FAA:0000 (0 past the slice).</summary>
    public int Signed(int offset) => (uint)offset < _tables.Length ? (sbyte)_tables[offset] : 0;

    /// <summary>A word of the list image (0 past the slice).</summary>
    public short Word(int offset) => (uint)offset + 1 < _lists.Length ? (short)(_lists[offset] | _lists[offset + 1] << 8) : (short)0;

    /// <summary>Writes a word of the list image.</summary>
    public void SetWord(int offset, int value)
    {
        if ((uint)offset + 1 < _lists.Length)
        {
            (_lists[offset], _lists[offset + 1]) = ((byte)value, (byte)(value >> 8));
        }
    }
}
