using DarkSun.Core.Scripting;

namespace DarkSun.Persistence.Tests;

public sealed class SavedScriptVariablesTests
{
    [Fact]
    public void VariablesRoundTripThroughTheirBlocks()
    {
        var v = new ScriptVariables();
        v.GlobalFlags[100] = 0x81;
        v.GlobalWords[199] = -2;
        v.GlobalLongs[3] = 0x12345678;
        v.GlobalStrings[ScriptVariables.StringSize] = (byte)'A';
        v.LocalFlags[8] = 4;
        v.LocalWords[0] = 300;
        v.LocalLongs[9] = -70000;
        v.LocalStrings[419] = 9;
        var blocks = SavedScriptVariables.Write(v);
        Assert.Equal([0xFE, 0xFF], blocks[SavedScriptVariables.GlobalWords][398..]);      // little-endian words
        Assert.Equal(blocks.Keys.Order(), Enumerable.Range(29, 8));
        Assert.All(blocks, b => Assert.Equal(SaveBlocks.Get(b.Key).Capacity, b.Value.Length));   // the table's sizes

        var back = SavedScriptVariables.Read(new SaveBank(0, blocks));
        Assert.Equal(blocks, SavedScriptVariables.Write(back));
        Assert.Equal(blocks, SavedScriptVariables.Write(back.Copy()));
        back.Copy().GlobalWords[0] = 5;
        Assert.Equal(0, back.GlobalWords[0]);                                                // copies are independent
    }

    [Fact]
    public void AMissingBlockIsReported()
    {
        var blocks = new Dictionary<int, byte[]>(SavedScriptVariables.Write(new ScriptVariables()));
        blocks.Remove(SavedScriptVariables.LocalLongs);
        Assert.Throws<InvalidDataException>(() => SavedScriptVariables.Read(new SaveBank(0, blocks)));
    }

    [Fact]
    public void TheLiveMapPutsBackTheSavedFlags()
    {
        var region = new byte[Core.World.RegionGrid.Cells];
        region[4 * 128 + 2] = 0x40 | 0x21;                               // (2,4): 40 set in the region, wall bits too
        var planes = new byte[2 * 1568];
        var bit = 2 * 98 + 5;                                           // (2,5): X outer, Y inner
        planes[bit / 8] |= (byte)(1 << (bit % 8));                       // first plane: set 40
        planes[1568 + bit / 8] |= (byte)(1 << (bit % 8));                // second plane: set 80
        var bank = new SaveBank(0, new Dictionary<int, byte[]> { [SavedWorld.MapFlags] = planes });
        var map = SavedWorld.LiveMap(new Core.World.RegionGrid(region), bank);
        Assert.Equal(0x21, map[2, 4]);                                   // 40 cleared by its clear bit, the rest kept
        Assert.Equal(0x40 | 0x80, map[2, 5]);
    }
}
