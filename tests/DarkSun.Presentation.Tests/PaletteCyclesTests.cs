namespace DarkSun.Presentation.Tests;

/// <summary>The cinematic palette-cycle table's enable, disable, stop-all, start and stop (sub_3335E exe 0x2875E, sub_33382 exe 0x28782, sub_333C7 exe 0x287C7, sub_33307 exe 0x28707, sub_3333F exe 0x2873F), worked out by hand from the symbolic assembly.</summary>
public sealed class PaletteCyclesTests
{
    private static PaletteCycles Defined(params int[] slots)
    {
        var cycles = new PaletteCycles();
        foreach (var slot in slots)
        {
            cycles[slot] = new PaletteCycleSlot { Flags = PaletteCycles.Defined, Counter = 3, Reload = 3, First = 10, Count = 20 };
        }
        return cycles;
    }

    [Fact]
    public void EnableStartsADefinedSlotAndLeavesAnUndefinedOneAlone()
    {
        var cycles = Defined(2);
        cycles.Enable(2);
        cycles.Enable(5);
        Assert.Equal((ushort)3, cycles[2].Flags);
        Assert.Equal((ushort)0, cycles[5].Flags);
        Assert.Equal(((ushort)3, (byte)10, (byte)20), (cycles[2].Counter, cycles[2].First, cycles[2].Count));    // the rest of the slot is untouched
    }

    [Fact]
    public void DisableStopsADefinedSlotKeepsItsDefinitionAndLeavesAnUndefinedOneAlone()
    {
        var cycles = Defined(2);
        cycles.Enable(2);
        cycles[7] = new PaletteCycleSlot { Flags = PaletteCycles.Running };       // running but not defined: cannot happen through the define routine
        cycles.Disable(2);
        cycles.Disable(7);
        Assert.Equal(PaletteCycles.Defined, cycles[2].Flags);
        Assert.Equal(PaletteCycles.Running, cycles[7].Flags);
        cycles.Enable(2);
        Assert.Equal((ushort)3, cycles[2].Flags);                                  // it can be started again
    }

    [Fact]
    public void StopAllClearsTheRunningBitOfEveryPhysicalSlotDefinedOrNot()
    {
        var cycles = Defined(0, 4, 15);
        cycles.Enable(0);
        cycles.Enable(4);
        cycles[9] = new PaletteCycleSlot { Flags = 0xFFFF };
        cycles.StopAll();
        Assert.Equal(PaletteCycles.Defined, cycles[0].Flags);
        Assert.Equal(PaletteCycles.Defined, cycles[4].Flags);
        Assert.Equal(PaletteCycles.Defined, cycles[15].Flags);
        Assert.Equal((ushort)0xFFFE, cycles[9].Flags);
    }

    [Fact]
    public void TheSlotArgumentIsABytePastTheTableThrows()
    {
        var cycles = Defined(1);
        cycles.Enable(0x101);                                                     // the low byte is 1
        Assert.Equal((ushort)3, cycles[1].Flags);
        Assert.Throws<IndexOutOfRangeException>(() => cycles.Enable(16));
    }

    [Fact]
    public void StartDefinesTheRangeAndTheRateAndRunsTheSlot()
    {
        var cycles = new PaletteCycles();
        cycles[4] = new PaletteCycleSlot { Flags = 0xFFFF, Counter = 9, Reload = 8, First = 1, Count = 2 };
        cycles.Start(4, 0xB0, 0xBF, 6);
        var slot = cycles[4];
        Assert.Equal((ushort)3, slot.Flags);
        Assert.Equal(((byte)0xB0, (byte)0xBF), (slot.First, slot.Count));
        Assert.Equal(((ushort)6, (ushort)6), (slot.Counter, slot.Reload));        // the rate is both the count to the first step and the reload
        Assert.Equal((ushort)0, cycles[3].Flags);                                  // the neighbours are untouched
        Assert.Equal((ushort)0, cycles[5].Flags);
    }

