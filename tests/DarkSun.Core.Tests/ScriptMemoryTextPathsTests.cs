using DarkSun.Core.Scripting;

namespace DarkSun.Core.Tests;

// Name slots are engine cells (2 bytes, 4 for slots 0x29 and 0x2A) and an object's inline field is bytes of its pool: the VM's
// print, strcpy and memcpy paths reach both.
public sealed class ScriptMemoryTextPathsTests
{
    private static ScriptMemory Memory(ScriptNameSlots names, byte[]? pool = null)
    {
        var memory = new ScriptMemory(names, new ScriptVariables());
        if (pool is not null)
        {
            memory.InlineMemory = address => pool.AsMemory(address);
            memory.InlineText = address => pool.AsSpan(address).ToArray().TakeWhile(b => b != 0).ToArray();
        }
        return memory;
    }

    [Fact]
    public void ANameSlotPrintsItsCellBytesUpToTheFirstZero()
    {
        var names = new ScriptNameSlots();
        names.Write(0x21, 0x0041);                                     // 'A' then a zero
        names.Write(0x22, 0x4241);                                     // 'A' 'B' fills the cell
        names.Write(0x29, 0x00434241);                                 // a long slot: 'A' 'B' 'C'
        var memory = Memory(names);
        Assert.Equal("A"u8.ToArray(), memory.Text(new ScriptCell(CellKind.Name, 0x21)).ToArray());
        Assert.Equal("AB"u8.ToArray(), memory.Text(new ScriptCell(CellKind.Name, 0x22)).ToArray());
        Assert.Equal("ABC"u8.ToArray(), memory.Text(new ScriptCell(CellKind.Name, 0x29)).ToArray());
        Assert.Throws<ScriptFatalException>(() => memory.Text(new ScriptCell(CellKind.Name, 0x2F)));
    }

    [Fact]
    public void CopyingTextIntoANameSlotKeepsTheBytesItLeavesAlone()
    {
        var names = new ScriptNameSlots();
        names.Write(0x29, unchecked((int)0x7F000000));
        var memory = Memory(names);
        memory.StringBuffer[0] = (byte)'h';
        memory.StringBuffer[1] = (byte)'i';
        memory.CopyText(new ScriptCell(CellKind.Name, 0x29), new ScriptCell(CellKind.StringBuffer, 0));
        Assert.Equal(0x7F006968, names.Read(0x29));                    // "hi", its terminator, and the fourth byte as it was
        memory.CopyText(new ScriptCell(CellKind.Name, 0x20), new ScriptCell(CellKind.StringBuffer, 1));   // "i" and a zero fit 2 bytes
        Assert.Equal(0x69, names.Read(0x20));
        Assert.Throws<ScriptFatalException>(() => memory.CopyText(new ScriptCell(CellKind.Name, 0x20), new ScriptCell(CellKind.StringBuffer, 0)));   // "hi" and a zero need 3
        Assert.Equal(0x69, names.Read(0x20));
    }

    [Fact]
    public void ATextThatDoesNotFitANameSlotIsFatal()
    {
        var names = new ScriptNameSlots();
        var memory = Memory(names);
        "ab"u8.CopyTo(memory.StringBuffer);
        Assert.Throws<ScriptFatalException>(() => memory.CopyText(new ScriptCell(CellKind.Name, 0x20), new ScriptCell(CellKind.StringBuffer, 0)));
    }

    [Fact]
    public void CopyingBytesIntoANameSlotWritesTheCellAndNoTerminator()
    {
        var names = new ScriptNameSlots();
        names.Write(0x23, 0x7F7F);
        var memory = Memory(names);
        memory.CopyBytes(new ScriptCell(CellKind.Name, 0x23), [0x41, 0x42]);
        Assert.Equal(0x4241, names.Read(0x23));
        Assert.Throws<ScriptFatalException>(() => memory.CopyBytes(new ScriptCell(CellKind.Name, 0x23), [1, 2, 3]));
    }

    [Fact]
    public void ObjectTextCellsCopyAndReadThroughTheirPool()
    {
        var pool = new byte[8];
        var memory = Memory(new ScriptNameSlots(), pool);
        var field = new ScriptCell(CellKind.ObjectText, 2);
        "Tyr"u8.CopyTo(memory.StringBuffer);
        memory.CopyText(field, new ScriptCell(CellKind.StringBuffer, 0));
        Assert.Equal(new byte[] { 0, 0, (byte)'T', (byte)'y', (byte)'r', 0, 0, 0 }, pool);
        Assert.Equal("Tyr"u8.ToArray(), memory.Text(field).ToArray());
        memory.CopyBytes(new ScriptCell(CellKind.ObjectText, 6), [9, 8]);
        Assert.Equal(new byte[] { 9, 8 }, pool[6..]);
        Assert.Equal(0x0809, memory.Read(new ScriptCell(CellKind.ObjectText, 6), CellWidth.Word));
        memory.Write(new ScriptCell(CellKind.ObjectText, 0), CellWidth.Byte, 0x141);
        Assert.Equal(0x41, pool[0]);
        Assert.Throws<ScriptFatalException>(() => memory.CopyBytes(new ScriptCell(CellKind.ObjectText, 6), [1, 2, 3]));
    }

    [Fact]
    public void WithoutInlineMemoryAnObjectCellStopsTheScript()
    {
        var memory = Memory(new ScriptNameSlots());
        Assert.Throws<ScriptUnsupportedException>(() => memory.CopyBytes(new ScriptCell(CellKind.ObjectText, 0), [1]));
        Assert.Throws<ScriptUnsupportedException>(() => memory.Read(new ScriptCell(CellKind.ObjectText, 0), CellWidth.Byte));
    }
}
