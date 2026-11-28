namespace DarkSun.Architecture.Tests;

/// <summary>
/// The dependency direction of docs/ARCHITECTURE-RULES.md, checked on the compiled assemblies. Each rule holds for the code as it is;
/// the places that break a rule today are listed as known exceptions with their reason, so the test is green and blocks every new
/// break. A known exception that no longer breaks the rule fails the test too: take it off the list. The lists only shrink.
/// </summary>
public sealed class ArchitectureRulesTests
{
    private const string Core = "DarkSun.Core";
    private const string Content = "DarkSun.Content";
    private const string Persistence = "DarkSun.Persistence";
    private const string Presentation = "DarkSun.Presentation";
    private const string Headless = "dsun-headless"; // DarkSun.Host.Headless
    private const string Sdl = "DarkSun"; // DarkSun.Host.Sdl builds the program players start

    /// <summary>What each product assembly may reference among the product assemblies (dependencies point down, ARCHITECTURE.md "Layers").</summary>
    private static readonly Dictionary<string, string[]> MayReference = new()
    {
        [Core] = [],
        [Content] = [Core],
        [Persistence] = [Core, Content],
        [Presentation] = [Core, Content],
        [Headless] = [Core, Content, Persistence, Presentation],
        [Sdl] = [Core, Content, Persistence, Presentation],
    };

    /// <summary>The scan sees every use: no member or type token of the product code is left unresolved.</summary>
    [Fact]
    public void EveryTokenOfTheProductCodeResolves()
    {
        foreach (var name in Dependencies.Products)
        {
            Assert.NotEmpty(Dependencies.Uses(name));
        }
        Assert.Empty(Dependencies.Unresolved);
    }

    [Fact]
    public void EveryProductAssemblyHasARow()
    {
        Assert.Equal(Dependencies.Products.Order(), MayReference.Keys.Order());
    }

    [Fact]
    public void EachAssemblyReferencesOnlyTheLayersBelowIt()
    {
        var breaks = new List<string>();
        foreach (var name in Dependencies.Products)
        {
            foreach (var reference in References(name))
            {
                if (!MayReference[name].Contains(reference))
                {
                    breaks.Add($"{name} -> {reference}");
                }
            }
        }
        Assert.True(breaks.Count == 0, "references against the layers:\n" + string.Join("\n", breaks));
    }

    /// <summary>Nothing references a host program.</summary>
    [Fact]
    public void NothingReferencesAHost()
    {
        foreach (var name in Dependencies.Products)
        {
            Assert.DoesNotContain(Headless, References(name));
            Assert.DoesNotContain(Sdl, References(name));
        }
    }

    /// <summary>
    /// The rules are deterministic and do no I/O (ARCHITECTURE.md "Principles"): no file system, no console, no environment variable, no
    /// wall clock, no System.Random in the game rules (DarkSun.Core). Files come in through Content and Persistence, chance through
    /// the original's own generator (BorlandRandom), time through the game's clock.
    /// </summary>
    [Fact]
    public void TheRulesDoNoIoAndReadNoClock()
    {
        var breaks = Owners([Core], IsIoOrClock);
        Check(breaks, KnownIoOrClock, "I/O or the wall clock in the rules");
    }

    /// <summary>The places in the rules that do I/O or read the wall clock today, and why.</summary>
    private static readonly Dictionary<string, string> KnownIoOrClock = new();

    /// <summary>The views read no environment variable: the hosts set what a view needs before the game starts.</summary>
    [Fact]
    public void TheViewsReadNoEnvironment()
    {
        var breaks = Owners([Presentation], IsEnvironmentRead);
        Check(breaks, KnownEnvironmentReaders, "environment reads in the views");
    }

    /// <summary>The places in the views that read the environment today, and why.</summary>
    private static readonly Dictionary<string, string> KnownEnvironmentReaders = new();

    private static IEnumerable<string> References(string name) =>
        Dependencies.Load(name).GetReferencedAssemblies().Select(a => a.Name ?? "").Where(Dependencies.Products.Contains);

    private static readonly HashSet<string> IoTypes =
    [
        "System.IO.File", "System.IO.Directory", "System.IO.FileInfo", "System.IO.DirectoryInfo", "System.IO.FileStream",
        "System.IO.StreamReader", "System.IO.StreamWriter", "System.Console", "System.Random", "System.Diagnostics.Stopwatch",
    ];

    private static bool IsIoOrClock(Use use) =>
        use.Target.FullName is { } name
        && (IoTypes.Contains(name)
            || name is "System.DateTime" or "System.DateTimeOffset" && use.Member is "get_Now" or "get_UtcNow" or "get_Today"
            || name == "System.Environment" && use.Member.StartsWith("get_TickCount", StringComparison.Ordinal)
            || IsEnvironmentRead(use)
            || name == "System.Threading.Thread" && use.Member == "Sleep");

    private static bool IsEnvironmentRead(Use use) =>
        use.Target.FullName == "System.Environment" && use.Member.StartsWith("GetEnvironmentVariable", StringComparison.Ordinal);

    /// <summary>The types of <paramref name="assemblies"/> that make a use <paramref name="breaks"/> matches, each with its first such use.</summary>
    private static Dictionary<string, Use> Owners(string[] assemblies, Func<Use, bool> breaks)
    {
        var owners = new Dictionary<string, Use>();
        foreach (var assembly in assemblies)
        {
            foreach (var use in Dependencies.Uses(assembly).Where(breaks))
            {
                owners.TryAdd(use.Owner.FullName ?? use.Owner.Name, use);
            }
        }
        return owners;
    }

    private static void Check(Dictionary<string, Use> breaks, Dictionary<string, string> known, string what)
    {
        Assert.All(known.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
        var found = breaks.Keys.ToList();
        var added = found.Except(known.Keys).Order().Select(k => breaks[k].ToString()).ToList();
        var gone = known.Keys.Except(found).Order().ToList();
        Assert.True(added.Count == 0, $"new {what} (move the work where it belongs, or list it with its reason):\n" + string.Join("\n", added));
        Assert.True(gone.Count == 0, "known exceptions that no longer apply (take them off the list):\n" + string.Join("\n", gone));
    }
}
