namespace DarkSun.Content.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GameDirectoryCollection
{
    public const string Name = "the chosen game folder (process-wide)";
}

/// <summary>
/// The game folder a running program chose (the launcher's) is the one every reader finds: a player's machine has neither DSUN_GAME nor dsun.local.json, and 0.9.1's
/// creation screen and interface text found no game there.
/// </summary>
[Collection(GameDirectoryCollection.Name)]
public sealed class GameDirectoryTests
{
    [Fact]
    public void TheChosenFolderComesBeforeTheEnvironmentAndTheLocalSettings()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "chosen-game-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var before = GameDirectory.Chosen;
        try
        {
            GameDirectory.Chosen = folder;
            Assert.Equal(folder, GameDirectory.Locate());
        }
        finally
        {
            GameDirectory.Chosen = before;
            Directory.Delete(folder);
        }
    }

    [Fact]
    public void AChosenFolderThatIsGoneIsPassedOver()
    {
        var before = GameDirectory.Chosen;
        try
        {
            GameDirectory.Chosen = null;
            var located = GameDirectory.Locate();
            GameDirectory.Chosen = Path.Combine(AppContext.BaseDirectory, "no-such-game-" + Guid.NewGuid().ToString("N"));
            Assert.Equal(located, GameDirectory.Locate());
        }
        finally
        {
            GameDirectory.Chosen = before;
        }
    }
}
