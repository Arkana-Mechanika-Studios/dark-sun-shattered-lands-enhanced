using DarkSun.Presentation;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>The colour cycles of the opened scene and the main loop's step on the timer's flag (sub_277F3, _main exe 0x1A935, sub_333FC).</summary>
public sealed class ColourCycleSessionTests(ITestOutputHelper output)
{
    [Fact]
    public void OpeningTheSceneStartsTheFourSceneCyclesAndTheTimerDrivesTheStep()
    {
        if (OriginalFrameReplayTests.OpenArena(output) is not var (game, gui, _))
        {
            return;
        }
        try
        {
            using (gui)
            {
                var slots = Enumerable.Range(0, 4).Select(i => (game.Cycles[i].First, game.Cycles[i].Count, game.Cycles[i].Reload)).ToArray();
                Assert.Equal(new (byte, byte, ushort)[] { (1, 5, 2), (6, 5, 2), (11, 5, 1), (240, 9, 2) }, slots);
                Assert.All(Enumerable.Range(0, 4), i => Assert.Equal((ushort)3, game.Cycles[i].Flags));
                var steps = 0;
                game.CycleDisplay = cycles =>
                {
                    steps++;
                    cycles.Tick(gui.Dac);
                };
                game.PumpColourCycles();
                Assert.Equal(0, steps);                                            // nothing is due before the 8th tick
                for (var tick = 0; tick < 8; tick++)
                {
                    game.Update.Tick();
                }
                Assert.True(game.Update.PaletteDue);
                game.PumpColourCycles();
                Assert.Equal(1, steps);
                Assert.False(game.Update.PaletteDue);
                Assert.Equal((ushort)1, game.Cycles[0].Counter);                  // the rate-2 slots have counted one pump
                Assert.Equal((ushort)1, game.Cycles[2].Counter);                  // the rate-1 slot has stepped and reloaded
            }
        }
        finally
        {
            SDL_Quit();
        }
    }
}
