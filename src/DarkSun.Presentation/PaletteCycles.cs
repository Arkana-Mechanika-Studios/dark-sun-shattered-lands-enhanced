using DarkSun.Core.World.Regions;

namespace DarkSun.Presentation;

/// <summary>One slot of the cinematic palette-cycle table: the state word and the cycle's timing and colour range.</summary>
// orig: the 8-byte slots at CS:0006 of the segment of the cycle routines (seg_22f8)
// UNCERTAIN: the names of the counter and reload fields come from the define routine sub_33307 (flags 3, counter and reload from its third argument) and the tick
// sub_333FC, which counts the counter down and reloads it; the bytes at +6 and +7 are the first colour and the NUMBER of colours (the tick reads that many entries)
public struct PaletteCycleSlot
{
    /// <summary>Bit 0: the cycle is running. Bit 1: the slot is defined.</summary>
    public ushort Flags;

    /// <summary>The ticks left until the next step of the cycle.</summary>
    public ushort Counter;

    /// <summary>The ticks between two steps.</summary>
    public ushort Reload;

    /// <summary>The first colour of the cycled range.</summary>
    public byte First;

    /// <summary>How many colours the cycled range holds, from <see cref="First"/>.</summary>
    public byte Count;
}

/// <summary>
/// The cinematic palette-cycle table: 16 slots. A cinematic defines a slot, starts it, and stops one slot or all of them; a slot that is not defined
/// cannot be started or stopped, and a stopped slot keeps its definition.
/// </summary>
// orig: the table CS:0006 of seg_22f8 (16 slots of 8 bytes); its three routines below; tests: PaletteCyclesTests
public sealed class PaletteCycles : IColourCycleService
{
    /// <summary>The number of slots.</summary>
    public const int SlotCount = 16;

    /// <summary>Bit 0 of a slot's flags: the cycle is running.</summary>
    public const ushort Running = 1;

    /// <summary>Bit 1 of a slot's flags: the slot is defined.</summary>
    public const ushort Defined = 2;

    private readonly PaletteCycleSlot[] _slots = new PaletteCycleSlot[SlotCount];

    /// <summary>A slot of the table.</summary>
    // DIVERGENCE: the original takes the low byte of the slot argument and indexes the code segment from there, so a slot of 16 or more reads and writes
    // whatever follows the table; here it throws.
    public ref PaletteCycleSlot this[int slot] => ref _slots[(byte)slot];

    /// <summary>Starts a defined slot (sets its running bit); an undefined slot is left alone.</summary>
    // orig: sub_3335E exe 0x2875E asm: test the word at the slot for bit 1, then set bit 0
    public void Enable(int slot)
    {
        ref var cycle = ref this[slot];
        if ((cycle.Flags & Defined) != 0)
        {
            cycle.Flags |= Running;
        }
    }

    /// <summary>Stops a defined slot (clears its running bit); an undefined slot is left alone.</summary>
    // orig: sub_33382 exe 0x28782 asm: test the word at the slot for bit 1, then clear bit 0
    public void Disable(int slot)
    {
        ref var cycle = ref this[slot];
        if ((cycle.Flags & Defined) != 0)
        {
            cycle.Flags &= unchecked((ushort)~Running);
        }
    }

    /// <summary>Defines a slot and starts it: the colour range, the rate (the ticks between steps, which is also the count to the first step) and both flag bits.</summary>
    /// <param name="slot">the slot</param>
    /// <param name="first">the first colour of the cycled range</param>
    /// <param name="count">how many colours the cycled range holds</param>
    /// <param name="rate">the ticks between two steps</param>
    // orig: vga_start_cycle sub_33307 exe 0x28707 asm: the slot's flags cleared, the range bytes at +6 and +7, the rate word at +2 and +4, then the flags set to 3
    // UNVERIFIED: no original case; ported from the symbolic assembly
    public void Start(int slot, byte first, byte count, ushort rate)
    {
        ref var cycle = ref this[slot];
        cycle.Flags = 0;
        cycle.First = first;
        cycle.Count = count;
        cycle.Counter = rate;
        cycle.Reload = rate;
        cycle.Flags = Defined | Running;
    }

    /// <summary>Stops a slot and forgets its definition: all its flags are cleared, so it cannot be started again without a new <see cref="Start"/>.</summary>
    // orig: vga_stop_cycle sub_3333F exe 0x2873F asm: the slot's flags word set to 0 (unlike sub_33382, which clears only the running bit of a defined slot)
    // UNVERIFIED: no original case; ported from the symbolic assembly
    public void Stop(int slot) => this[slot].Flags = 0;

    /// <summary>Whether the tick waits for the vertical retrace before it steps a cycle (the program's -c switch).</summary>
    // orig: byte CS:0386 of seg_22f8 (byte_33306), set to 1 by the command-line switch 'c' in _main (0x1A651); 0 otherwise. When set, sub_333FC calls the retrace wait 0980:2A61 before a step
    public bool WaitForRetrace { get; set; }

    /// <summary>
    /// The colour-cycle tick: every slot that is running and defined counts down, and when its count reaches 0 it is reloaded and the palette entries of its range
    /// rotate up by one (the last entry of the range becomes the first).
    /// </summary>
    /// <param name="dac">the palette registers the entries are read from and written to</param>
    // orig: vga_color_cycle_pump sub_333FC exe 0x287FC (far; _main calls it, then clears DS:1194, whenever the timer routine has set that word, every 8th tick):
    // for the 16 slots, test flags 1 and 2, dec the counter word; at 0: the retrace wait when CS:0386, the counter from the reload word, the DAC read from the first colour
    // for count entries into a buffer (the last entry first, the others after it), then the buffer written back from the first colour (sub_33494, via 22F8:0514)
    // UNVERIFIED: no original case; ported from the symbolic assembly. DIVERGENCE: a slot with a count of 0 is skipped (the original reads 65535 entries into its
    // small buffer and writes over what follows)
    public void Tick(IFadePalette dac)
    {
        ArgumentNullException.ThrowIfNull(dac);
        for (var slot = 0; slot < SlotCount; slot++)
        {
            ref var cycle = ref _slots[slot];
            if ((cycle.Flags & Running) == 0 || (cycle.Flags & Defined) == 0)
            {
                continue;
            }
            cycle.Counter--;
            if (cycle.Counter != 0)
            {
                continue;
            }
            if (WaitForRetrace)
            {
                dac.WaitRetrace();
            }
            cycle.Counter = cycle.Reload;
            var count = cycle.Count;
            if (count == 0)
            {
                continue;
            }
            var colours = new (byte Red, byte Green, byte Blue)[count];
            for (var k = 0; k < count; k++)
            {
                colours[(k + 1) % count] = dac.Read((cycle.First + k) & 0xFF);
            }
            for (var k = 0; k < count; k++)
            {
                dac.Write((cycle.First + k) & 0xFF, colours[k].Red, colours[k].Green, colours[k].Blue);
            }
        }
    }

    /// <summary>Stops every slot: the running bit of all 16 slots is cleared, defined or not.</summary>
    // orig: sub_333C7 exe 0x287C7 asm: for 16 slots, and word [slot], -2
    public void StopAll()
    {
        for (var slot = 0; slot < SlotCount; slot++)
        {
            _slots[slot].Flags &= unchecked((ushort)~Running);
        }
    }
}
