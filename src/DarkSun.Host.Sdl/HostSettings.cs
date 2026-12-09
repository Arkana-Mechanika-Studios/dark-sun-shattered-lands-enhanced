using System.Globalization;
using System.Text.Json;
using DarkSun.Content;

namespace DarkSun.Host.Sdl;

/// <summary>Which synthesizer plays the music.</summary>
internal enum MusicDevice
{
    /// <summary>The MT-32 when the player's ROMs are there; else General MIDI where Windows' synthesizer is there, FM everywhere else (Linux).</summary>
    Auto,

    /// <summary>The General MIDI synthesizer of Windows (the game's GSEQ sequences).</summary>
    GeneralMidi,

    /// <summary>The FM synthesizer in the program: the game's General MIDI sequences with its own FM timbres (STDPATCH.AD) on an emulated OPL2 chip.</summary>
    Fm,

    /// <summary>An emulated Roland MT-32 (mt32emu) with the player's own ROMs: the game's MT-32 sequences (LSEQ).</summary>
    Mt32,
}

/// <summary>
/// The settings of the SDL game: the game folder, how the picture is shown, and the play-test switches. They come from three places, in this order of strength: the command line
/// (<see cref="ApplyArguments"/>), the settings file (<see cref="DefaultPath"/>, JSON, <see cref="ApplyJson"/>), the defaults of a new instance, which are exactly the behaviour of the
/// game before there was a settings file. The launcher edits the file's level (<see cref="Resolved.Stored"/>) and the command line is applied over it again for the run.
/// </summary>
// DIVERGENCE: not in the original (DOS had a command line and SOUND.CFG, no settings of this kind)
internal sealed class HostSettings
{
    /// <summary>The environment variable that names another settings file (tests, portable installs); <c>--settings FILE</c> wins over it.</summary>
    public const string FileVariable = "DSUN_SETTINGS";

    /// <summary>The largest scale factor a setting can name.</summary>
    public const int MaxScale = 8;

    /// <summary>The settings of the run in progress (null until <see cref="Activate"/>: the tests and the default behaviour).</summary>
    public static HostSettings? Current { get; private set; }

    /// <summary>The game folder the settings file names, if any.</summary>
    public string? Game { get; set; }

    /// <summary>A borderless window at the desktop's size instead of a window.</summary>
    public bool Fullscreen { get; set; }

    /// <summary>0 = fit the window; 1..<see cref="MaxScale"/> = at most that many times the picture.</summary>
    public int Scale { get; set; }

    /// <summary>Whole-number scale factors only.</summary>
    public bool IntegerScaling { get; set; }

    /// <summary>Linear filtering when the picture is enlarged (else nearest).</summary>
    public bool Linear { get; set; }

    /// <summary>The 4:3 pixel aspect of the original's monitors (320 x 240 shape); off = square pixels.</summary>
    public bool AspectCorrect { get; set; }

    /// <summary><c>--frame-ticks</c>: the ticks of the 96 Hz clock between two world frames (1 to 96).</summary>
    public int FrameTicks { get; set; } = WorldFeel.DefaultFrameTicks;

    /// <summary>The world display interpolates between frames (<c>--no-smooth</c> turns it off).</summary>
    public bool Smooth { get; set; } = true;

    /// <summary><c>--quick-skip</c>.</summary>
    public bool QuickSkip { get; set; }

    /// <summary><c>--no-intro</c>.</summary>
    public bool NoIntro { get; set; }

    /// <summary><c>--system-cursor</c>.</summary>
    public bool SystemCursor { get; set; }

    /// <summary>The sound effects play (<c>--no-sound</c> silences them).</summary>
    public bool Sound { get; set; } = true;

    /// <summary>The music plays (<c>--no-music</c> silences it).</summary>
    public bool Music { get; set; } = true;

    /// <summary>Which synthesizer plays the music (<c>--music-device auto|mt32|midi|fm</c>).</summary>
    // orig: SOUND.CFG names the music driver (the player's own names an MT-32); the original had no such choice at run time
    public MusicDevice MusicDevice { get; set; } = MusicDevice.Auto;

    /// <summary>The folder of the player's MT-32 ROMs (<c>--mt32-roms FOLDER</c>); null = <c>MT32_ROMS</c> beside the program (<see cref="Sdl.Mt32Roms.Folder"/>).</summary>
    public string? Mt32Roms { get; set; }

    /// <summary>The music volume the game starts with (the options screen changes it from there).</summary>
    public int MusicVolume { get; set; } = SdlSound.InitialMusicVolume;

