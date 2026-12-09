using DarkSun.Core;

namespace DarkSun.Persistence.Tests;

/// <summary>The mode file beside a saved game (<see cref="SavedGameplayMode"/>), in a temporary folder.</summary>
public sealed class SavedGameplayModeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dsun-mode-" + Guid.NewGuid().ToString("N"));

    public SavedGameplayModeTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void ASaveWithoutAModeFileIsClassicAndAFixedGameGetsOneThatAClassicSaveRemoves()
    {
        var save = Path.Combine(_folder, "SAVE01.SAV");
        Assert.Equal(Path.Combine(_folder, "SAVE01.MODE"), SavedGameplayMode.PathOf(save));
        Assert.Equal(GameplayMode.Classic, SavedGameplayMode.Read(save));

        Assert.True(SavedGameplayMode.Write(save, GameplayMode.Fixed));
        Assert.True(File.Exists(SavedGameplayMode.PathOf(save)));
        Assert.Equal(GameplayMode.Fixed, SavedGameplayMode.Read(save));

        // the slot saved over by a Classic game loses the file
        Assert.True(SavedGameplayMode.Write(save, GameplayMode.Classic));
        Assert.False(File.Exists(SavedGameplayMode.PathOf(save)));
        Assert.Equal(GameplayMode.Classic, SavedGameplayMode.Read(save));

        // anything but "fixed" is Classic
        File.WriteAllText(SavedGameplayMode.PathOf(save), "patched");
        Assert.Equal(GameplayMode.Classic, SavedGameplayMode.Read(save));
        File.WriteAllText(SavedGameplayMode.PathOf(save), " FIXED\r\n");
        Assert.Equal(GameplayMode.Fixed, SavedGameplayMode.Read(save));
    }
}
