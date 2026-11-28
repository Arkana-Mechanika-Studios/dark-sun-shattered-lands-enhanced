namespace DarkSun.Host.Sdl;

/// <summary>
/// How the world window feels, as the command line sets it: the real-time cadence of the world frames (the original's main loop has none of its own, see <see cref="FrameTicks"/>) and the
/// presentation-only smoothing of what the frames move (<see cref="WorldSmoothing"/>). Neither changes game logic, the 96 Hz clock or any replay.
/// </summary>
internal static class WorldFeel
{
    /// <summary>The ticks of the 96 Hz clock between two world frames when nothing is asked: 4, so 24 frames a second (a party step of 16 pixels takes 4 frames, 6 steps a second, 96 pixels a second).</summary>
    // orig: the pace the original was recorded walking at. _main (exe 0x1A93C) never waits, an actor's step delay (actor record byte +0x14, the animation state) is 0 for a walk and the animation pass
    // (Animate, sub_302D9 exe 0x256D9) steps once per pending tick (DS:1F7E), so the code caps a frame at one per tick (96 a second) and the rest is the machine's speed. The lockstep recordings
    // (oracle/contracts/playthrough, overland_playthrough) deliver 8 ticks per world frame, and in all of them the leader changes place by 4 pixels once per frame, every 8 ticks (the same 8 as
    // the palette-cycle flag DS:1194, set on every 8th tick); WorldPacingRecordingTests pins this default to them
    // C: a documented project decision (2026-11-02, --frame-ticks): the 8 is the recorder's delivery, not a measured speed of the game on a real machine (nothing in the code fixes one: the loop is free-running and capped only at one frame per tick, 24 steps
    // a second), so the pace is a feel choice. The display interpolates between frames (WorldSmoothing), so a frame rate below the display's is not a stutter. Chosen by the play-test of 2026-11-02 (the
    // user preferred 4, six steps a second, to 8 and to no smoothing), not by the original; --frame-ticks changes it
    public const int DefaultFrameTicks = 4;

    /// <summary>The ticks between two world frames in the recorded original-engine walks (<see cref="DefaultFrameTicks"/> before a later change): what WorldPacingRecordingTests pins.</summary>
    public const int RecordedFrameTicks = 8;

    /// <summary>The ticks between two world frames; 1 is the fastest the original could go.</summary>
    public static int FrameTicks { get; set; } = DefaultFrameTicks;

    /// <summary>Whether the positions of the actors and the scroll are interpolated between world frames for the display.</summary>
    public static bool Smooth { get; set; } = true;

    /// <summary>Reads --frame-ticks N (1 to 96) and --no-smooth; anything else is left alone.</summary>
    public static void Parse(string[] args)
    {
        var at = Array.IndexOf(args, "--frame-ticks");
        if (at >= 0 && at + 1 < args.Length && int.TryParse(args[at + 1], System.Globalization.CultureInfo.InvariantCulture, out var ticks))
        {
            FrameTicks = Math.Clamp(ticks, 1, GameSession.TicksPerSecond);
        }
        Smooth = !args.Contains("--no-smooth");
    }
}
