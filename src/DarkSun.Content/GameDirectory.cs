using System.Text.Json;

namespace DarkSun.Content;

/// <summary>
/// Where the player's installed game is: the folder the running program chose (<see cref="Chosen"/>: the launcher's or the settings'), else the DSUN_GAME environment
/// variable, else the "game" key of dsun.local.json in this folder or an enclosing one (the project's machine-local settings). The game
/// folder is only ever read.
/// </summary>
public static class GameDirectory
{
    /// <summary>The environment variable that names the game folder.</summary>
    public const string EnvironmentVariable = "DSUN_GAME";

    /// <summary>
    /// Set to "1" to run as on a player's machine: the developer lookups (<see cref="FromEnvironment"/>, <see cref="FromLocalSettings"/>) find nothing, so only
    /// the folder the program chose counts (the package's smoke test, a tool of the maintainers (not published), runs the game this way from inside the project).
    /// </summary>
    public const string PlayerMachineVariable = "DSUN_PLAYER_MACHINE";

    private static bool PlayerMachine => Environment.GetEnvironmentVariable(PlayerMachineVariable) == "1";

    /// <summary>
    /// The game folder the running program plays from, set by the host once it has resolved it (the launcher's choice or the settings file's); every later
    /// <see cref="Locate"/> answers it. Null: none chosen (the tools and tests, which use the environment or dsun.local.json).
    /// </summary>
    // a player's machine has neither DSUN_GAME nor dsun.local.json: without this, the creation screen and the game's interface text found no game (0.9.1 play-test)
    public static string? Chosen { get; set; }

    /// <summary>The game folder, or null when neither the chosen folder, the environment nor the machine-local settings name an existing one.</summary>
    public static string? Locate(string? startFolder = null) =>
        Chosen is { Length: > 0 } chosen && Directory.Exists(chosen) ? chosen : FromEnvironment() ?? FromLocalSettings(startFolder);

    /// <summary>The folder DSUN_GAME names, when it exists.</summary>
    public static string? FromEnvironment()
    {
        if (PlayerMachine)
        {
            return null;
        }
        var fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariable);
        return !string.IsNullOrEmpty(fromEnvironment) && Directory.Exists(fromEnvironment) ? fromEnvironment : null;
    }

    /// <summary>The "game" key of the first dsun.local.json found from <paramref name="startFolder"/> (default: the program's folder) upward, when it names an existing folder.</summary>
    public static string? FromLocalSettings(string? startFolder = null)
    {
        if (PlayerMachine)
        {
            return null;
        }
        for (var folder = new DirectoryInfo(startFolder ?? AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            var settings = Path.Combine(folder.FullName, "dsun.local.json");
            if (!File.Exists(settings))
            {
                continue;
            }
            using var json = JsonDocument.Parse(File.ReadAllText(settings));
            if (json.RootElement.TryGetProperty("game", out var game) && game.GetString() is { } path && Directory.Exists(path))
            {
                return path;
            }
        }
        return null;
    }
}
