using System.Text;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>The character inventory's tables and cells over synthetic bytes (the operations themselves are replayed against the original's cases).</summary>
public sealed class Step6SinvTests
{
    private const int DataSegment = 297312;
    private const int SlotClasses = 264816;
    private const int LoadTable = 299168;

    private static byte[] Executable()
    {
        var exe = new byte[DataSegment + 0x2000];
        for (var cell = 4; cell < 18; cell++)
        {
            exe[SlotClasses + cell - 4] = (byte)(cell + 1);
        }
        for (var i = 0; i < 52; i++)
        {
            exe[LoadTable + i * 2] = (byte)i;
        }
        Encoding.Latin1.GetBytes(OriginalText.Get(OriginalMessage.IllegalPlacement)).CopyTo(exe, DataSegment + 0x1966);
        return exe;
    }

    [Fact]
    public void TheTablesAreReadFromTheirDataSegmentOffsets()
    {
        var tables = InventoryTables.FromExecutable(Executable());
        Assert.Equal(OriginalText.Get(OriginalMessage.IllegalPlacement), tables.Text(0x1966));
        Assert.Equal(8, tables.SlotClass(7));
        Assert.Equal(0, tables.SlotClass(3));                  // the portraits have no class
        Assert.Equal(0, tables.SlotClass(18));                 // nor do the stored cells
        Assert.Equal(11, tables.LoadLimit(5, 1));              // two words per strength
        Assert.Equal(10, tables.LoadLimit(5, 0));
    }

    [Fact]
    public void TheStateStartsWithAnEmptyCursorAndNoSecondaryOwner()
    {
        var state = new InventoryState();
        Assert.Equal(InventoryState.NoSecondary, state.SecondaryOwner);
        Assert.Equal(-1, state.HeldNode);
        Assert.False(state.PackOpen);
        state.PackOpen = true;
        state.PouchCell = 9;
        Assert.Equal([0, 0, 9, 1, 0], state.SelectionWords);
        Assert.Equal(4, state.CharacterGraphs.Length);
        Assert.Equal(InventoryState.Cells, state.CellMap.Length);
    }
}
