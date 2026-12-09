using System.Text.Json;
using DarkSun.Host.Sdl;

namespace DarkSun.Host.Tests;

/// <summary>The settings file, the command line over it and the defaults under it (headless, temporary folders).</summary>
public sealed class HostSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dsun-settings-" + Guid.NewGuid().ToString("N"));

    public HostSettingsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    private string File_(string text)
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void TheDefaultsAreTodaysBehaviour()
    {
        var settings = new HostSettings();

        Assert.Equal(DisplayOptions.Default, settings.Display);
        Assert.Equal(4, settings.FrameTicks);
        Assert.True(settings.Smooth);
        Assert.False(settings.QuickSkip);
        Assert.False(settings.NoIntro);
        Assert.False(settings.SystemCursor);
        Assert.True(settings.Sound);
        Assert.True(settings.Music);
        Assert.Equal(100, settings.MusicVolume);
        Assert.Null(settings.Game);
        Assert.Equal(new DisplayOptions(false, 0, false, false, false), DisplayOptions.Default);
    }

    [Fact]
    public void NewGamesAreClassicUnlessTheFileOrTheCommandLineSaysFixed()
    {
        Assert.Equal(Core.GameplayMode.Classic, new HostSettings().NewGames);
        Assert.Contains("\"newGames\": \"classic\"", new HostSettings().ToJson());
        var warnings = new List<string>();
        var settings = HostSettings.Load(File_("""{ "newGames": "fixed" }"""), warnings);
        Assert.Empty(warnings);
        Assert.Equal(Core.GameplayMode.Fixed, settings.NewGames);
        Assert.Contains("\"newGames\": \"fixed\"", settings.ToJson());
        Assert.Equal(Core.GameplayMode.Classic, settings.Clone().ApplyArguments(["--classic"]).NewGames);
        Assert.Equal(Core.GameplayMode.Fixed, new HostSettings().ApplyArguments(["--fixed"]).NewGames);
        HostSettings.Load(File_("""{ "newGames": "patched" }"""), warnings);
        Assert.Contains(warnings, w => w.StartsWith("newGames", StringComparison.Ordinal));
    }

    [Fact]
    public void AMissingFileIsTheDefaultsWithoutWarnings()
    {
        var warnings = new List<string>();

        var settings = HostSettings.Load(Path.Combine(_folder, "none.json"), warnings);

        Assert.Empty(warnings);
        Assert.Equal(new HostSettings().ToJson(), settings.ToJson());
    }

    [Fact]
    public void TheFileOverridesTheDefaultsKeyByKey()
    {
        var path = File_("""{ "game": "C:/Games/DS", "fullscreen": true, "scale": 2, "integerScaling": true, "filter": "linear", "aspectCorrect": true, "frameTicks": 8, "smooth": false, "quickSkip": true, "noIntro": true, "systemCursor": true, "sound": false, "music": false, "musicVolume": 40, "futureKey": 1 }""");
        var warnings = new List<string>();

        var settings = HostSettings.Load(path, warnings);

        Assert.Empty(warnings);
        Assert.Equal("C:/Games/DS", settings.Game);
        Assert.Equal(new DisplayOptions(true, 2, true, true, true), settings.Display);
        Assert.Equal(8, settings.FrameTicks);
        Assert.False(settings.Smooth);
        Assert.True(settings.QuickSkip);
        Assert.True(settings.NoIntro);
        Assert.True(settings.SystemCursor);
        Assert.False(settings.Sound);
        Assert.False(settings.Music);
        Assert.Equal(40, settings.MusicVolume);
    }

    [Fact]
    public void AKeyTheFileLeavesOutKeepsItsDefault()
    {
        var settings = HostSettings.Load(File_("""{ "scale": "fit", "sound": false }"""), []);

        Assert.False(settings.Sound);
        Assert.Equal(4, settings.FrameTicks);
        Assert.True(settings.Music);
    }

    [Fact]
    public void TheCommandLineOverridesTheFile()
    {
        var path = File_("""{ "fullscreen": true, "scale": 3, "frameTicks": 8, "smooth": false, "noIntro": true, "sound": false }""");
        var resolved = HostSettings.Resolve(["--windowed", "--scale", "fit", "--frame-ticks", "2", "--smooth", "--intro", "--with-sound", "--no-music", "--filter", "linear"], path);

        Assert.False(resolved.Effective.Fullscreen);
        Assert.Equal(0, resolved.Effective.Scale);
        Assert.Equal(2, resolved.Effective.FrameTicks);
        Assert.True(resolved.Effective.Smooth);
        Assert.False(resolved.Effective.NoIntro);
        Assert.True(resolved.Effective.Sound);
        Assert.False(resolved.Effective.Music);
        Assert.True(resolved.Effective.Linear);
        // the file's level is untouched: the launcher edits and saves it without the one-off switches
        Assert.True(resolved.Stored.Fullscreen);
        Assert.Equal(3, resolved.Stored.Scale);
        Assert.Equal(8, resolved.Stored.FrameTicks);
        Assert.False(resolved.Stored.Linear);
    }

    [Fact]
    public void TheSwitchesThatExistedBeforeKeepTheirMeaning()
    {
        var settings = new HostSettings().ApplyArguments(["--frame-ticks", "1", "--no-smooth", "--quick-skip", "--no-intro", "--system-cursor"]);

        Assert.Equal(1, settings.FrameTicks);
        Assert.False(settings.Smooth);
        Assert.True(settings.QuickSkip);
        Assert.True(settings.NoIntro);
        Assert.True(settings.SystemCursor);
        // out-of-range and unreadable values behave as WorldFeel.Parse did: clamped, or left alone
        Assert.Equal(96, new HostSettings().ApplyArguments(["--frame-ticks", "500"]).FrameTicks);
        Assert.Equal(4, new HostSettings().ApplyArguments(["--frame-ticks", "many"]).FrameTicks);
    }

    [Fact]
    public void ALaterSwitchWinsAndAnUnreadableValueIsIgnored()
    {
        var settings = new HostSettings().ApplyArguments(["--fullscreen", "--windowed", "--scale", "9", "--filter", "cubic", "--scale", "3x"]);

        Assert.False(settings.Fullscreen);
        Assert.Equal(3, settings.Scale);
        Assert.False(settings.Linear);
    }

    [Fact]
    public void ABadValueIsNotedAndSkippedAndACorruptFileGivesTheDefaults()
    {
        var warnings = new List<string>();
        var settings = HostSettings.Load(File_("""{ "scale": 99, "fullscreen": "yes", "frameTicks": 6 }"""), warnings);

        Assert.Equal(2, warnings.Count);
        Assert.Equal(0, settings.Scale);
        Assert.False(settings.Fullscreen);
        Assert.Equal(6, settings.FrameTicks);

        warnings.Clear();
        var corrupt = HostSettings.Load(File_("{ not json"), warnings);

        Assert.Single(warnings);
        Assert.Equal(DisplayOptions.Default, corrupt.Display);
    }

    [Fact]
    public void SavingAndLoadingGivesTheSameSettings()
    {
        var settings = new HostSettings { Game = "C:/Games/Dark Sun", Fullscreen = true, Scale = 4, IntegerScaling = true, Linear = true, AspectCorrect = true, FrameTicks = 12, Smooth = false, QuickSkip = true, NoIntro = true, SystemCursor = true, Sound = false, Music = false, MusicVolume = 64 };
        var path = Path.Combine(_folder, "deep", "folder", "settings.json");

        Assert.True(settings.Save(path, out var error), error);
        var loaded = HostSettings.Load(path, []);

        Assert.Equal(settings.ToJson(), loaded.ToJson());
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(4, document.RootElement.GetProperty("scale").GetInt32());
        Assert.Equal("linear", document.RootElement.GetProperty("filter").GetString());
    }

    [Fact]
    public void TheSettingsPathComesFromTheSwitchThenTheEnvironmentThenBesideTheProgram()
    {
        Assert.Equal(Path.GetFullPath(Path.Combine(_folder, "a.json")), HostSettings.DefaultPath(["--settings", Path.Combine(_folder, "a.json")]));
        if (Environment.GetEnvironmentVariable(HostSettings.FileVariable) is null)
        {
            var program = Directory.CreateDirectory(Path.Combine(_folder, "program")).FullName;
            var legacy = Path.Combine(_folder, "old", "settings.json");
            Assert.Equal(Path.Combine(program, "settings.json"), HostSettings.DefaultPath(null, program, legacy));
            Assert.Empty(Directory.GetFiles(program));          // the write probe leaves nothing behind
        }
    }

    [Fact]
    public void ASettingsFileAtTheOldPlaceIsCopiedBesideTheProgramOnce()
    {
        if (Environment.GetEnvironmentVariable(HostSettings.FileVariable) is not null)
        {
            return;
        }
        var program = Directory.CreateDirectory(Path.Combine(_folder, "program")).FullName;
        var legacy = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "old")).FullName, "settings.json");
        File.WriteAllText(legacy, "{\"scale\": 2}");
        var beside = HostSettings.DefaultPath(null, program, legacy);
        Assert.Equal(Path.Combine(program, "settings.json"), beside);
        Assert.Equal("{\"scale\": 2}", File.ReadAllText(beside));
        File.WriteAllText(legacy, "{\"scale\": 4}");
        Assert.Equal(beside, HostSettings.DefaultPath(null, program, legacy));
        Assert.Equal("{\"scale\": 2}", File.ReadAllText(beside));   // the file beside the program wins from then on
    }

    [Fact]
    public void TheGameFolderComesFromTheSwitchFirstThenTheFile()
    {
        var other = Path.Combine(_folder, "other");
        Directory.CreateDirectory(other);

        Assert.Equal(Path.GetFullPath(other), HostSettings.LocateGame(other, "C:/does/not/matter"));
        Assert.Null(HostSettings.LocateGame(Path.Combine(_folder, "missing"), other));
        if (Environment.GetEnvironmentVariable("DSUN_GAME") is not { Length: > 0 })
        {
            Assert.Equal(other, HostSettings.LocateGame(null, other));
        }
    }

    [Fact]
    public void ReResolvingAfterTheLauncherKeepsTheCommandLineOverTheNewFileLevel()
    {
        var resolved = HostSettings.Resolve(["--no-sound"], File_("{}"));
        resolved.Stored.Fullscreen = true;
        resolved.Stored.Sound = true;

        var again = resolved.WithArguments(["--no-sound"]);

        Assert.True(again.Effective.Fullscreen);
        Assert.False(again.Effective.Sound);
    }

    [Fact]
    public void ModsAreOffByDefaultAndTheCommandLineListReplacesTheFiles()
    {
        Assert.Empty(new HostSettings().Mods);
        Assert.Null(new HostSettings().ModsFolder);

        var warnings = new List<string>();
        var stored = HostSettings.Load(File_("""{ "mods": ["Sprites", "Text"], "modsFolder": "my mods" }"""), warnings);
        Assert.Empty(warnings);
        Assert.Equal(["Sprites", "Text"], stored.Mods);
        Assert.Equal("my mods", stored.EffectiveModsFolder);

        Assert.Equal(["One", "Two"], stored.Clone().ApplyArguments(["--mod", "One", "--mod", "Two"]).Mods);
        Assert.Empty(stored.Clone().ApplyArguments(["--no-mods"]).Mods);
        Assert.Equal(["Three"], stored.Clone().ApplyArguments(["--no-mods", "--mod", "Three"]).Mods);
        Assert.Equal("other mods", stored.Clone().ApplyArguments(["--mods-folder", "other mods"]).ModsFolder);
        Assert.Equal(["Sprites", "Text"], stored.Mods);
    }

    [Fact]
    public void TheModListIsSavedAndABadOneIsNoted()
    {
        var settings = new HostSettings { Mods = ["B", "A"], ModsFolder = "mods folder" };
        var path = Path.Combine(_folder, "mods.json");
        Assert.True(settings.Save(path, out var error), error);

        var loaded = HostSettings.Load(path, []);
        Assert.Equal(["B", "A"], loaded.Mods);
        Assert.Equal(settings.ToJson(), loaded.ToJson());

        var warnings = new List<string>();
        var bad = HostSettings.Load(File_("""{ "mods": "Sprites" }"""), warnings);
        Assert.Empty(bad.Mods);
        Assert.Contains(warnings, w => w.StartsWith("mods:", StringComparison.Ordinal));
    }
}
