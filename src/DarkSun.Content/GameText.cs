using System.Runtime.CompilerServices;
using DarkSun.Core.Text;

namespace DarkSun.Content;

/// <summary>
/// Connects the game's interface text to the installed game: the Core rules read no file, so this layer (which owns the game folder) hands
/// <see cref="OriginalText"/> the bytes of DSUN.EXE. The switch <see cref="SwitchVariable"/> set to "off" makes the program behave as if the game were not installed.
/// </summary>
public static class GameText
{
    /// <summary>Set to "off" to behave as if the game were not installed (the check of the without-the-game behaviour).</summary>
    public const string SwitchVariable = "DSUN_GAME_TEXT";

    /// <summary>Makes <see cref="OriginalText"/> read the DSUN.EXE of the located game folder (once, when first needed). Safe to call again.</summary>
    // a library module initializer is normally discouraged (CA2255); this one only connects a hook, and covers the oracle tools and tests that start without calling Install
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    public static void Install() => OriginalText.UseSource(ReadInstalledExecutable);

    private static byte[]? ReadInstalledExecutable()
    {
        if (string.Equals(Environment.GetEnvironmentVariable(SwitchVariable), "off", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        try
        {
            return GameDirectory.Locate() is { } folder ? GameFiles.TryReadExecutable(folder) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
