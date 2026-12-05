using DarkSun.Host.Sdl;

namespace DarkSun.Host.Tests;

/// <summary>The launcher's form (headless) and the game-folder check.</summary>
public sealed class LauncherTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dsun-launcher-" + Guid.NewGuid().ToString("N"));

    public LauncherTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    private string MakeGame(params string[] leave)
    {
        var game = Path.Combine(_folder, "game" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(game);
        foreach (var name in GameFolder.RequiredFiles.Except(leave))
        {
            File.WriteAllBytes(Path.Combine(game, name), [0]);
        }
        return game;
    }

    private static void ClickItem(LauncherForm form, string id)
    {
        var item = form.Items.Single(i => i.Id == id);
        form.Click(item.X + item.W / 2, item.Y + item.H / 2);
    }

    [Fact]
    public void PlayStoresAFolderThatCameFromTheEnvironmentRatherThanTheFile()
    {
        // the play-test: the folder was pre-filled from dsun.local.json, Play closed the launcher and the game never started
        var game = MakeGame();
        var settings = new HostSettings();
        var form = new LauncherForm(settings, "settings.json", () => null, () => null, game);

        Assert.Null(settings.Game);
        ClickItem(form, "play");

        Assert.Equal(LauncherResult.Play, form.Result);
        Assert.Equal(Path.GetFullPath(game), settings.Game);
    }

    [Fact]
    public void TheSoundPageTakesOnlyARomFolderThatHoldsAPairAndDefaultGoesBack()
    {
        // Change... (or Ctrl+V on the Sound page) takes a folder with a control and a PCM ROM, and refuses any other
        var roms = Path.Combine(_folder, "roms");
        var empty = Path.Combine(_folder, "empty");
        Directory.CreateDirectory(Path.Combine(roms, "MT32"));
        Directory.CreateDirectory(empty);
        File.WriteAllBytes(Path.Combine(roms, "MT32", "MT32_CONTROL.ROM"), []);
        File.WriteAllBytes(Path.Combine(roms, "MT32", "MT32_PCM.ROM"), []);
        var settings = new HostSettings();
        string? picked = empty;
        var form = new LauncherForm(settings, "settings.json", () => null, () => $" \"{roms}\" ", null, browseRoms: () => picked);
        form.SelectTab(LauncherTab.Sound);

        ClickItem(form, "roms-browse");
        Assert.Null(settings.Mt32Roms);
        Assert.Contains(empty, form.RomMessage);

        picked = roms;
        ClickItem(form, "roms-browse");
        Assert.Equal(Path.GetFullPath(roms), settings.Mt32Roms);
        Assert.Null(form.RomMessage);
        Assert.Equal("MT-32", form.Roms!.Module);

        ClickItem(form, "roms-default");
        Assert.Null(settings.Mt32Roms);

        form.Key('v', 0x0040);
        Assert.Equal(Path.GetFullPath(roms), settings.Mt32Roms);
    }

    [Fact]
    public void AnotherBuildOfTheExecutableIsFoundButNamedAsNotTheOneTheProgramReads()
    {
        // a player report (2026-12): creation and the world did not work; the program reads its tables out of DSUN.EXE at the places of one build, so another build is told apart
        var game = MakeGame();
        var form = new LauncherForm(new HostSettings(), "settings.json", () => null, () => null, game);

        Assert.True(form.FolderValid);
        Assert.False(form.ExecutableSupported);
        Assert.Equal(LauncherForm.UnsupportedExecutable, form.Message);
        var line = GameFolder.ExecutableLine(game);
        Assert.Contains("DSUN.EXE 1 bytes", line);
        Assert.Contains(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(new byte[] { 0 })), line);
        Assert.Contains("NOT the build", line);
        Assert.Equal("Game: no readable DSUN.EXE", GameFolder.ExecutableLine(Path.Combine(_folder, "nope")));
        Assert.Null(GameFolder.ExecutableSha256(null));
    }

    [Fact]
    public void AFolderWithTheGamesFilesIsValidAndOneWithoutThemNamesWhatIsMissing()
    {
        Assert.True(GameFolder.IsValid(MakeGame()));
        var partial = MakeGame("RESOURCE.GFF", "DSUN.EXE");

        Assert.False(GameFolder.IsValid(partial));
        Assert.Equal(["DSUN.EXE", "RESOURCE.GFF"], GameFolder.Missing(partial));
        Assert.Contains("DSUN.EXE", GameFolder.Describe(partial));
        Assert.Equal("", GameFolder.Describe(MakeGame()));
        Assert.Equal(GameFolder.RequiredFiles, GameFolder.Missing(Path.Combine(_folder, "nope")));
        Assert.Equal(GameFolder.RequiredFiles, GameFolder.Missing(null));
        Assert.Contains("does not exist", GameFolder.Describe(Path.Combine(_folder, "nope")));
        Assert.Contains("No game folder", GameFolder.Describe(" "));
    }

    [Fact]
    public void PlayNeedsAValidFolderAndQuitDoesNot()
    {
        var form = new LauncherForm(new HostSettings(), "settings.json", () => null, () => null, null);

        ClickItem(form, "play");
        form.Key(13, 0);
        Assert.Null(form.Result);
        Assert.False(form.FolderValid);

        form.SetFolder(MakeGame("GPLDATA.GFF"));
        form.Key(13, 0);
        Assert.Null(form.Result);

        form.SetFolder(MakeGame());
        ClickItem(form, "play");
        Assert.Equal(LauncherResult.Play, form.Result);
        Assert.NotNull(form.Settings.Game);

        var quit = new LauncherForm(new HostSettings(), "settings.json", () => null, () => null, null);
        quit.Key(27, 0);
        Assert.Equal(LauncherResult.Quit, quit.Result);
    }

    [Fact]
    public void AnInvalidFolderIsShownButNotStoredAndTheMessageSaysWhy()
    {
        var settings = new HostSettings();
        var form = new LauncherForm(settings, "settings.json", () => null, () => null, null);
        var partial = MakeGame("SEGOBJEX.GFF");

        form.SetFolder(partial);

        Assert.Equal(partial, form.Folder);
        Assert.Null(settings.Game);
        Assert.Contains("SEGOBJEX.GFF", form.Message);
    }

    [Fact]
    public void BrowseAndPasteTakeAFolderAndTheClipboardMayQuoteIt()
    {
        var chosen = MakeGame();
        var pasted = MakeGame();
        var form = new LauncherForm(new HostSettings(), "settings.json", () => chosen, () => $"  \"{pasted}\"  ", null);

        ClickItem(form, "browse");
        Assert.Equal(Path.GetFullPath(chosen), form.Settings.Game);

        form.Key('v', 0x40);                                   // Ctrl+V
        Assert.Equal(Path.GetFullPath(pasted), form.Settings.Game);

        form.Key('v', 0);                                      // a plain v does nothing
        ClickItem(form, "paste");
        Assert.True(form.FolderValid);
    }

    [Fact]
    public void ACancelledPickerLeavesTheFolderAlone()
    {
        var game = MakeGame();
        var form = new LauncherForm(new HostSettings { Game = game }, "settings.json", () => null, () => null, null);

        ClickItem(form, "browse");

        Assert.Equal(game, form.Folder);
        Assert.Equal(game, form.Settings.Game);
    }

    [Fact]
    public void ClicksOutsideEveryItemAndOnADisabledPlayDoNothing()
    {
        var settings = new HostSettings();
        var form = new LauncherForm(settings, "settings.json", () => null, () => null, null);

        form.Click(0, 0);
        form.Click(LauncherForm.Width - 1, LauncherForm.Height - 1);

        Assert.Equal(new HostSettings().ToJson(), settings.ToJson());
        Assert.Null(form.Result);
    }

    [Fact]
    public void TheFormDrawsAndTheHoverChangesAnItemsColour()
    {
        var form = new LauncherForm(new HostSettings(), "C:/some/settings.json", () => null, () => null, MakeGame());
        var plain = new uint[LauncherForm.Width * LauncherForm.Height];
        var hovered = new uint[plain.Length];
        form.Draw(plain);
        var item = form.Items.Single(i => i.Id == "fullscreen");
        form.Move(item.X + 3, item.Y + 3);
        form.Draw(hovered);
        var (px, py) = (item.X + item.W / 2, item.Y + 6);

        Assert.True(plain.Distinct().Count() > 4);
        Assert.NotEqual(plain[py * LauncherForm.Width + px], hovered[py * LauncherForm.Width + px]);
        Assert.Equal(plain[2], hovered[2]);
    }
}
