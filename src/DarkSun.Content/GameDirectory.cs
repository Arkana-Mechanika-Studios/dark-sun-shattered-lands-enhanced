using System.Text.Json;

namespace DarkSun.Content;

/// <summary>
/// Where the player's installed game is: the DSUN_GAME environment variable, else the "game" key of
/// dsun.local.json in this folder or an enclosing one (the project's machine-local settings). The game
/// folder is only ever read.
/// </summary>
public static class GameDirectory
{
    /// <summary>The environment variable that names the game folder.</summary>
    public const string EnvironmentVariable = "DSUN_GAME";

    /// <summary>The game folder, or null when neither the environment nor the machine-local settings name an existing one.</summary>
    public static string? Locate(string? startFolder = null) => FromEnvironment() ?? FromLocalSettings(startFolder);

    /// <summary>The folder DSUN_GAME names, when it exists.</summary>
    public static string? FromEnvironment()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariable);
        return !string.IsNullOrEmpty(fromEnvironment) && Directory.Exists(fromEnvironment) ? fromEnvironment : null;
    }

    /// <summary>The "game" key of the first dsun.local.json found from <paramref name="startFolder"/> (default: the program's folder) upward, when it names an existing folder.</summary>
    public static string? FromLocalSettings(string? startFolder = null)
    {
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
