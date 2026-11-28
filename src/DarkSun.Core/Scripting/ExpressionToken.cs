namespace DarkSun.Core.Scripting;

/// <summary>
/// The tokens of a script expression: a byte below 0x80 starts a 15-bit literal, the others are operands (0x80 and up), operators (0xD1 to 0xDF)
/// and the parentheses. A variable operand is 0x80 plus its <see cref="VariableKind"/> (and 0x40 when its index has two bytes).
/// </summary>
// orig: the operand tokens of vm_eval and of the decoder's operand skipper; the same numbers in ExpressionEvaluator and ScriptDecoder
public enum ExpressionToken : byte
{
    /// <summary>The accumulator's value.</summary>
    Accumulator = 0x80,

    /// <summary>The first variable operand (kind 1); kinds 1 to 10, 13 and 14 are variables.</summary>
    FirstVariable = 0x81,

    /// <summary>The last of the plain variable operands (kind 10).</summary>
    LastVariable = 0x8A,

    /// <summary>A 32-bit literal, big-endian.</summary>
    LongLiteral = 0x8B,

    /// <summary>The result of one opcode run on the spot (the parameters are saved and restored around it).</summary>
    OpcodeResult = 0x8C,

    /// <summary>Variable kind 13.</summary>
    VariableKind13 = 0x8D,

    /// <summary>Variable kind 14.</summary>
    VariableKind14 = 0x8E,

    /// <summary>A signed byte literal.</summary>
    ByteLiteral = 0x8F,

    /// <summary>A signed 16-bit literal, big-endian.</summary>
    WordLiteral = 0x90,

    /// <summary>The negated 16-bit literal: NAME(-N), an object id.</summary>
    NegatedWord = 0x91,

    /// <summary>An inline string, read into the string buffer.</summary>
    InlineString = 0x92,

    /// <summary>A structured (complex) access.</summary>
    Complex = 0xB1,

    /// <summary>Addition.</summary>
    Add = 0xD1,

    /// <summary>Subtraction.</summary>
    Subtract = 0xD2,

    /// <summary>Multiplication.</summary>
    Multiply = 0xD3,

    /// <summary>Division.</summary>
    Divide = 0xD4,

    /// <summary>Logical and.</summary>
    And = 0xD5,

    /// <summary>Logical or.</summary>
    Or = 0xD6,

    /// <summary>Equal.</summary>
    Equal = 0xD7,

    /// <summary>Not equal.</summary>
    NotEqual = 0xD8,

    /// <summary>Greater than.</summary>
    Greater = 0xD9,

    /// <summary>Less than.</summary>
    Less = 0xDA,

    /// <summary>Greater than or equal.</summary>
    GreaterOrEqual = 0xDB,

    /// <summary>Less than or equal.</summary>
    LessOrEqual = 0xDC,

    /// <summary>Bitwise and.</summary>
    BitAnd = 0xDD,

    /// <summary>Bitwise or.</summary>
    BitOr = 0xDE,

    /// <summary>The first operand with the second's bits cleared.</summary>
    BitClear = 0xDF,

    /// <summary>Closes a parenthesis.</summary>
    CloseParen = 0xE1,

    /// <summary>Opens a parenthesis.</summary>
    OpenParen = 0xE2,
}
