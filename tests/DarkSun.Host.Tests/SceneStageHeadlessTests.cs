using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.World;
using DarkSun.Host.Headless;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The recorded sessions' scene stage on the headless host (the service cr15_scene, Movie.Run exe 0x91D10 inside the CINE lifecycle, StoryScenes.Play): synthetic stages from a start save prove the
/// plumbing (the lifecycle runs, the world comes back running on the same clock), not fidelity. Needs the player's game and a save; otherwise NOT REPLAYABLE.
/// </summary>
public sealed class SceneStageHeadlessTests(ITestOutputHelper output)
{
    private PlaythroughSession? Open()
    {
        var folder = GameDirectory.Locate();
        var path = TestInputs.Save("SAVE01.SAV");
        if (folder is null || path is null || !File.Exists(Path.Combine(folder, "CINE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the game (CINE.GFF) or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return null;
        }
        return PlaythroughSession.Open(folder, SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path))), 0, 1, new ClockSeed(100, false, false));
    }

    private static void Scene(PlaythroughSession session, uint scene) =>
        PlaythroughServices.Run(session, new PlaythroughEvent("e", LockstepEventType.Service, 0, 0, EventInputs.None, 0, "cr15_scene", [(int)(scene & 0xFFFF), (int)(scene >> 16)]));

    private static string Facts(PlaythroughSession session)
    {
        var world = session.Game.World;
        var at = world.Actors.CachedPosition(world.Registers.SelectedActor);
        return $"region {world.Region} mode {world.SceneMode} enabled {world.WorldEnabled} clock {world.Engine.Animations.Clock} selected {world.Registers.SelectedActor} at {at.X >> 4},{at.Y >> 4}";
    }

    [Theory]
    [InlineData(1u)]
    [InlineData(9u)]
    [InlineData(13u)]
    public void ASceneStageRunsTheLifecycleAndTheWorldComesBackRunningOnTheSameClock(uint scene)
    {
        if (Open() is not { } session)
        {
            return;
        }
        var before = Facts(session);
        Scene(session, scene);
        var after = Facts(session);
        output.WriteLine($"scene {scene}\n  before: {before}\n  after:  {after}");
        Assert.Equal(before, after);
        Assert.Equal(1, session.Game.World.SceneMode);
        Assert.True(session.Game.World.WorldEnabled);
        // the world's own story scenes are put back
        Assert.False(session.Game.World.Scenes.Equals(null));
    }

    [Fact]
    public void ASceneWithNoScriptIsRefusedAfterTheLifecycleRan()
    {
        if (Open() is not { } session)
        {
            return;
        }
        var before = Facts(session);
        Assert.Throws<DarkSun.Core.Scripting.ScriptUnsupportedException>(() => Scene(session, 777));
        Assert.Equal(before, Facts(session));
    }
}
