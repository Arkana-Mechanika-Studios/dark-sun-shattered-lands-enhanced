using System.Text.Json;

namespace DarkSun.Host.Sdl;

/// <summary>The control and PCM ROM files of a Roland module, as found in the player's ROM folder.</summary>
/// <param name="Control">the control ROM file</param>
/// <param name="Pcm">the PCM (sample) ROM file</param>
/// <param name="Module">"MT-32" or "CM-32L"</param>
internal sealed record Mt32RomFiles(string Control, string Pcm, string Module);

/// <summary>
/// Where the player's MT-32 ROMs are and which files they are. No ROM comes with the program: they are Roland's, and the player supplies copies of their own (the
/// <c>MT32_ROMS</c> folder beside the program has a README that says so).
/// </summary>
/// <remarks>
/// A ROM file is told apart by its name: any <c>.rom</c> file with "ctrl" or "control" in its name is a control ROM, with "pcm" a PCM ROM, and with "cm32l" or "cm-32l" one of a
/// CM-32L (the LAPC-1's module, which the game's driver also names). They lie in the folder itself or in a subfolder of their own named <c>MT32</c> (<c>MT-32</c>) or <c>CM32L</c>
/// (<c>CM-32L</c>, <c>CM32L-D</c>, <c>LAPC</c>). An MT-32 pair is taken before a CM-32L pair, as the game's music was made for the MT-32.
/// </remarks>
// DIVERGENCE: not in the original (an emulated module needs the ROMs a real one carries); the folder and the naming rules follow the usual names of MT-32 ROM dumps
internal static class Mt32Roms
{
    /// <summary>The folder beside the program where the player puts the ROMs.</summary>
    public const string FolderName = "MT32_ROMS";

    /// <summary>The environment variable that names another ROM folder.</summary>
    public const string FolderVariable = "DSUN_MT32_ROMS";

    private static readonly string[] s_mt32Folders = ["MT32", "MT-32"];
    private static readonly string[] s_cm32lFolders = ["CM32L", "CM-32L", "CM32L-D", "LAPC"];

    /// <summary>
    /// The ROM folder to use: <paramref name="chosen"/> (the settings, <c>--mt32-roms</c>) if given, else <see cref="FolderVariable"/>, else <c>MT32_ROMS</c> beside the program when it
    /// holds a pair, else the "mt32roms" key of a developer's dsun.local.json (from the program's folder upward), else <c>MT32_ROMS</c> beside the program.
    /// </summary>
    public static string Folder(string? chosen, string? programFolder = null)
    {
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            return Path.GetFullPath(chosen);
        }
        if (Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } variable)
        {
            return Path.GetFullPath(variable);
        }
        var beside = Path.Combine(programFolder ?? AppContext.BaseDirectory, FolderName);
        if (Find(beside, out _) is not null)
        {
            return beside;
        }
        return FromLocalSettings(programFolder ?? AppContext.BaseDirectory) ?? beside;
    }

    /// <summary>The ROM pair in a folder (an MT-32's first, then a CM-32L's); null when there is none, with the reason in <paramref name="message"/>.</summary>
    public static Mt32RomFiles? Find(string folder, out string message)
    {
        if (!Directory.Exists(folder))
        {
            message = $"no MT-32 ROM folder ({folder})";
            return null;
        }
        foreach (var (module, names, cm32l) in new[] { ("MT-32", s_mt32Folders, false), ("CM-32L", s_cm32lFolders, true) })
        {
            var places = Directory.EnumerateDirectories(folder).Where(d => names.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList();
            places.Add(folder);
            foreach (var place in places)
            {
                var roms = Directory.EnumerateFiles(place, "*.rom", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive })
                    .Where(f => IsCm32l(Path.GetFileName(f)) == cm32l)
                    .Order(StringComparer.Ordinal)
                    .ToList();
                var control = roms.FirstOrDefault(f => Has(f, "ctrl") || Has(f, "control"));
                var pcm = roms.FirstOrDefault(f => Has(f, "pcm"));
                if (control is not null && pcm is not null)
                {
                    message = "";
                    return new Mt32RomFiles(control, pcm, module);
                }
            }
        }
        message = $"no MT-32 or CM-32L control and PCM ROM files in {folder}";
        return null;
    }

    private static bool Has(string path, string part) => Path.GetFileName(path).Contains(part, StringComparison.OrdinalIgnoreCase);

    private static bool IsCm32l(string name) => name.Contains("cm32l", StringComparison.OrdinalIgnoreCase) || name.Contains("cm-32l", StringComparison.OrdinalIgnoreCase);

    // the "mt32roms" key of the first dsun.local.json from the folder upward (a developer's machine settings; never in a package)
    private static string? FromLocalSettings(string startFolder)
    {
        for (var folder = new DirectoryInfo(startFolder); folder != null; folder = folder.Parent)
        {
            var settings = Path.Combine(folder.FullName, "dsun.local.json");
            if (!File.Exists(settings))
            {
                continue;
            }
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(settings));
                if (json.RootElement.TryGetProperty("mt32roms", out var roms) && roms.ValueKind == JsonValueKind.String && roms.GetString() is { Length: > 0 } path)
                {
                    return path;
                }
            }
            catch (JsonException)
            {
            }
        }
        return null;
    }
}
