using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DarkSun.Architecture.Tests;

/// <summary>
/// The shipped game finds the player's game folder only through the folder the program chose (the launcher's, --game, the settings file's): the developer lookups
/// (DSUN_GAME, the project's dsun.local.json) exist on no player's machine. In 0.9.1 the creation screen asked GameDirectory.Locate itself and found nothing for
/// players, while every run inside the project found dsun.local.json; these rules make such a call fail a test instead of a release.
/// </summary>
public sealed class GameFolderLookupTests
{
    /// <summary>The projects whose code is not in the player's package: the headless tools read the developer's settings on purpose.</summary>
    private static readonly HashSet<string> Tools = ["DarkSun.Host.Headless"];

    private static readonly HashSet<string> Lookups = ["Locate", "FromEnvironment", "FromLocalSettings"];

    /// <summary>No new call of GameDirectory's lookups in the shipped game: it reads the folder its session or window was given.</summary>
    [Fact]
    public void TheShippedGameDoesNotLookUpTheGameFolderItself()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles.All.Where(f => !Tools.Contains(f.Project) && !f.Path.EndsWith("/GameDirectory.cs", StringComparison.Ordinal)))
        {
            foreach (var call in file.Root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
            {
                if (call.Expression is IdentifierNameSyntax { Identifier.Text: "GameDirectory" } && Lookups.Contains(call.Name.Identifier.Text))
                {
                    var member = call.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault(m => m is not BaseTypeDeclarationSyntax);
                    var name = member switch
                    {
                        MethodDeclarationSyntax m => m.Identifier.Text,
                        PropertyDeclarationSyntax p => p.Identifier.Text,
                        ConstructorDeclarationSyntax => ".ctor",
                        _ => "?",
                    };
                    found.Add($"{file.Project}:{SourceFiles.TypePath(call)}.{name} -> GameDirectory.{call.Name.Identifier.Text}");
                }
            }
        }
        RuleCheck.Compare(found, Known,
            "the shipped game looks up the game folder itself (DSUN_GAME and dsun.local.json exist only for developers: take the folder from the session, the window or GameDirectory.Chosen's owner)");
    }

    /// <summary>The calls that stay, each with the reason a player's machine still finds its folder through them.</summary>
    private static readonly Dictionary<string, string> Known = new()
    {
        ["DarkSun.Content:GameText.ReadInstalledExecutable -> GameDirectory.Locate"] =
            "Locate answers GameDirectory.Chosen first, which the host sets (Program.cs) before the game's text is first read",
        ["DarkSun.Host.Sdl:HostSettings.LocateGame -> GameDirectory.FromEnvironment"] =
            "the host's own resolution order: after --game; a player has no DSUN_GAME and the settings file's folder comes next",
        ["DarkSun.Host.Sdl:HostSettings.LocateGame -> GameDirectory.FromLocalSettings"] =
            "the host's own resolution order: last, after the settings file's folder; a player has no dsun.local.json",
    };

    /// <summary>The host hands the folder it resolved to every later reader (GameText and anything still asking Locate) before the game starts.</summary>
    [Fact]
    public void TheHostSetsTheChosenFolder()
    {
        var program = SourceFiles.All.Single(f => f.Project == "DarkSun.Host.Sdl" && f.Path == "DarkSun.Host.Sdl/Program.cs");
        var assigned = program.Root.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Any(a => a.Left is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "GameDirectory" }, Name.Identifier.Text: "Chosen" });
        Assert.True(assigned, "Program.cs no longer sets GameDirectory.Chosen: the game's text and the creation screen would find no game on a player's machine");
    }
}
