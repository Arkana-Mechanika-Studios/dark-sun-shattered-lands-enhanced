using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit;

namespace DarkSun.Core.Tests;

public sealed class MapNeighbourhoodTests
{
    // orig: the native regeneration stages read the 16 bytes at map + 12544 (oracle/contracts/sweeps/regenerations, reads map_gap) and hash the 16 after them (font_head_sha256): row 98 is the map
    // block's padding (zero but its last byte, 0x77) and the font block's far heap header (0x0207 paragraphs, previous segment 0x7DD2); the font follows
    [Fact]
    public void RowNinetyEightReadsTheHeapGapThenTheFont()
    {
        var font = new byte[40];
        font[0] = 0xAB;
        var map = MapNeighbourhood.FontAfterMap(font);
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x77, 0x07, 0x02, 0xD2, 0x7D], Enumerable.Range(0, 16).Select(x => map.Read(x, 98)));
        Assert.Equal(0xAB, map.Read(16, 98));
        Assert.Throws<ScriptUnsupportedException>(() => map.Read(16 + font.Length, 98));
    }
}
