using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Host.Headless;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The playthrough services that map to ported functions the recordings do not exercise yet (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise it
/// writes NOT REPLAYABLE): each is called with the arguments of its original function and does what that function does.
/// </summary>
public sealed class PlaythroughServicesTests(ITestOutputHelper output)
{
    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private PlaythroughSession? Open()
    {
        var folder = GameDirectory.Locate();
        var path = Save();
        if (folder is null || path is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return null;
        }
        return PlaythroughSession.Open(folder, SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path))), 0, 1, new ClockSeed(0, false, false));
    }

    private static void Run(PlaythroughSession session, string service, params int[] words) =>
        PlaythroughServices.Run(session, new PlaythroughEvent("e", LockstepEventType.Service, 0, 0, EventInputs.None, 0, service, words));

    [Fact]
    public void TheStatisticsScreenOpensAndClosesForTheActorOfTheFifthWord()
    {
        if (Open() is not { } session)
        {
            return;
        }
        var screens = session.Game.World.Screens;
        Run(session, "statistics_open", 4, 0, 4, 0, 1);
        Assert.Equal(CharacterScreen.Statistics, screens.Open);
        Assert.Equal(1, screens.ActiveActor);
        Run(session, "statistics_close");
        Assert.Equal(CharacterScreen.None, screens.Open);
    }

    [Fact]
    public void AWorldRequestReachesTheDispatcherWithItsOperandsAsWords()
    {
        if (Open() is not { } session)
        {
            return;
        }
        var world = session.Game.World;
        Run(session, "world_request", 10, 0, 3, 0, 4, 0);          // kind 10: set the passable bit of tile (3, 4)
        Assert.NotEqual(0, world.Map![3, 4] & RegionGrid.Flag40);
        Run(session, "world_request", 11, 0, 3, 0, 4, 0);
        Assert.Equal(0, world.Map![3, 4] & RegionGrid.Flag40);
        Run(session, "world_request", 0, 0, 0, 0, 0, 0);          // kind 0 answers 0 and changes nothing
        Run(session, "world_request", 99, 0, 0, 0, 0, 0);
    }

    [Fact]
    public void TheTradeServicesOpenTheInventoryOfAnOwner()
    {
        if (Open() is not { } session)
        {
            return;
        }
        var world = session.Game.World;
        Run(session, "trade_open_inventory", 0);
        Assert.True(world.ItemTrade.InventoryFromTrade);
        Assert.Equal(CharacterScreen.Inventory, world.Screens.Open);
    }
}
