using System.Buffers.Binary;
using System.Text;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The executable's data the interface routines of overlays 158, 175, 176 and 200 read: the texts and formats of the data segment, the words of its tables
/// and the table of the six materials an item can be made of.
/// </summary>
// orig: DS (paragraph 4356: file offset 297312 + the offset); the materials are the far pointers at 3B68:0000 (file 264832), six of them (the class nibble
// of an item template's byte +8, below 6)
// DUPLICATE: InventoryTables.Text reads the same texts; that class lies where this work may not edit
public sealed class PartsData
{
    private const int DataSegment = 297312;
    private const int MaterialTable = 264832;
    private const int Materials = 6;

    private readonly byte[] _exe;

    private PartsData(byte[] exe) => _exe = exe;

    /// <summary>Reads the data from the player's DSUN.EXE.</summary>
    public static PartsData FromExecutable(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        return new PartsData(exe);
    }

    /// <summary>The zero-terminated text at a data-segment offset.</summary>
    public string Text(int offset)
    {
        var start = DataSegment + offset;
        var end = Array.IndexOf(_exe, (byte)0, start);
        return Encoding.Latin1.GetString(_exe, start, end - start);
    }

    /// <summary>The 16-bit word at a data-segment offset.</summary>
    public ushort Word(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(_exe.AsSpan(DataSegment + offset));

    /// <summary>The name of the material a class nibble stands for (0..5), or null for any other value.</summary>
    // orig: the far pointer at 3B68:0000 + 4 * class: its offset word points into the data segment
    public string? Material(int materialClass)
    {
        if ((uint)materialClass >= Materials)
        {
            return null;
        }
        return Text(BinaryPrimitives.ReadUInt16LittleEndian(_exe.AsSpan(MaterialTable + materialClass * 4)));
    }

    /// <summary>The texts of a table of far pointers in the data segment (four bytes each: the offset word, then the segment word).</summary>
    /// <param name="offset">the table's data-segment offset</param>
    /// <param name="count">how many entries</param>
    public IReadOnlyList<string> Texts(int offset, int count)
    {
        var texts = new string[count];
        for (var i = 0; i < count; i++)
        {
            texts[i] = Text(Word(offset + i * 4));
        }
        return texts;
    }
}
