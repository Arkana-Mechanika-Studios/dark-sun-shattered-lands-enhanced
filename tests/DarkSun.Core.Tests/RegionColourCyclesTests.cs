using DarkSun.Core.World.Regions;

namespace DarkSun.Core.Tests;

/// <summary>The region's colour-cycle block (exe 0x62A71); the original has no cases for it, so the expectations are read from the matched C.</summary>
public sealed class RegionColourCyclesTests
{
    [Fact]
    public void AResourceFillsTheBlockAndSplitsIntoTwoCycles()
    {
        var cycles = new RegionColourCycles();

        cycles.Read([16, 8, 30, 64, 4, 255]);

        Assert.Equal(new ColourCycle(16, 8, 30), cycles.Cycle(0));
        Assert.Equal(new ColourCycle(64, 4, 255), cycles.Cycle(1));
    }

    [Fact]
    public void AMissingResourceClearsTheBlock()
    {
        var cycles = new RegionColourCycles();
        cycles.Read(Enumerable.Repeat((byte)7, RegionColourCycles.BlockSize).ToArray());

        cycles.Read(null);

        Assert.All(cycles.Block, b => Assert.Equal(0, b));
        Assert.Equal(RegionColourCycles.BlockSize, cycles.Block.Length);
    }

    [Fact]
    public void AShortResourceLeavesTheRestOfTheBlockAsItWas()
    {
        var cycles = new RegionColourCycles();
        cycles.Read(Enumerable.Repeat((byte)7, RegionColourCycles.BlockSize).ToArray());

        cycles.Read([1, 2, 3]);

        Assert.Equal([1, 2, 3, 7, 7, 7], cycles.Block.Take(6));
    }

    [Fact]
    public void ALongResourceIsCutAtTheBlock()
    {
        var cycles = new RegionColourCycles();

        cycles.Read(Enumerable.Range(1, 80).Select(i => (byte)i).ToArray());

        Assert.Equal(RegionColourCycles.BlockSize, cycles.Block.Length);
        Assert.Equal((byte)49, cycles.Block[^1]);
    }
    [Fact]
    public void TheRegionMusicSlotIsByteTwoFOfTheBlock()
    {
        // 3931:028C = the block at 3931:025D + 0x2F (the IDA listing of sub_6C5C1 shows the block is 3931:025D)
        var cycles = new RegionColourCycles();
        var resource = new byte[RegionColourCycles.BlockSize];
        resource[0x2F] = 18;

        cycles.Read(resource);

        Assert.Equal(0x28C - 0x25D, RegionColourCycles.MusicSlotAt);
        Assert.Equal((byte)18, cycles.MusicSlot);
        cycles.Read(null);
        Assert.Equal((byte)0, cycles.MusicSlot);
    }

    [Fact]
    public void TheEnginesMusicSlotIsTheDriversRegionMusicCell()
    {
        var music = new DarkSun.Core.World.MusicDriver();
        var engine = new DarkSun.Core.Audio.SoundEngine(new DarkSun.Core.Audio.SoundTable(), new SoundEngineTests.RecordingDevice(), music);

        music.RegionMusic = 23;
        Assert.Equal((byte)23, engine.MusicSlot);
        engine.MusicSlot = 9;
        Assert.Equal((byte)9, music.RegionMusic);
    }
}