    [Fact]
    public void StopForgetsTheDefinitionSoEnableCannotRestartIt()
    {
        var cycles = new PaletteCycles();
        cycles.Start(2, 10, 20, 3);
        cycles.Stop(2);
        Assert.Equal((ushort)0, cycles[2].Flags);
        Assert.Equal(((byte)10, (byte)20), (cycles[2].First, cycles[2].Count));    // only the flags word is cleared
        cycles.Enable(2);
        Assert.Equal((ushort)0, cycles[2].Flags);
        cycles.Start(2, 10, 20, 3);                                                // a new start brings it back
        Assert.Equal((ushort)3, cycles[2].Flags);
    }

    [Fact]
    public void StopClearsTheFlagsOfAnUndefinedSlotToo()
    {
        var cycles = new PaletteCycles();
        cycles[9] = new PaletteCycleSlot { Flags = 0xFFFF };
        cycles.Stop(9);
        Assert.Equal((ushort)0, cycles[9].Flags);
        Assert.Throws<IndexOutOfRangeException>(() => cycles.Start(16, 0, 1, 1));
    }

    private sealed class Registers : IFadePalette
    {
        public (byte Red, byte Green, byte Blue)[] Colours { get; } = Enumerable.Range(0, 256).Select(i => ((byte)i, (byte)(i + 1), (byte)(i + 2))).ToArray();

        public int Waits { get; private set; }

        public (byte Red, byte Green, byte Blue) Read(int index) => Colours[index & 0xFF];

        public void Write(int index, byte red, byte green, byte blue) => Colours[index] = (red, green, blue);

        public void WaitRetrace() => Waits++;
    }

    [Fact]
    public void ATickRotatesTheRangeUpByOneWhenTheCountReachesZero()
    {
        var cycles = new PaletteCycles();
        var registers = new Registers();
        cycles.Start(2, 11, 5, 2);

        cycles.Tick(registers);
        Assert.Equal(((byte)11, (byte)12, (byte)13), registers.Colours[11]);       // the first tick only counts down (2 -> 1)
        cycles.Tick(registers);

        Assert.Equal([15, 11, 12, 13, 14], Enumerable.Range(11, 5).Select(i => (int)registers.Colours[i].Red));    // the last entry is now the first
        Assert.Equal((byte)16, registers.Colours[16].Red);
        Assert.Equal((ushort)2, cycles[2].Counter);                                // reloaded
    }

    [Fact]
    public void ATickSkipsStoppedAndUndefinedSlotsAndWaitsForTheRetraceOnlyOnRequest()
    {
        var cycles = new PaletteCycles();
        var registers = new Registers();
        cycles.Start(0, 1, 3, 1);
        cycles.Start(1, 20, 3, 1);
        cycles.Stop(1);
        cycles[2] = new PaletteCycleSlot { Flags = PaletteCycles.Running, Counter = 1, Reload = 1, First = 30, Count = 3 };    // running but not defined

        cycles.Tick(registers);

        Assert.Equal([3, 1, 2], Enumerable.Range(1, 3).Select(i => (int)registers.Colours[i].Red));
        Assert.Equal((byte)20, registers.Colours[20].Red);
        Assert.Equal((byte)30, registers.Colours[30].Red);
        Assert.Equal(0, registers.Waits);

        cycles.WaitForRetrace = true;
        cycles.Tick(registers);
        Assert.Equal(1, registers.Waits);
    }

    [Fact]
    public void ARangeThatEndsPastTheLastColourWrapsLikeTheRegisters()
    {
        var cycles = new PaletteCycles();
        var registers = new Registers();
        cycles.Start(0, 254, 4, 1);

        cycles.Tick(registers);

        Assert.Equal([1, 254, 255, 0], new[] { 254, 255, 0, 1 }.Select(i => (int)registers.Colours[i].Red));
    }
}
