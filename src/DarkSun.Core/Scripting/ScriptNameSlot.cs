namespace DarkSun.Core.Scripting;

/// <summary>
/// The name slots 0x20 to 0x2E of the script machine: the engine cells a script reads and writes by number (see <see cref="ScriptNameSlots"/>). The slots the
/// machine itself uses are named here once; the other slots of the range are the scripts' own.
/// </summary>
// orig: the name-slot cells of the VM segment 3781
public static class ScriptNameSlot
{
    /// <summary>The first name slot.</summary>
    public const int First = 0x20;

    /// <summary>The last name slot.</summary>
    public const int Last = 0x2E;

    /// <summary>The slot that holds the object a script is working on (its name is the one the machine prints, its position the one a movement targets).</summary>
    public const int SelectedObject = 0x25;

    /// <summary>The slot NextPartyMember leaves the member it found in.</summary>
    public const int PartyMember = 0x28;

    /// <summary>The first of the two slots that hold a 32-bit value (the others hold 16 bits).</summary>
    public const int FirstLong = 0x29;

    /// <summary>The slot that holds the party's money, the limit ReadMoney asks under (a 32-bit value).</summary>
    public const int Money = 0x2A;

    /// <summary>The last of the two slots that hold a 32-bit value.</summary>
    public const int LastLong = 0x2A;

    /// <summary>The slot SetOtherObject leaves "the other object" in.</summary>
    public const int OtherObject = 0x2C;

    /// <summary>Whether a slot holds a 32-bit value.</summary>
    public static bool IsLong(int slot) => slot is >= FirstLong and <= LastLong;

    /// <summary>Whether a complex reference (an object and a field path) may name the slot: its slot holds an object.</summary>
    // the slots a complex reference may name are ScriptMachine.ReadComplexReference's
    public static bool HoldsObject(int slot) => slot is 0x25 or 0x26 or 0x27 or 0x28 or 0x2B or 0x2C;
}
