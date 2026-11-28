namespace DarkSun.Core.World;

/// <summary>Starting the world engine: the tables of actors and animations are emptied and the animation commands are switched on.</summary>
public sealed class WorldEngineInit(GameWorld world)
{
    /// <summary>The timer rate the engine asks the sound library for.</summary>
    public const int TimerRate = WorldUpdate.TicksPerSecond;

    /// <summary>
    /// Starts the engine unless it runs: switches the animation commands on, empties the draw cursor, the animation slot table and the
    /// actor table (every byte of every record FF), and starts the 96 Hz timer. 1 when it started, 0 when it was already running.
    /// </summary>
    // orig: sub_2DF36 exe 0x23336 (matched C, seg 1df3): the test and the set of DS:1F80 (the word must be exactly 1 to count as running), the
    // draws DS:57C8 and DS:57CA = 0, the 1,250 x 8 far allocation of the visible records (sub_3FAB2, DS:6690), the memsets of the animation slot
    // table DS:6450 (0x240 bytes, 0), the actor table DS:6694 (0x2800 bytes, FF), the dirty rectangle table 3E60:0000 (0x12C0 bytes, 0, then the
    // first word of each of its 300 records -1) and 124 bytes at DS:574C (0), and the AIL timer (sub_441CF, sub_443E2 at 0x60 Hz, sub_44301)
    // DIVERGENCE: the allocation, the dirty rectangle table (the whole view is redrawn), the 124 bytes at DS:574C (not read by any ported code)
    // and the timer (the host calls WorldUpdate.Tick at TimerRate) are not modelled, so the original's failure exit (the engine shut down
    // again by sub_2E244, answer 0) cannot occur; the animation cache is emptied whole, its selector tables too
    public int Run()
    {
        var animations = world.Engine.Animations;
        if (animations.CommandsEnabled)
        {
            return 0;
        }
        animations.CommandsEnabled = true;
        world.Resolver.Visible.ScanCursor = 0;
        animations.Cache?.Clear();
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            world.Actors.Fill(actor, byte.MaxValue);
        }
        return 1;
    }
}
