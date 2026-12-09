using System.Globalization;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>What the player chose in the launcher.</summary>
internal enum LauncherResult
{
    Quit,
    Play,
}

/// <summary>The pages of the settings card.</summary>
internal enum LauncherTab
{
    General,
    Sound,
    Advanced,
    Mods,
}

/// <summary>How an item of the form looks and behaves.</summary>
internal enum LauncherKind
{
    /// <summary>A plate with a centred label.</summary>
    Button,

    /// <summary>A plate with a label at the left and the setting's value at the right.</summary>
    Row,

    /// <summary>A line of text that opens a file.</summary>
    Link,

    /// <summary>A tab of the settings card.</summary>
    Tab,

    /// <summary>The large red Play plate.</summary>
    Play,
}

/// <summary>
/// The launcher's form: a 1280 x 720 picture with the title, a card of news and notices, and the settings card with its General, Sound, Advanced and Mods pages. It edits a
/// <see cref="HostSettings"/> (the file's level); the window loop is <see cref="Launcher"/>, the drawing is in <c>LauncherForm.Draw.cs</c>. No SDL here, so the tests drive it.
/// </summary>
// DIVERGENCE: not in the original (the DOS game had no launcher; SOUND.CFG and the command line were set by hand); the layout is adapted from the same studio's earlier launcher (GPL-3.0)
internal sealed partial class LauncherForm
{
    public const int Width = 1280;
    public const int Height = 720;

    // the cards and buttons (the picture's pixels)
    internal static readonly LauncherRect LeftCard = new(48, 156, 560, 508);
    internal static readonly LauncherRect SettingsCard = new(640, 40, 592, 520);
    private const int ContentX = 672;
    private const int ContentWidth = 528;
    private const int ColumnWidth = 260;
    private const int SecondColumnX = ContentX + ContentWidth - ColumnWidth;
    private const int RowHeight = 38;

    private static readonly int[] s_frameTicks = [1, 2, 3, 4, 6, 8, 12, 24];
    private static readonly int[] s_scales = [0, 1, 2, 3, 4, 6];
    private static readonly MusicDevice[] s_devices = [MusicDevice.Auto, MusicDevice.Mt32, MusicDevice.GeneralMidi, MusicDevice.Fm];

    private readonly Func<string?> _browse;
    private readonly Func<string?> _browseRoms;
    private readonly Func<string?> _clipboard;
    private readonly LauncherContext _context;
    private readonly List<Item> _items = [];
    private Item? _hover;
    private Item? _pressed;
    private bool _busy;

    /// <summary>
    /// A clickable rectangle of the form (<see cref="Tab"/>: the page of the settings card it lives on, null for every page; <see cref="Shown"/>: whether it is there now, null = always).
    /// </summary>
    internal sealed record Item(string Id, int X, int Y, int W, int H, LauncherKind Kind, LauncherTab? Tab, Func<string> Label, Func<string?> Value, Action Click, Func<bool> Enabled,
        Func<bool>? Shown = null)
    {
        public bool Contains(int x, int y) => x >= X && x < X + W && y >= Y && y < Y + H;

        public LauncherRect Bounds => new(X, Y, W, H);
    }

    /// <param name="settings">the file's level of settings; the form edits it</param>
    /// <param name="path">where the settings are saved (shown on the Advanced page)</param>
    /// <param name="browse">opens a folder picker and answers the chosen folder or null</param>
    /// <param name="clipboard">the clipboard's text</param>
    /// <param name="initialFolder">the folder to start from (the one found by the environment or dsun.local.json when the file names none)</param>
    /// <param name="context">the version, release notes and guide beside the program (default: none)</param>
    /// <param name="browseRoms">opens a folder picker for the MT-32 ROM folder (default: none)</param>
    public LauncherForm(HostSettings settings, string path, Func<string?> browse, Func<string?> clipboard, string? initialFolder, LauncherContext? context = null,
        Func<string?>? browseRoms = null)
    {
        Settings = settings;
        SettingsPath = path;
        _browse = browse;
        _browseRoms = browseRoms ?? (() => null);
        _clipboard = clipboard;
        _context = context ?? LauncherContext.None;
        Folder = settings.Game ?? initialFolder;
        Build();
    }

    public HostSettings Settings { get; }

    public string SettingsPath { get; }

    /// <summary>The folder shown (possibly not valid).</summary>
    public string? Folder { get; private set; }

    /// <summary>Set when the player pressed Play, Save and quit or Esc.</summary>
    public LauncherResult? Result { get; private set; }

    /// <summary>Whether the settings are to be saved on the way out (Play, and Save and quit).</summary>
    public bool SaveRequested { get; private set; }

    /// <summary>The page of the settings card shown.</summary>
    public LauncherTab CurrentTab { get; private set; }

