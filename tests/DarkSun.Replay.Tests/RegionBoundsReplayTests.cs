using System.Text.Json;
using DarkSun.Core.Frontend;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the two list cases of <c>oracle/contracts/allocation/geometry.json</c> (the bounds pass sub_3F746 at 0x34B46, the maintainers' notes (not published)) against
/// <see cref="GuiRegionBounds"/>: the region is filled with the case's rectangles, its bounds set to the case's "before" words, and the pass must leave the
/// recorded bounds and answer the recorded value. The cases use synthetic numbers, so they need no player files. The empty-region path has no original case.
/// </summary>
public sealed class RegionBoundsReplayTests(ITestOutputHelper output)
{
    private static GuiRectangle Rect(JsonElement words) => new(words[0].GetInt32(), words[1].GetInt32(), words[2].GetInt32(), words[3].GetInt32());

    [Fact]
    public void TheListBoundsCasesReplay()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "allocation", "geometry.json")));
        var failures = new List<string>();
        var replayed = 0;
        foreach (var c in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            var id = c.GetProperty("id").GetString()!;
            if (!id.StartsWith("rectangle-list-", StringComparison.Ordinal))
            {
                continue;
            }
            var region = new GuiRegion();
            foreach (var rectangle in c.GetProperty("inputs").GetProperty("rectangles").EnumerateArray())
            {
                region.Add(Rect(rectangle));
            }
            region.Bounds = Rect(c.GetProperty("before").GetProperty("bounds"));
            var (after, expected) = (c.GetProperty("after"), c.GetProperty("return_value").GetInt32());

            var actual = GuiRegionBounds.Recompute(region);

            if (actual != expected)
            {
                failures.Add($"{id}: answer original {expected}, C# {actual}");
            }
            if (region.Bounds != Rect(after.GetProperty("bounds")))
            {
                failures.Add($"{id}: bounds original {Rect(after.GetProperty("bounds"))}, C# {region.Bounds}");
            }
            if (region.Count != after.GetProperty("count").GetInt32())
            {
                failures.Add($"{id}: count original {after.GetProperty("count").GetInt32()}, C# {region.Count}");
            }
            replayed++;
        }
        output.WriteLine($"region bounds: {replayed} replayed");
        Assert.Empty(failures);
        Assert.Equal(2, replayed);
    }
}
