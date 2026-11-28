using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The engine cells scripts read and write as name slots 0x20..0x2C: the game mode, the event's tile, the region
/// context, the object registers, the game time and the party's money. The engine updates them too (event dispatch,
/// GetRange, the time service), so they are one state, not a copy. Slots 0x29 and 0x2A are 32-bit, the others
/// signed 16-bit.
/// </summary>
// orig: the name pointer table exe 0x3CC10 (13 cells; the maintainers' notes (not published)); every name
// access goes through it (vm_resolve_variable exe 0xBEA6)
public sealed class WorldRegisters : IScriptNames
{
    private const int First = 0x20;
    private const int Last = 0x2C;

    private readonly IScriptNames _cells;

    /// <summary>Registers with cells of their own, at their start values.</summary>
    public WorldRegisters()
    {
        _cells = new Cells();
        Reference = 521;
    }

    /// <summary>Registers kept in another store of name cells (an observer's), which keeps its values.</summary>
    public WorldRegisters(IScriptNames cells) => _cells = cells ?? throw new ArgumentNullException(nameof(cells));

    /// <summary>Slot 0x20 (377E:0019): the combat/world mode; also the word that forbids resting.</summary>
    public short Mode { get => (short)_cells.Read(0x20); set => _cells.Write(0x20, value); }

    /// <summary>Whether the mode is anything but <see cref="CombatMode.None"/>: combat is starting or running (and resting is forbidden).</summary>
    public bool InCombat => Mode != CombatMode.None;

    /// <summary>Slots 0x21..0x23 (377E:001B/001D/001F): the event actor's tile, and its layer (set to 0).</summary>
    public short EventX { get => (short)_cells.Read(0x21); set => _cells.Write(0x21, value); }
    public short EventY { get => (short)_cells.Read(0x22); set => _cells.Write(0x22, value); }
    public short EventZ { get => (short)_cells.Read(0x23); set => _cells.Write(0x23, value); }

    /// <summary>Slot 0x24 (377E:0021): the current master-script region context.</summary>
    public short RegionContext { get => (short)_cells.Read(0x24); set => _cells.Write(0x24, value); }

    /// <summary>Slot 0x25 (3781:0369): the selected party actor.</summary>
    public short SelectedActor { get => (short)_cells.Read(0x25); set => _cells.Write(0x25, value); }

    /// <summary>Slot 0x26 (3781:0367): the event actor (attacker, idle or visibility actor).</summary>
    public short EventActor { get => (short)_cells.Read(0x26); set => _cells.Write(0x26, value); }

    /// <summary>Slot 0x27 (3781:0365): the target, or the first object of a use-with.</summary>
    public short Target { get => (short)_cells.Read(0x27); set => _cells.Write(0x27, value); }

    /// <summary>Slot 0x28 (3781:0363): the second target, or the second object of a use-with; GetRange's nearest.</summary>
    public short SecondTarget { get => (short)_cells.Read(0x28); set => _cells.Write(0x28, value); }

    /// <summary>Slot 0x29 (3781:035B): the game time.</summary>
    public int Time { get => _cells.Read(0x29); set => _cells.Write(0x29, value); }

    /// <summary>Slot 0x2A (3781:0357): the party's money.</summary>
    public int Money { get => _cells.Read(0x2A); set => _cells.Write(0x2A, value); }

    /// <summary>Adds an amount (negative to take) to the party's money.</summary>
    // orig: sub_2C996 exe 0x21D96 (matched C, seg 1a0a): the dword at 3781:0357 plus the 32-bit argument; the body of the AdjustMoney opcode
    // (sub_16894 exe 0xBC94, which passes the evaluated expression)
    // C: the sum wraps at 32 bits and is never clamped, so the money can go negative
    public void AddMoney(int amount) => Money = unchecked(Money + amount);

    /// <summary>Slot 0x2B (3781:035F): the reference scratch handle.</summary>
    // orig: set to 521 when a game starts (exe 0x479E4)
    public short Reference { get => (short)_cells.Read(0x2B); set => _cells.Write(0x2B, value); }

    /// <summary>Slot 0x2C (3781:0361): the object result register.</summary>
    public short Result { get => (short)_cells.Read(0x2C); set => _cells.Write(0x2C, value); }

    public int Read(int slot) => _cells.Read(Bound(slot));

    /// <summary>Writes a slot: 0x29 and 0x2A keep the whole value, the others its low word, sign-extended.</summary>
    public void Write(int slot, int value) => _cells.Write(Bound(slot), slot is 0x29 or 0x2A ? value : (short)value);

    private static int Bound(int slot) => slot is >= First and <= Last ? slot : throw Unbound(slot);

    // DIVERGENCE: slots 0x2D and 0x2E have no engine cell; the original dereferences parameter-frame storage as a
    // pointer (3781:0034/0038); here they are a fatal error
    private static ScriptFatalException Unbound(int slot) => new($"Name slot 0x{slot:X2} has no engine cell.");

    private sealed class Cells : IScriptNames
    {
        private readonly int[] _values = new int[Last - First + 1];

        public int Read(int slot) => _values[slot - First];

        public void Write(int slot, int value) => _values[slot - First] = slot is 0x29 or 0x2A ? value : (short)value;
    }
}
