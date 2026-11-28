namespace DarkSun.Core.Objects;

/// <summary>
/// The two reserved words a script passes where an actor, object or item is expected, besides a handle (and
/// <see cref="ObjectStore.NoObject"/>, 9999, which means no object).
/// </summary>
// orig: the compares against 32766 and 32767 in the script opcodes (the search's object operand, the damage, award, drop, roll, take
// and teleport opcodes) and in the trap skill checks; one meaning per word, the opcode decides what "any" does
public static class ScriptSelector
{
    /// <summary>The operand that means every party member, not one actor (0x7FFE, 32766).</summary>
    public const int Party = 0x7FFE;

    /// <summary>
    /// The operand that means any or all (an item template that matches every item, the count of every item) or, for the
    /// opcodes that take an amount, no amount (no damage, no award, no drop): 0x7FFF, 32767.
    /// </summary>
    public const int Any = 0x7FFF;
}
