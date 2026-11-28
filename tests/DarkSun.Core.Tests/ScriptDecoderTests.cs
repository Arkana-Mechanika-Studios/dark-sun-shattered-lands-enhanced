using DarkSun.Core.Scripting;

namespace DarkSun.Core.Tests;

public sealed class ScriptDecoderTests
{
    private static readonly byte[] FieldTypes = [.. Enumerable.Repeat((byte)0x11, 99)];

    private static IReadOnlyList<ScriptInstruction> Decode(params byte[] bytes)
    {
        var types = (byte[])FieldTypes.Clone();
        types[7] = 0x12;                                                  // field 7 takes a value in Search
        return new ScriptDecoder(types).Decode(new ScriptCode(bytes));
    }

    [Fact]
    public void InstructionsAreReadWithTheirOperandsAndTargets()
    {
        var code = Decode(0x3E, 0x00, 13,                                    //  0: If (else at 13)
                          0x16, 0xE2, 0x00, 1, 0xD1, 0x87, 2, 0xE1, 0x87, 3, //  3: LoadCell (1 + word 2) -> word 3
                          0x14, 0x00, 4, 0x8F, 9,                            // 13: CallGlobal entry 4 of chunk 9
                          0x18, 0x8C, 0x52, 0x00, 6,                         // 18: SetAccumulator (Rand 6)
                          0x67);                                             // 23: EndIf
        Assert.Equal([0, 3, 13, 18, 23], code.Select(i => i.Offset));
        Assert.Equal([13], code[0].Targets);
        Assert.Equal((9, 4), code[2].GlobalCall);
    }

    [Fact]
    public void SpecialLayoutsReadTheirWholeOperands()
    {
        var code = Decode(0x33, 0x80, 0, 0,                                  //  0: Search accum, two bytes,
                          7, 5, 0x00, 3, 0x53, 8, 5,                         //     field 7 test 5 value 3; field 8 test 5
                          0x40, 0x80, 0x25, 1, 9, 0x00, 1,                   // 11: SetRecordField (slot 0x25).9 = 1
                          0x48, 0x80,                                        // 18: Menu title
                          0x92, 0x01, 0x00, 30, 0x00, 1,                     //     item: name string, target 30, enabled
                          0x4A,                                              //     end of the menu
                          0x31, 0x31);                                       // 27, 28
        Assert.Equal([0, 11, 18, 27, 28], code.Select(i => i.Offset));
        Assert.Equal([30], code[2].Targets);
        Assert.Equal([ScriptDecoder.NameText], code[2].Texts);
    }

    [Fact]
    public void AnInstructionRunningPastTheChunkIsAnError()
    {
        Assert.Throws<ScriptFatalException>(() => Decode(0x12, 0x00));
    }
}