    /// <summary>Whether something changed since the last <see cref="Draw"/> (the window loop draws a changed form at once and an unchanged one now and then).</summary>
    public bool NeedsDraw { get; private set; } = true;

    /// <summary>A line under the folder: the problem with it, or what was found.</summary>
    public string Message => Folder is null ? "Choose the folder the game is installed in." : GameFolder.Describe(Folder) is { Length: > 0 } problem ? problem
        : !ExecutableSupported ? UnsupportedExecutable : "Game files found.";

    /// <summary>The line for a game folder whose DSUN.EXE is another build than the one the program reads (Play still starts it).</summary>
    internal const string UnsupportedExecutable = "This DSUN.EXE is not the version 1.10 this program reads: the game will not play properly.";

    public bool FolderValid => GameFolder.IsValid(Folder);

    /// <summary>Whether the shown folder's DSUN.EXE is the build the program reads (<see cref="GameFolder.ExecutableSupported"/>).</summary>
    public bool ExecutableSupported => GameFolder.ExecutableSupported(Folder);

    /// <summary>The items that can be clicked now: the ones of the page shown and those every page has.</summary>
    public IReadOnlyList<Item> Items => [.. _items.Where(Visible)];

    /// <summary>Every item of every page.</summary>
    public IReadOnlyList<Item> AllItems => _items;

    private bool Visible(Item item) => (item.Tab is null || item.Tab == CurrentTab) && (item.Shown?.Invoke() ?? true);

