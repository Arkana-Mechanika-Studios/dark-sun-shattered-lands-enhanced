using System.Text.Json;

namespace DarkSun.Content.Tests;

/// <summary>
/// docs/source-map/map.csv (docs/TRACEABILITY.md): every coordinate a row lists is cited in that row's C# file,
/// and the row's status is the one the unpublished C reconstruction gives the function at its main coordinate
/// (the unpublished C reconstruction's symbol tables: C source "matched", symbolic assembly "asm"). The reconstruction is not part of every checkout:
/// without the unpublished C reconstruction's symbol tables the citations are still checked and the statuses are not.
/// </summary>
public sealed class SourceMapTests
{
    private static readonly string Rewrite = Find("DarkSun.slnx");

    [Fact]
    public void EveryRowIsCitedInItsFileWithItsStatus()
    {
        var owners = Owners();
        var rows = File.ReadAllLines(Path.Combine(Rewrite, "docs", "source-map", "map.csv")).Skip(1)
            .Where(l => l.Length > 0).Select(l => l.Split(',')).ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var (csharp, file, original, coordinate, status) = (row[0], row[1], row[2], row[3], row[4]);
            var source = File.ReadAllText(Path.Combine(Rewrite, file));
            foreach (var c in original.Split(';'))
            {
                Assert.True(source.Contains(c, StringComparison.OrdinalIgnoreCase), $"{csharp}: {file} does not cite {c}");
            }
            if (owners is not null && coordinate.StartsWith("exe 0x", StringComparison.Ordinal))
            {
                var offset = Convert.ToInt64(coordinate[6..], 16);
                Assert.True(owners.TryGetValue(offset, out var kind), $"{csharp}: no reconstructed function starts at {coordinate}");
                Assert.Equal(kind, status);
            }
        }
    }

    /// <summary>The start offset of every reconstructed function and its status; null when the checkout has no reconstruction.</summary>
    private static Dictionary<long, string>? Owners()
    {
        if (TryFind("symbols") is not { } root || !File.Exists(Path.Combine(root, "symbols", "matching.json")))
        {
            return null;
        }
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "symbols", "matching.json")));
        var owners = new Dictionary<long, string>();
        foreach (var source in json.RootElement.GetProperty("sources").EnumerateArray())
        {
            var kind = Kind(source.GetProperty("path").GetString()!);
            foreach (var placement in source.GetProperty("placements").EnumerateArray())
            {
                var members = placement.TryGetProperty("members", out var m) ? m.EnumerateArray().ToList() : [placement];
                foreach (var member in members)
                {
                    if (member.TryGetProperty("file_offset", out var at))
                    {
                        owners.TryAdd(at.GetInt64(), kind);
                    }
                }
            }
        }
        return owners;
    }

    /// <summary>
    /// "matched" for C, "asm" for symbolic assembly, including byte-identical TASM carried in a .c file
    /// (such carriers start by saying so).
    /// </summary>
    private static string Kind(string path)
    {
        if (!path.EndsWith(".c", StringComparison.OrdinalIgnoreCase))
        {
            return "asm";
        }
        var file = Path.Combine(Find("symbols"), path);
        return File.Exists(file) && File.ReadLines(file).Take(3).Any(l => l.Contains("symbolic TASM", StringComparison.Ordinal))
            ? "asm" : "matched";
    }

    /// <summary>The nearest enclosing folder of the test that contains the given entry.</summary>
    private static string Find(string entry) => TryFind(entry) ?? throw new DirectoryNotFoundException($"{entry} not found above {AppContext.BaseDirectory}");

    private static string? TryFind(string entry)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, entry)) || Directory.Exists(Path.Combine(folder.FullName, entry)))
            {
                return folder.FullName;
            }
            var rewrite = Path.Combine(folder.FullName);
            if (File.Exists(Path.Combine(rewrite, entry)))
            {
                return rewrite;
            }
        }
        return null;
    }
}