    /// <summary>The mods the game plays with, first to last (a later one wins): names of folders in <see cref="ModsFolder"/>. Empty (the default): none, the installed game as it is.</summary>
    // a new list is assigned on every change: Clone copies the reference
    public IReadOnlyList<string> Mods { get; set; } = [];

    /// <summary>
    /// The mode a new game starts in (<c>--classic</c>, <c>--fixed</c>): Classic (the default) keeps the original's bugs, Fixed corrects the confirmed ones
    /// (<see cref="Core.OriginalFixes"/>). A saved game keeps the mode it was started in, whatever this says.
    /// </summary>
    public Core.GameplayMode NewGames { get; set; }

    /// <summary>The folder of the mods (<c>--mods-folder FOLDER</c>); null = <c>mods</c> beside the program (<see cref="Content.GameMods.DefaultFolder"/>).</summary>
    public string? ModsFolder { get; set; }

    /// <summary>The mods folder this run reads.</summary>
    public string EffectiveModsFolder => ModsFolder is { Length: > 0 } folder ? folder : Content.GameMods.DefaultFolder;

    private static int ClampVolume(int volume) => Math.Clamp(volume, 0, SdlSound.MaxMusicVolume);

    /// <summary>The display part as the display takes it.</summary>
    public DisplayOptions Display => new(Fullscreen, Scale, IntegerScaling, Linear, AspectCorrect);

    /// <summary>A copy.</summary>
    public HostSettings Clone() => (HostSettings)MemberwiseClone();

    /// <summary>The settings file's name beside the program.</summary>
    public const string FileName = "settings.json";

    /// <summary>
    /// The file the settings are kept in: <c>--settings</c>, else the environment variable, else <c>settings.json</c> beside the program, unless the program's folder cannot be
    /// written to (an installed copy under Program Files or /usr): then <c>%LOCALAPPDATA%/DarkSunRewrite/settings.json</c> (<c>~/.local/share/DarkSunRewrite</c> on Linux).
    /// </summary>
    public static string DefaultPath(string[]? args = null) => DefaultPath(args, AppContext.BaseDirectory, LegacyPath);

    /// <summary>Where the settings were kept before they moved beside the program, and where they still go when the program's folder is read-only.</summary>
    internal static string LegacyPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DarkSunRewrite", FileName);

    /// <summary><see cref="DefaultPath(string[])"/> for a given program folder and fallback file (the tests').</summary>
    // DIVERGENCE: not in the original (platform plumbing). A settings file at the old place is copied beside the program the first time, so an update keeps the player's settings
    internal static string DefaultPath(string[]? args, string programFolder, string legacy)
    {
        if (args is not null && Array.IndexOf(args, "--settings") is var at && at >= 0 && at + 1 < args.Length)
        {
            return Path.GetFullPath(args[at + 1]);
        }
        if (Environment.GetEnvironmentVariable(FileVariable) is { Length: > 0 } set)
        {
            return Path.GetFullPath(set);
        }
        var beside = Path.GetFullPath(Path.Combine(programFolder, FileName));
        if (File.Exists(beside))
        {
            return beside;
        }
        if (!Writable(programFolder))
        {
            return legacy;
        }
        if (File.Exists(legacy))
        {
            try
            {
                File.Copy(legacy, beside);
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException)
            {
                return legacy;
            }
        }
        return beside;
    }