    /// <summary>Takes a folder; the setting is only changed for a folder that holds the game.</summary>
    public void SetFolder(string? text)
    {
        var folder = text?.Trim().Trim('"');
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }
        Folder = folder;
        NeedsDraw = true;
        if (GameFolder.IsValid(folder))
        {
            Settings.Game = Path.GetFullPath(folder);
        }
    }

    /// <summary>The ROM folder the game will use: the one chosen, else the default (<see cref="Mt32Roms.Folder"/>).</summary>
    public string RomFolder => Mt32Roms.Folder(Settings.Mt32Roms);

    /// <summary>The MT-32 (or CM-32L) ROM pair in <see cref="RomFolder"/>, or null.</summary>
    public Mt32RomFiles? Roms => Mt32Roms.Find(RomFolder, out _);

    /// <summary>The line under the ROM folder after a choice that was refused, else null.</summary>
    public string? RomMessage { get; private set; }

    /// <summary>Takes a ROM folder; the setting is only changed for a folder that holds an MT-32 or CM-32L ROM pair.</summary>
    public void SetRomFolder(string? text)
    {
        var folder = text?.Trim().Trim('"');
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }
        NeedsDraw = true;
        if (Mt32Roms.Find(folder, out _) is null)
        {
            RomMessage = $"No MT-32 or CM-32L ROM files in {folder}.";
            return;
        }
        RomMessage = null;
        Settings.Mt32Roms = Path.GetFullPath(folder);
    }

    /// <summary>Goes back to the default ROM folder (MT32_ROMS beside the program).</summary>
    public void DefaultRomFolder()
    {
        Settings.Mt32Roms = null;
        RomMessage = null;
        NeedsDraw = true;
    }

    public void SelectTab(LauncherTab tab)
    {
        CurrentTab = tab;
        _hover = null;
        _pressed = null;
        NeedsDraw = true;
    }

    public void Play()
    {
        if (FolderValid)
        {
            // the shown folder may come from the environment or dsun.local.json, not the file: store it, the game starts from Settings.Game
            Settings.Game = Path.GetFullPath(Folder!);
            SaveRequested = true;
            Result = LauncherResult.Play;
        }
    }

    /// <summary>Leaves without playing; the settings are saved (Save and quit).</summary>
    public void SaveAndQuit()
    {
        SaveRequested = true;
        Result = LauncherResult.Quit;
    }

    /// <summary>Leaves without playing and without saving (Esc, the window's close button).</summary>
    public void Quit() => Result = LauncherResult.Quit;

    public void Move(int x, int y)
    {
        var item = Items.FirstOrDefault(i => i.Contains(x, y));
        if (!ReferenceEquals(item, _hover))
        {
            _hover = item;
            NeedsDraw = true;
        }
    }

    /// <summary>The item under the pointer, or null.</summary>
    internal Item? Hovered => _hover;

    /// <summary>The item the left button went down on and has not come up from yet, or null.</summary>
    internal Item? Pressed => _pressed;

    /// <summary>The left button goes down: the item under it looks pressed until the button comes up.</summary>
    public void Down(int x, int y)
    {
        _pressed = _busy ? null : Items.FirstOrDefault(i => i.Contains(x, y) && i.Enabled());
        NeedsDraw = true;
    }

    /// <summary>The left button comes up: the item it went down on is clicked when the pointer is still on it.</summary>
    public void Up(int x, int y)
    {
        var pressed = _pressed;
        _pressed = null;
        NeedsDraw = true;
        if (pressed is not null && pressed.Contains(x, y))
        {
            Click(x, y);
        }
    }

    public void Click(int x, int y)
    {
        if (!_busy && Items.FirstOrDefault(item => item.Contains(x, y)) is { } hit && hit.Enabled())
        {
            hit.Click();
            NeedsDraw = true;
        }
    }

    /// <summary>Keys: Enter plays, Escape quits, Ctrl+V pastes a folder path (the game's on the General page, the ROMs' on the Advanced page).</summary>
    public void Key(int symbol, int modifiers)
    {
        NeedsDraw = true;
        switch (symbol)
        {
            case SdlKeyReturn:
                Play();
                break;
            case SdlKeyEscape:
                Quit();
                break;
            case 'v' when (modifiers & 0x00C0) != 0 && CurrentTab == LauncherTab.Sound:
                SetRomFolder(_clipboard());
                break;
            case 'v' when (modifiers & 0x00C0) != 0:
                SetFolder(_clipboard());
                break;
            default:
                break;
        }
    }

    private static int Next(int[] steps, int current) => steps.FirstOrDefault(step => step > current, steps[0]);

    internal static string ScaleLabel(int scale) => scale == 0 ? "Fit window" : scale.ToString(CultureInfo.InvariantCulture) + "x";

    internal static string DeviceLabel(MusicDevice device) => device switch
    {
        MusicDevice.GeneralMidi => "General MIDI",
        MusicDevice.Fm => "FM synthesizer",
        MusicDevice.Mt32 => "Roland MT-32",
        _ => "Automatic",
    };

    /// <summary>The music device row's text: the choice, and for the MT-32 or the automatic choice whether the player's MT-32 ROMs were found.</summary>
    internal static string DeviceLabel(MusicDevice device, string? romFolder)
    {
        if (device is not (MusicDevice.Mt32 or MusicDevice.Auto))
        {
            return DeviceLabel(device);
        }
        var found = Mt32Roms.Find(Mt32Roms.Folder(romFolder), out _) is not null;
        return device == MusicDevice.Mt32
            ? found ? "Roland MT-32" : "Roland MT-32 (no ROMs)"
            : found ? "Automatic (MT-32)" : "Automatic";
    }

    private void Build()
    {
        BuildSettingsCard();
        BuildButtons();
        BuildLeftCard();
    }

    private void BuildSettingsCard()
    {
        var tabY = SettingsCard.Y + 72;
        _items.Add(new Item("tab-general", ContentX, tabY, 124, 40, LauncherKind.Tab, null, () => "General", () => null, () => SelectTab(LauncherTab.General), () => true));
        _items.Add(new Item("tab-sound", ContentX + 132, tabY, 124, 40, LauncherKind.Tab, null, () => "Sound", () => null, () => SelectTab(LauncherTab.Sound), () => true));
        _items.Add(new Item("tab-advanced", ContentX + 264, tabY, 124, 40, LauncherKind.Tab, null, () => "Advanced", () => null, () => SelectTab(LauncherTab.Advanced), () => true));
        _items.Add(new Item("tab-mods", ContentX + 396, tabY, 124, 40, LauncherKind.Tab, null, () => "Mods", () => null, () => SelectTab(LauncherTab.Mods), () => true));

        // General: the game installation and the display
        const int fieldY = 208;
        Add(LauncherTab.General, "browse", ContentX + 308, fieldY, 108, RowHeight, LauncherKind.Button, () => "Change...", () => null, () => Pick(_browse, SetFolder));
        Add(LauncherTab.General, "paste", ContentX + 424, fieldY, 104, RowHeight, LauncherKind.Button, () => "Paste path", () => null, () => SetFolder(_clipboard()));
        var y = 330;
        Cycle(LauncherTab.General, "scale", ContentX, y, "Window size", () => ScaleLabel(Settings.Scale), () => Settings.Scale = Next(s_scales, Settings.Scale));
        Toggle(LauncherTab.General, "fullscreen", SecondColumnX, y, "Fullscreen", () => Settings.Fullscreen, v => Settings.Fullscreen = v);
        y += RowHeight + 6;
        Cycle(LauncherTab.General, "filter", ContentX, y, "Picture filter", () => Settings.Linear ? "Smooth" : "Sharp pixels", () => Settings.Linear = !Settings.Linear);
        // Classic keeps the original's bugs, Fixed corrects them; a saved game keeps the mode it was started in
        Cycle(LauncherTab.General, "mode", ContentX, GameplayRowY, "New games", () => Settings.NewGames == Core.GameplayMode.Fixed ? "Fixed" : "Classic",
            () => Settings.NewGames = Settings.NewGames == Core.GameplayMode.Fixed ? Core.GameplayMode.Classic : Core.GameplayMode.Fixed);

        // Sound: sound and music, and the MT-32 ROM folder
        y = 208;
        Toggle(LauncherTab.Sound, "sound", ContentX, y, "Sound effects", () => Settings.Sound, v => Settings.Sound = v);
        Toggle(LauncherTab.Sound, "music", SecondColumnX, y, "Music", () => Settings.Music, v => Settings.Music = v);
        y += RowHeight + 6;
        // alone on its line, the device row takes the whole width: "Automatic (MT-32)" and the label fit side by side
        Add(LauncherTab.Sound, "device", ContentX, y, ContentWidth, RowHeight, LauncherKind.Row, () => "Music device", () => DeviceLabel(Settings.MusicDevice, Settings.Mt32Roms),
            () => Settings.MusicDevice = s_devices[(Array.IndexOf(s_devices, Settings.MusicDevice) + 1) % s_devices.Length]);
        Add(LauncherTab.Sound, "roms-browse", ContentX + 308, RomFieldY, 108, RowHeight, LauncherKind.Button, () => "Change...", () => null, () => Pick(_browseRoms, SetRomFolder));
        Add(LauncherTab.Sound, "roms-default", ContentX + 424, RomFieldY, 104, RowHeight, LauncherKind.Button, () => "Default", () => null, DefaultRomFolder);

        // Advanced: every other switch
        y = 208;
        Cycle(LauncherTab.Advanced, "ticks", ContentX, y, "Frame ticks", () => Settings.FrameTicks.ToString(CultureInfo.InvariantCulture), () => Settings.FrameTicks = Next(s_frameTicks, Settings.FrameTicks));
        Toggle(LauncherTab.Advanced, "smooth", SecondColumnX, y, "Smooth motion", () => Settings.Smooth, v => Settings.Smooth = v);
        y += RowHeight + 6;
        Toggle(LauncherTab.Advanced, "quick", ContentX, y, "Quick skip", () => Settings.QuickSkip, v => Settings.QuickSkip = v);
        Toggle(LauncherTab.Advanced, "intro", SecondColumnX, y, "Skip the intro", () => Settings.NoIntro, v => Settings.NoIntro = v);
        y += RowHeight + 6;
        Toggle(LauncherTab.Advanced, "cursor", ContentX, y, "System cursor", () => Settings.SystemCursor, v => Settings.SystemCursor = v);
        Toggle(LauncherTab.Advanced, "integer", SecondColumnX, y, "Integer scaling", () => Settings.IntegerScaling, v => Settings.IntegerScaling = v);
        y += RowHeight + 6;
        Toggle(LauncherTab.Advanced, "aspect", ContentX, y, "4:3 pixel aspect", () => Settings.AspectCorrect, v => Settings.AspectCorrect = v);

        // Mods: the folders of the mods folder (LauncherForm.Mods.cs)
        BuildModsPage();
    }

    /// <summary>The y of the General page's gameplay row (the mode of new games).</summary>
    internal const int GameplayRowY = 460;

    /// <summary>The y of the ROM folder's well and buttons on the Sound page.</summary>
    internal const int RomFieldY = 208 + 2 * (RowHeight + 6) + 44;

    // the picker is a separate window; this form ignores clicks until it closes
    private void Pick(Func<string?> picker, Action<string?> take)
    {
        _busy = true;
        try
        {
            take(picker());
        }
        finally
        {
            _busy = false;
        }
    }

    private void BuildButtons()
    {
        const int top = 580;
        const int height = 84;
        _items.Add(new Item("savequit", SettingsCard.X, top, 216, height, LauncherKind.Button, null, () => "Save and quit", () => null, SaveAndQuit, () => true));
        _items.Add(new Item("play", SettingsCard.X + 236, top, SettingsCard.Width - 236, height, LauncherKind.Play, null, () => "Play", () => null, Play, () => FolderValid));
    }

    private void Add(LauncherTab tab, string id, int x, int y, int w, int h, LauncherKind kind, Func<string> label, Func<string?> value, Action click) =>
        _items.Add(new Item(id, x, y, w, h, kind, tab, label, value, click, () => true));

    private void Toggle(LauncherTab tab, string id, int x, int y, string label, Func<bool> get, Action<bool> set) =>
        Add(tab, id, x, y, ColumnWidth, RowHeight, LauncherKind.Row, () => label, () => get() ? "on" : "off", () => set(!get()));

    private void Cycle(LauncherTab tab, string id, int x, int y, string label, Func<string> value, Action step) =>
        Add(tab, id, x, y, ColumnWidth, RowHeight, LauncherKind.Row, () => label, () => value(), step);
}
