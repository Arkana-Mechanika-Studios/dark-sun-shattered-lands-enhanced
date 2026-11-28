using DarkSun.Core.Audio;
using DarkSun.Core.Cinematics;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The music cue (opcode 0x64, sub_993B0 exe 0x92BA0) and the sound cue (0x67, sub_9944E exe 0x92C3E) of the cinematic script, worked out by hand from the
/// original's code (no oracle capture holds them): the operand word after the opcode, the status test of the pending sequence, and the calls into the sound rules.
/// </summary>
public sealed class MovieSoundCueTests
{
    private const int Slot = 7;
    private const int Loaded = 61;

    private static (CinemaKit Kit, Movie Movie, SoundEngine Engine, SoundEngineTests.RecordingDevice Device) Player(params int[] words)
    {
        var kit = new CinemaKit().WithScript(words);
        var device = new SoundEngineTests.RecordingDevice();
        var music = new MusicDriver();
        // the three-byte rows of DS:1675: the limit and the flags; only slot 7's row is given, with the start bit
        var rows = new byte[3 * (Slot + 1)];
        rows[3 * Slot] = 34;
        rows[3 * Slot + 1] = 4;
        music.TrackLimits = rows;
        var engine = new SoundEngine(new SoundTable(), device, music) { MusicVolume = 90 };
        engine.Info.Flags = 1;
        foreach (var id in new[] { 6, 8 })
        {
            engine.Table[id].Kind = SoundKind.Sample;
            engine.Table[id].Descriptor.Block = 0xFFFF;
            engine.Table[id].Descriptor.Priority = 1;
        }
        return (kit, new Movie(kit.State, kit.Host, engine), engine, device);
    }

    [Fact]
    public void TheMusicCueStartsTheMusicOfItsOperandWhenNothingIsPlaying()
    {
        var (kit, movie, engine, device) = Player(0x6404, Slot);
        Assert.Equal(1, movie.StartMusicCue());
        // the status asked is the pending handle's (none: -1); the music is loaded and started, the volume reaching the sequence that was active
        Assert.Equal(["status -1", "load music 7", $"start sequence {Loaded}", "sequence volume -1 90 0"], device.Calls);
        Assert.Equal(Slot, kit.State.MusicCue);
        Assert.Equal((short)Loaded, engine.ActiveSequence);
    }

    [Fact]
    public void ThePendingSequenceIsTheOneWhoseStatusDecides()
    {
        var (_, movie, engine, device) = Player(0x6404, Slot);
        engine.PendingHandle = 55;
        device.SequenceStatuses[55] = SoundEngine.SequencePlaying;
        Assert.Equal(1, movie.StartMusicCue());
        Assert.Equal(["status 55"], device.Calls);

        // any other status starts the music: free (0) or done (2)
        device.Calls.Clear();
        device.SequenceStatuses[55] = 2;
        movie.StartMusicCue();
        Assert.Equal("load music 7", device.Calls[1]);
    }

    [Fact]
    public void TheSoundCuePlaysTheLowByteOfItsOperandAtTheDefaultVolumeAndBalance()
    {
        var (kit, movie, engine, device) = Player(0x6704, 0x0106);
        Assert.Equal(1, movie.PlaySoundCue());
        Assert.Contains("load sound 6", device.Calls);
        Assert.Equal((byte)6, engine.LoadedSound);
        Assert.Equal(0x0106, kit.State.SoundCue);
    }

    [Fact]
    public void TheCuesNeedTheSoundRulesThePlayerWasGiven()
    {
        var kit = new CinemaKit().WithScript(0x6404, Slot);
        Assert.Throws<InvalidOperationException>(() => kit.Movie.StartMusicCue());
        Assert.Throws<InvalidOperationException>(() => kit.Movie.PlaySoundCue());
    }

    [Fact]
    public void TheOperationTableCallsThem()
    {
        var (kit, movie, _, device) = Player(0x6404, Slot);
        MovieOperations.Install(movie, kit.Transition, kit.MovieTransition, kit.Scene);
        Assert.Equal(1, movie.Operations[0x64]!.Value.Handler());
        Assert.Contains("load music 7", device.Calls);
        Assert.Equal(1, movie.Operations[0x67]!.Value.Handler());
    }
}
