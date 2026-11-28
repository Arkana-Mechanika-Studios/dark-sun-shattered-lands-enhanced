namespace DarkSun.Core.Scripting;

/// <summary>
/// The syntax the Search opcode and the decoder share: a search path is a field byte and a test byte, and a test that compares a value is followed by the expression that
/// makes the value, for the fields whose type the comparison reads.
/// </summary>
// orig: the Search opcode (ScriptMachine.Search, its citation there) reads these bytes; the decoder follows the same operand grammar
internal static class ScriptSearchSyntax
{
    /// <summary>The first test byte that compares a value.</summary>
    public const byte FirstValueTest = 4;

    /// <summary>The last test byte that compares a value.</summary>
    public const byte LastValueTest = 6;

    /// <summary>Whether a test byte compares a value (4, 5 or 6), so an expression may follow it.</summary>
    public static bool IsValueTest(byte test) => test is >= FirstValueTest and <= LastValueTest;

    /// <summary>Whether a value test on a field of this type reads an expression: the signed byte 0x10, the signed words 0x12 and 0x13 and the signed long 0x14.</summary>
    public static bool ReadsExpression(byte fieldType) => fieldType is 0x10 or 0x12 or 0x13 or 0x14;
}
