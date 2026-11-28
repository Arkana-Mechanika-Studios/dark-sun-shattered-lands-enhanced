using DarkSun.Content.Gff;

namespace DarkSun.Host.Tests;

/// <summary>
/// A block-by-block comparison of two numbered saves (GFF archives): every chunk (type, id) is listed present or absent in each, and a chunk in both is compared byte
/// by byte; a difference is reported with its first offsets and count.
/// </summary>
internal static class SaveComparison
{
    /// <summary>One difference: the chunk and what differs.</summary>
    public sealed record Difference(string Chunk, string What, IReadOnlyList<int>? Offsets = null, byte[]? Original = null, byte[]? Actual = null);

    public static List<Difference> Compare(byte[] original, byte[] actual)
    {
        var a = Index(GffArchive.Parse(original));
        var b = Index(GffArchive.Parse(actual));
        var rows = new List<Difference>();
        foreach (var key in a.Keys.Union(b.Keys).Order(StringComparer.Ordinal))
        {
            if (!a.TryGetValue(key, out var x))
            {
                rows.Add(new(key, $"only in the C# save ({b[key].Length} bytes)"));
            }
            else if (!b.TryGetValue(key, out var y))
            {
                rows.Add(new(key, $"only in the original ({x.Length} bytes)"));
            }
            else if (x.Length != y.Length)
            {
                rows.Add(new(key, $"length: original {x.Length}, C# {y.Length}"));
            }
            else
            {
                var at = Enumerable.Range(0, x.Length).Where(i => x[i] != y[i]).ToList();
                if (at.Count > 0)
                {
                    rows.Add(new(key, $"{at.Count} byte(s) differ, first offsets {string.Join(",", at.Take(12))}: original {string.Join(",", at.Take(12).Select(i => x[i]))}, C# {string.Join(",", at.Take(12).Select(i => y[i]))}", at, x, y));
                }
            }
        }
        return rows;
    }

    /// <summary>
    /// The differences no evidence explains. Two are classified, both bytes of original undefined behaviour the projection shows too: block SAVE/4 (the route records) differs
    /// only in the bytes after a route's end marker (the original copies its whole 16-byte stack work buffer), and block SAVE/26 (the timed event queue) only in the nine payload
    /// bytes after an expiry event's owner and serial (the caller's uninitialised stack), where the C# holds zeros.
    /// </summary>
    public static List<Difference> Unexplained(IEnumerable<Difference> differences) => differences.Where(d => !Explained(d)).ToList();

    private const int RouteRecord = 28;
    private const int RouteSteps = 16;

    private static bool Explained(Difference d)
    {
        if (d.Offsets is null || d.Original is null || d.Actual is null)
        {
            return false;
        }
        switch (d.Chunk)
        {
            case "SAVE/4":
                return d.Offsets.All(o =>
                {
                    var record = o / RouteRecord * RouteRecord;
                    var rel = o - record;
                    var end = Enumerable.Range(0, RouteSteps).FirstOrDefault(i => d.Original[record + i] is 8 or 0xFF, -1);
                    return rel < RouteSteps && end >= 0 && rel > end;
                });
            case "SAVE/26":
                return d.Offsets.All(o => o is >= 8 and <= 15 && d.Actual[o] == 0);
            default:
                return false;
        }
    }

    private static Dictionary<string, byte[]> Index(GffArchive archive)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var type in archive.Types)
        {
            foreach (var chunk in archive.Chunks(type.Tag))
            {
                map[$"{type.Tag}/{chunk.Id}"] = archive.Read(chunk).ToArray();
            }
        }
        return map;
    }
}
