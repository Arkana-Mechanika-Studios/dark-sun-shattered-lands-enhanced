using System.Text;

namespace DarkSun.Core.World.Inventory;

/// <summary>The executable's data the inventory operations read: the slot class of each worn cell, the load limits and the refusal texts.</summary>
// orig: 3B67:0000 (slot classes, read as 3B67:FFFC + cell), the table at DS:0740 (file 0x48DA0, 26 pairs of words indexed by
// strength * 4 + kind * 2; sub_6891F), the texts DS:181E..1A2C. File offsets: DS paragraph 4356 is file 297312, 3B67 is 264816.
public sealed class InventoryTables
{
    private const int DataSegment = 297312;
    private const int SlotClassTable = 264816;
    private const int LoadTable = 299168;
    private const int LoadEntries = 26;
    private const int CellNames = 264864;
    private const int FirstNamedCell = 4;

    private readonly byte[] _exe;
    private readonly short[] _load = new short[LoadEntries * 2];
    private readonly byte[] _slotClass = new byte[14];

    private InventoryTables(byte[] exe)
    {
        _exe = exe;
        for (var i = 0; i < _load.Length; i++)
        {
            _load[i] = (short)(exe[LoadTable + i * 2] | exe[LoadTable + i * 2 + 1] << 8);
        }
        Array.Copy(exe, SlotClassTable, _slotClass, 0, _slotClass.Length);
    }

    /// <summary>Reads the tables from the player's DSUN.EXE.</summary>
    public static InventoryTables FromExecutable(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        return new InventoryTables(exe);
    }

    /// <summary>The slot class a worn cell (4..17) accepts: 3B67:FFFC + cell.</summary>
    public int SlotClass(int cell) => cell is >= 4 and < 18 ? _slotClass[cell - 4] : 0;

    /// <summary>The load limit of a strength: kind 0 light, kind 1 the most that can be carried.</summary>
    // orig: sub_6891F exe 0x5E9BF
    public int LoadLimit(int strength, int kind) => _load[(strength * 2 + kind) % _load.Length];

    /// <summary>The name of a worn cell (4..17): the text its far pointer in the table at 3B6A:0000 names.</summary>
    // orig: the far pointers (offset, segment 4356) at 3B6A:0000 + 4 * (cell - 4), which sub_75F08 exe 0x6CD48 pushes to sub_772D1 for an empty worn cell; file offset 264864
    public string CellName(int cell)
    {
        var at = CellNames + 4 * (cell - FirstNamedCell);
        return Text(_exe[at] | _exe[at + 1] << 8);
    }

    /// <summary>The zero-terminated text at a data-segment offset.</summary>
    public string Text(int offset)
    {
        var start = DataSegment + offset;
        var end = Array.IndexOf(_exe, (byte)0, start);
        return Encoding.Latin1.GetString(_exe, start, end - start);
    }
}
