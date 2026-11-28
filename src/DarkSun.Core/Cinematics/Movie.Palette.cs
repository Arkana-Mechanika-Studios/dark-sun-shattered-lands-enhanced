namespace DarkSun.Core.Cinematics;

// The palette operations of the script: staging colours one by one, uploading the staged palette, loading a palette resource, and the colour cycles.
public sealed partial class Movie
{
    /// <summary>
    /// The set-colour operation: stores one staged colour. The first operand word holds the colour index in its high byte and the red value in its
    /// low byte; the second holds green in its high byte and blue in its low byte.
    /// </summary>
    /// <returns>1</returns>
    // orig: sub_9B6A0 exe 0x95180 matched; tests: MovieOperationsTests
    // DORMANT: the original answers 0 for an index outside 0..255, which a byte cannot be
    public int SetStagedColour()
    {
        var state = _state;
        var first = Operand(1);
        var second = Operand(2);
        var index = first >> 8 & 0xFF;
        state.StagedPalette[index * 3] = (byte)first;
        state.StagedPalette[index * 3 + 1] = (byte)(second >> 8);
        state.StagedPalette[index * 3 + 2] = (byte)second;
        return 1;
    }

    /// <summary>The commit operation: writes the 256 staged colours to the VGA palette.</summary>
    /// <returns>1</returns>
    // orig: sub_9B740 exe 0x95220 matched (vga_write_palette_range of the 768 staged bytes from colour 0, count 256); tests: MovieOperationsTests
    public int CommitStagedPalette()
    {
        _host.WritePalette(_state.StagedPalette, 0, 256);
        return 1;
    }

    /// <summary>The palette operation that loads a "PAL " resource named by its operand (the id 0 is refused).</summary>
    /// <returns>1, or 0 when the operand is 0</returns>
    // orig: sub_9B75C exe 0x9523C matched (calls sub_99210, LoadPalette); tests: MovieOperationsTests
    public int LoadPaletteOperation()
    {
        var id = Operand(1);
        if (id == 0)
        {
            return 0;
        }
        LoadPalette(id);
        return 1;
    }

    /// <summary>A condition operation: refuses (answers 0) when its operand is 0.</summary>
    /// <returns>0 when the operand is 0, otherwise 1</returns>
    // orig: sub_9B798 exe 0x95278 matched; tests: MovieOperationsTests
    public int RequireOperand()
    {
        return Operand(1) == 0 ? 0 : 1;
    }

    /// <summary>A condition operation: refuses (answers 0) only when both of its operands are 0.</summary>
    /// <returns>0 when both operands are 0, otherwise 1</returns>
    // orig: sub_9B7C8 exe 0x952A8 matched; tests: MovieOperationsTests
    public int RequireEitherOperand()
    {
        var first = Operand(1);
        var second = Operand(2);
        return first == 0 && second == 0 ? 0 : 1;
    }

    /// <summary>
    /// The start-cycle operation: defines a palette colour cycle (slot, first colour, last colour, rate), sets it running and, when no cycle was
    /// running, starts the timer.
    /// </summary>
    /// <returns>1, or 0 when the slot is above 15 or a colour above 255</returns>
    // orig: sub_9B81B exe 0x952FB matched (vga_start_cycle, sub_3335E and sub_44301 are the host's); tests: MovieOperationsTests
    // C: the operands are tested as unsigned words; the colour count passed on is last - first + 1 as a 16-bit word, so a last colour below the
    // first gives a count of 0 or a negative one
    public int StartColorCycleOperation()
    {
        var state = _state;
        var slot = Operand(1);
        if (slot > 0xF)
        {
            return 0;
        }
        var first = Operand(2);
        var last = Operand(3);
        if (first > 0xFF || last > 0xFF)
        {
            return 0;
        }
        var rate = Operand(4);
        _host.StartColorCycle(slot, first, (short)(last - first + 1), (short)rate);
        _host.EnableColorCycle(slot);
        if (!state.ColorCycling)
        {
            _host.StartTimer(state.TimerHandle);
        }
        state.ColorCycling = true;
        return 1;
    }

    /// <summary>The stop-cycle operation: stops one colour cycle and clears the cycling flag.</summary>
    /// <returns>1, or 0 when the slot is above 15</returns>
    // orig: sub_9B8D5 exe 0x953B5 matched (sub_33382 is the host's); tests: MovieOperationsTests
    // C: the flag is cleared although other cycles may still run, and the timer is left running
    public int StopColorCycleOperation()
    {
        var slot = Operand(1);
        if (slot > 0xF)
        {
            return 0;
        }
        _host.DisableColorCycle(slot);
        _state.ColorCycling = false;
        return 1;
    }

    /// <summary>Stops every colour cycle and the timer and clears the cycling flag.</summary>
    /// <returns>1</returns>
    // orig: sub_9B90D exe 0x953ED matched (sub_333C7 and sub_44347 are the host's); tests: MovieOperationsTests
    public int StopAllColorCycles()
    {
        _host.StopColorCycles();
        _host.StopTimer(_state.TimerHandle);
        _state.ColorCycling = false;
        return 1;
    }
}
