using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DarkSun.Host.Headless.Playthrough;
using Xunit;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The world half of projection dsun.playthrough-world.v1: every family of
/// <see cref="PlaythroughProjection.WorldFamilies"/> read from the C# session right after the load, compared with the observation's
/// <c>initial</c> (oracle/contracts/playthrough/party-sequence.json) in shape (keys, list lengths, JSON types) and value. A
/// difference is allowed only when it falls in a declared cause of <see cref="LoadCauses"/>; the declared ones are printed with their counts,
/// they are differences, not passes.
/// </summary>
public sealed class PlaythroughWorldProjectionTests(ITestOutputHelper output)
{
    /// <summary>Differences already present right after the load, with the reason each is not a C# load bug.</summary>
    private static readonly (Regex Cell, string Cause)[] LoadCauses =
    [
        (new(@"^actors\[\d+\]\.bitmap_cache_index:"),
            "the original's scene draw assigns animation cache slots to the visible actors before the capture; the C# world has none until a frame draws (the load invalidates them to -1, as the original's load does)"),
        (new(@"^(game_time|vm\.names\.29):"), "the original's scene has run frames before the captured boundary (game time 122); the C# keeps the saved 99 (name slot 0x29 is the same cell)"),
        (new(@"^map_flags\.64: original only tile 2989 "),
            "UNCERTAIN: tile (45,23), actor 301's own tile, carries bit 64 in the original after the scene's pre-capture frames; the C# unpack reproduces the saved bits exactly (save_unpack_visibility_bits) and has run no frame, so nothing sets it"),
        (new(@"^vm\.(active_chunk|active_type|chunk_id|chunk_type|context_depth|in_script|ip_slot|ip_ring\[1\]|last_opcode|storage_dirty):"),
            "the original's script machine still holds the state of its boot-time VM initialisation (MAS 99 entry 0, the maintainers' notes (not published): chunk 99 type 2, context depth 1, in-script 1, ip ring slot 1 at 326, dirty 1); the C# load runs no script, so its machine is idle (chunk 0)"),
    ];

    private static JsonObject Only(JsonObject all, IEnumerable<string> families)
    {
        var picked = new JsonObject();
        foreach (var family in families.Where(all.ContainsKey))
        {
            picked[family] = all[family]!.DeepClone();
        }
        return picked;
    }

    private static IEnumerable<string> TileDifferences(JsonNode? expected, JsonNode? actual)
    {
        if (expected is not JsonObject e || actual is not JsonObject a || e.Count != a.Count)
        {
            yield return "map_flags: shape differs";
            yield break;
        }
        foreach (var (mask, tiles) in e)
        {
            var want = tiles!.AsArray().Select(t => (int)t!).ToList();
            var have = a[mask]!.AsArray().Select(t => (int)t!).ToList();
            if (!want.SequenceEqual(want.Order()) || !have.SequenceEqual(have.Order()))
            {
                yield return $"map_flags.{mask}: not ascending";
            }
            foreach (var tile in want.Except(have))
            {
                yield return $"map_flags.{mask}: original only tile {tile} ({tile % 128},{tile / 128})";
            }
            foreach (var tile in have.Except(want))
            {
                yield return $"map_flags.{mask}: C# only tile {tile} ({tile % 128},{tile / 128})";
            }
        }
    }

    [Fact]
    public void EveryWorldFamilyIsProducedInTheObservationsShape()
    {
        var (c, reason) = PlaythroughCase.Load();
        if (c is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        var session = c.Open();
        var (state, unmodelled) = PlaythroughProjection.Project(session.Game);
        var families = PlaythroughProjection.WorldFamilies;
        Assert.True(!unmodelled.Any(families.Contains), "unmodelled: " + string.Join(", ", unmodelled.Where(families.Contains)));
        var expected = Only(c.Initial, families);
        Assert.Equal(families.Length, expected.Count);
        var actual = Only(state, families);
        // the tile lists compare as sets (a single extra tile would shift every later index of a positional comparison)
        var differences = PlaythroughCase.Differences(expected.Where(p => p.Key != "map_flags").Aggregate(new JsonObject(), (o, p) => { o[p.Key] = p.Value!.DeepClone(); return o; }),
            actual.Where(p => p.Key != "map_flags").Aggregate(new JsonObject(), (o, p) => { o[p.Key] = p.Value!.DeepClone(); return o; }));
        differences.AddRange(TileDifferences(expected["map_flags"], actual["map_flags"]));
        output.WriteLine($"{differences.Count} differences over {families.Length} families");
        var unexplained = new List<string>();
        foreach (var group in differences.GroupBy(d => LoadCauses.FirstOrDefault(x => x.Cell.IsMatch(d)).Cause ?? "(unexplained)"))
        {
            output.WriteLine($"  {group.Count()} cells: {group.Key}");
            foreach (var shape in group.GroupBy(d => Regex.Replace(d[..d.IndexOf(':')], @"\[\d+\]", "[]")))
            {
                output.WriteLine($"    {shape.Count(),5} {shape.Key}   e.g. {shape.First()}");
            }
            if (group.Key == "(unexplained)")
            {
                unexplained.AddRange(group);
            }
        }
        Assert.True(unexplained.Count == 0, $"{unexplained.Count} undeclared differences, first: {string.Join("; ", unexplained.Take(5))}");
    }
}
