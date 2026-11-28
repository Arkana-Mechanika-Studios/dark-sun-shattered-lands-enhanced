using System.Runtime.CompilerServices;
using DarkSun.Content;

namespace DarkSun.TestSupport;

/// <summary>
/// Gives the game's interface text its source in every test run (linked into every test project): the game rules read no file, so the
/// layer that owns the game folder connects <c>OriginalText</c> to the installed DSUN.EXE, as the hosts do at start.
/// </summary>
internal static class GameTextSetup
{
    [ModuleInitializer]
    internal static void Install() => GameText.Install();
}