    // whether a file can be made in the folder (a probe that deletes itself)
    private static bool Writable(string folder)
    {
        try
        {
            using var probe = new FileStream(Path.Combine(folder, $".settings-probe-{Environment.ProcessId}.tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1,
                FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Sets the keys the JSON object names and leaves the others as they are. A key with a value that does not make sense is skipped and noted in <paramref name="warnings"/>;
    /// unknown keys are ignored (a newer file read by an older program).
    /// </summary>
    public void ApplyJson(JsonElement root, List<string> warnings)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            warnings.Add("the settings file is not a JSON object; ignored");
            return;
        }
        foreach (var property in root.EnumerateObject())
        {
            var value = property.Value;
            switch (property.Name.ToLowerInvariant())
            {
                case "game":
                    Game = value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } game ? game : null;
                    break;
                case "fullscreen":
                    Set(value, property.Name, warnings, v => Fullscreen = v);
                    break;
                case "scale":
                    if (!TryScale(value.ValueKind == JsonValueKind.Number ? value.GetRawText() : value.ValueKind == JsonValueKind.String ? value.GetString() : null, out var scale))
                    {
                        warnings.Add("scale: expected \"fit\" or a number from 1 to " + MaxScale);
                        break;
                    }
                    Scale = scale;
                    break;
                case "integerscaling":
                    Set(value, property.Name, warnings, v => IntegerScaling = v);
                    break;
                case "filter":
                    if (value.ValueKind == JsonValueKind.String && TryFilter(value.GetString(), out var linear))
                    {
                        Linear = linear;
                    }
                    else
                    {
                        warnings.Add("filter: expected \"nearest\" or \"linear\"");
                    }
                    break;
                case "aspectcorrect":
                    Set(value, property.Name, warnings, v => AspectCorrect = v);
                    break;
                case "frameticks":
                    if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var ticks))
                    {
                        FrameTicks = Math.Clamp(ticks, 1, GameSession.TicksPerSecond);
                    }
                    else
                    {
                        warnings.Add("frameTicks: expected a number from 1 to " + GameSession.TicksPerSecond);
                    }
                    break;
                case "smooth":
                    Set(value, property.Name, warnings, v => Smooth = v);
                    break;
                case "quickskip":
                    Set(value, property.Name, warnings, v => QuickSkip = v);
                    break;
                case "nointro":
                    Set(value, property.Name, warnings, v => NoIntro = v);
                    break;
                case "systemcursor":
                    Set(value, property.Name, warnings, v => SystemCursor = v);
                    break;
                case "sound":
                    Set(value, property.Name, warnings, v => Sound = v);
                    break;
                case "music":
                    Set(value, property.Name, warnings, v => Music = v);
                    break;
                case "musicdevice":
                    if (value.ValueKind == JsonValueKind.String && TryMusicDevice(value.GetString(), out var device))
                    {
                        MusicDevice = device;
                    }
                    else
                    {
                        warnings.Add("musicDevice: expected \"auto\", \"mt32\", \"midi\" or \"fm\"");
                    }
                    break;
                case "mt32roms":
                    if (value.ValueKind == JsonValueKind.String)
                    {
                        Mt32Roms = value.GetString() is { Length: > 0 } roms ? roms : null;
                    }
                    else if (value.ValueKind != JsonValueKind.Null)
                    {
                        warnings.Add("mt32Roms: expected a folder");
                    }
                    break;
                case "mods":
                    if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(m => m.ValueKind == JsonValueKind.String))
                    {
                        Mods = [.. value.EnumerateArray().Select(m => m.GetString()!).Where(m => m.Length > 0)];
                    }
                    else
                    {
                        warnings.Add("mods: expected a list of mod folder names, e.g. [\"MyMod\"]");
                    }
                    break;
                case "modsfolder":
                    if (value.ValueKind == JsonValueKind.String)
                    {
                        ModsFolder = value.GetString() is { Length: > 0 } mods ? mods : null;
                    }
                    else if (value.ValueKind != JsonValueKind.Null)
                    {
                        warnings.Add("modsFolder: expected a folder");
                    }
                    break;
                case "newgames":
                    if (value.ValueKind == JsonValueKind.String && TryMode(value.GetString(), out var mode))
                    {
                        NewGames = mode;
                    }
                    else
                    {
                        warnings.Add("newGames: expected \"classic\" or \"fixed\"");
                    }
                    break;
                case "musicvolume":
                    if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var volume))
                    {
                        MusicVolume = ClampVolume(volume);
                    }
                    else
                    {
                        warnings.Add("musicVolume: expected a number from 0 to 127");
                    }
                    break;
                default:
                    break;
            }
        }
    }

    private static bool TryMode(string? text, out Core.GameplayMode mode)
    {
        mode = Core.GameplayMode.Classic;
        if (string.Equals(text, "fixed", StringComparison.OrdinalIgnoreCase))
        {
            mode = Core.GameplayMode.Fixed;
            return true;
        }
        return string.Equals(text, "classic", StringComparison.OrdinalIgnoreCase);
    }

    private static void Set(JsonElement value, string name, List<string> warnings, Action<bool> set)
    {
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            set(value.GetBoolean());
        }
        else
        {
            warnings.Add($"{name}: expected true or false");
        }
    }

    /// <summary>"fit" (any case) = 0, or a whole number from 1 to <see cref="MaxScale"/>.</summary>
    public static bool TryScale(string? text, out int scale)
    {
        scale = 0;
        if (text is null)
        {
            return false;
        }
        if (text.Equals("fit", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (int.TryParse(text.TrimEnd('x', 'X'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= MaxScale)
        {
            scale = n;
            return true;
        }
        return false;
    }

    /// <summary>"auto", "mt32" (or "roland"), "midi" (or "gm") and "fm" (any case).</summary>
    public static bool TryMusicDevice(string? text, out MusicDevice device)
    {
        device = MusicDevice.Auto;
        switch (text?.ToLowerInvariant())
        {
            case "auto":
                return true;
            case "midi" or "gm":
                device = MusicDevice.GeneralMidi;
                return true;
            case "fm" or "opl":
                device = MusicDevice.Fm;
                return true;
            case "mt32" or "mt-32" or "roland":
                device = MusicDevice.Mt32;
                return true;
            default:
                return false;
        }
    }

    /// <summary>"nearest" = false, "linear" = true (any case).</summary>
    public static bool TryFilter(string? text, out bool linear)
    {
        linear = false;
        if (text is null)
        {
            return false;
        }
        if (text.Equals("linear", StringComparison.OrdinalIgnoreCase))
        {
            linear = true;
            return true;
        }
        return text.Equals("nearest", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Applies the command line. The switches that existed before the settings file keep their meaning (<c>--frame-ticks N</c>, <c>--no-smooth</c>, <c>--quick-skip</c>, <c>--no-intro</c>,
    /// <c>--system-cursor</c>); each has an opposite so a run can undo the file (<c>--smooth</c>, <c>--no-quick-skip</c>, <c>--intro</c>, <c>--no-system-cursor</c>). Display:
    /// <c>--fullscreen</c> / <c>--windowed</c>, <c>--scale fit|N</c>, <c>--integer-scale</c> / <c>--no-integer-scale</c>, <c>--filter nearest|linear</c>, <c>--aspect-correct</c> /
    /// <c>--square-pixels</c>. Sound: <c>--no-sound</c> / <c>--with-sound</c>, <c>--no-music</c> / <c>--with-music</c>, <c>--music-volume N</c>, <c>--music-device auto|mt32|midi|fm</c>, <c>--mt32-roms FOLDER</c>. Mods: <c>--mod NAME</c> (again for each
    /// mod, in order; the command line's list replaces the file's), <c>--no-mods</c>, <c>--mods-folder FOLDER</c>. Later switches win.
    /// </summary>
    public HostSettings ApplyArguments(string[] args)
    {
        // the first --mod of the command line replaces the file's list; the next ones add to it
        var modsGiven = false;
        for (var i = 0; i < args.Length; i++)
        {
            var next = i + 1 < args.Length ? args[i + 1] : null;
            switch (args[i])
            {
                case "--fullscreen": Fullscreen = true; break;
                case "--windowed": Fullscreen = false; break;
                case "--scale" when TryScale(next, out var scale): Scale = scale; break;
                case "--integer-scale": IntegerScaling = true; break;
                case "--no-integer-scale": IntegerScaling = false; break;
                case "--filter" when TryFilter(next, out var linear): Linear = linear; break;
                case "--aspect-correct": AspectCorrect = true; break;
                case "--square-pixels": AspectCorrect = false; break;
                case "--frame-ticks" when int.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks): FrameTicks = Math.Clamp(ticks, 1, GameSession.TicksPerSecond); break;
                case "--no-smooth": Smooth = false; break;
                case "--smooth": Smooth = true; break;
                case "--quick-skip": QuickSkip = true; break;
                case "--no-quick-skip": QuickSkip = false; break;
                case "--no-intro": NoIntro = true; break;
                case "--intro": NoIntro = false; break;
                case "--system-cursor": SystemCursor = true; break;
                case "--no-system-cursor": SystemCursor = false; break;
                case "--no-sound": Sound = false; break;
                case "--with-sound": Sound = true; break;
                case "--no-music": Music = false; break;
                case "--with-music": Music = true; break;
                case "--music-device" when TryMusicDevice(next, out var musicDevice): MusicDevice = musicDevice; break;
                case "--mt32-roms" when next is { Length: > 0 }: Mt32Roms = next; break;
                case "--mod" when next is { Length: > 0 }: Mods = modsGiven ? [.. Mods, next] : [next]; modsGiven = true; break;
                case "--no-mods": Mods = []; modsGiven = true; break;
                case "--mods-folder" when next is { Length: > 0 }: ModsFolder = next; break;
                case "--classic": NewGames = Core.GameplayMode.Classic; break;
                case "--fixed": NewGames = Core.GameplayMode.Fixed; break;
                case "--music-volume" when int.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out var volume): MusicVolume = ClampVolume(volume); break;
                default: break;
            }
        }
        return this;
    }

    /// <summary>The settings as the JSON the file holds (every key, so the file documents itself).</summary>
    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            if (Game is not null)
            {
                writer.WriteString("game", Game);
            }
            writer.WriteBoolean("fullscreen", Fullscreen);
            if (Scale > 0)
            {
                writer.WriteNumber("scale", Scale);
            }
            else
            {
                writer.WriteString("scale", "fit");
            }
            writer.WriteBoolean("integerScaling", IntegerScaling);
            writer.WriteString("filter", Linear ? "linear" : "nearest");
            writer.WriteBoolean("aspectCorrect", AspectCorrect);
            writer.WriteNumber("frameTicks", FrameTicks);
            writer.WriteBoolean("smooth", Smooth);
            writer.WriteBoolean("quickSkip", QuickSkip);
            writer.WriteBoolean("noIntro", NoIntro);
            writer.WriteBoolean("systemCursor", SystemCursor);
            writer.WriteBoolean("sound", Sound);
            writer.WriteBoolean("music", Music);
            writer.WriteString("musicDevice", MusicDevice switch { MusicDevice.GeneralMidi => "midi", MusicDevice.Fm => "fm", MusicDevice.Mt32 => "mt32", _ => "auto" });
            if (Mt32Roms is { Length: > 0 })
            {
                writer.WriteString("mt32Roms", Mt32Roms);
            }
            writer.WriteNumber("musicVolume", MusicVolume);
            writer.WriteString("newGames", NewGames == Core.GameplayMode.Fixed ? "fixed" : "classic");
            writer.WriteStartArray("mods");
            foreach (var mod in Mods)
            {
                writer.WriteStringValue(mod);
            }
            writer.WriteEndArray();
            if (ModsFolder is { Length: > 0 })
            {
                writer.WriteString("modsFolder", ModsFolder);
            }
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray()) + Environment.NewLine;
    }

    /// <summary>
    /// Reads a settings file onto the defaults. A missing file is the defaults; a file that cannot be read or parsed is the defaults with a warning (it is not overwritten until the
    /// launcher saves).
    /// </summary>
    public static HostSettings Load(string path, List<string> warnings)
    {
        var settings = new HostSettings();
        if (!File.Exists(path))
        {
            return settings;
        }
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            settings.ApplyJson(document.RootElement, warnings);
        }
        catch (Exception x) when (x is JsonException or IOException or UnauthorizedAccessException)
        {
            warnings.Add($"{path}: {x.Message}; the defaults are used");
            return new HostSettings();
        }
        return settings;
    }

    /// <summary>Writes the settings file (the folder is made); false when it could not be written.</summary>
    public bool Save(string path, out string error)
    {
        error = "";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, ToJson());
            return true;
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            error = x.Message;
            return false;
        }
    }

    /// <summary>The settings of a run: what the file holds (<see cref="Stored"/>, which the launcher edits and saves) and that with the command line over it (<see cref="Effective"/>).</summary>
    public sealed record Resolved(string Path, HostSettings Stored, HostSettings Effective, List<string> Warnings)
    {
        /// <summary>Recomputes <see cref="Effective"/> after the stored settings changed.</summary>
        public Resolved WithArguments(string[] args) => this with { Effective = Stored.Clone().ApplyArguments(args) };
    }

    /// <summary>The file named by the command line (or the default one), read, and the command line over it.</summary>
    public static Resolved Resolve(string[] args, string? path = null)
    {
        path ??= DefaultPath(args);
        var warnings = new List<string>();
        var stored = Load(path, warnings);
        return new Resolved(path, stored, stored.Clone().ApplyArguments(args), warnings);
    }

    /// <summary>
    /// The game folder: <c>--game</c> if given, else DSUN_GAME, else the settings file's, else the "game" key of dsun.local.json; null when none of them names an existing folder.
    /// </summary>
    public static string? LocateGame(string? requested, string? stored)
    {
        if (requested is not null)
        {
            return Directory.Exists(requested) ? Path.GetFullPath(requested) : null;
        }
        if (GameDirectory.FromEnvironment() is { } fromEnvironment)
        {
            return fromEnvironment;
        }
        if (stored is { Length: > 0 } && Directory.Exists(stored))
        {
            return stored;
        }
        return GameDirectory.FromLocalSettings();
    }

    /// <summary>Makes these the settings of the run and gives their parts to the statics the game reads (display, feel, sound start).</summary>
    public void Activate()
    {
        Current = this;
        SdlDisplay.Options = Display;
        SdlDisplay.SystemCursor = SystemCursor;
        WorldFeel.FrameTicks = FrameTicks;
        WorldFeel.Smooth = Smooth;
        SdlSound.StartingMusicVolume = MusicVolume;
    }

    /// <summary>The settings a command or the play code uses: the activated ones, else the defaults with this command line over them (a test calling a command directly).</summary>
    public static HostSettings ForRun(string[] args) => Current ?? new HostSettings().ApplyArguments(args);
}
