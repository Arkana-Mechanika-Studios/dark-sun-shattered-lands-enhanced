using System.Text.Json;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The frame encoding of the world observations on the original's own
/// scene files: frame zero is complete at the declared types, later frames merge by index, and every value is held at its type.
/// This is the shared reader the world replays build on; it does not replay anything itself.
/// </summary>
public sealed class WorldFrameStateTests(ITestOutputHelper output)
{
    [Fact]
    public void ScenesMergeFrameByFrameAtTheirDeclaredTypes()
    {
        var contracts = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts");
        var scenes = 0;
        foreach (var directory in new[] { "world_frame", "world_click", "world_draw" })
        {
            var types = WorldFrameTypes.Load(Path.Combine(contracts, directory, "types.json"));
            foreach (var path in Directory.EnumerateFiles(Path.Combine(contracts, directory), "*.json")
                .Where(p => !Path.GetFileName(p).Equals("types.json", StringComparison.Ordinal) && !Path.GetFileName(p).Equals("scenes.json", StringComparison.Ordinal)
                    && !Path.GetFileName(p).Equals("index.json", StringComparison.Ordinal)
                    && Path.GetFileName(p).Contains('-', StringComparison.Ordinal)))
            {
                using var scene = JsonDocument.Parse(File.ReadAllText(path));
                if (!scene.RootElement.TryGetProperty("frames", out var frames))
                {
                    continue;
                }
                var world = new WorldFrameState(types);
                var first = true;
                foreach (var frame in frames.EnumerateArray())
                {
                    var state = frame.GetProperty("state");
                    world.Apply(state);
                    if (first)
                    {
                        // frame zero names its scalars; every one of them is then held at its declared type
                        foreach (var scalar in state.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number))
                        {
                            Assert.True(types.Scalar(scalar.Name) is not null, $"{Path.GetFileName(path)}: scalar {scalar.Name} has no declared type");
                        }
                        first = false;
                    }
                }
                foreach (var (name, value) in world.Scalars)
                {
                    var type = types.Scalar(name)!;
                    Assert.Equal(WorldFrameTypes.Normalize(type, value), value);
                }
                scenes++;
                output.WriteLine($"{directory}/{Path.GetFileName(path)}: {frames.GetArrayLength()} frames, {world.Rows["actors"].Count} actor rows, " +
                    $"{world.Rows["catalog"].Count} catalog rows, {world.Visible.Count} visible rows");
            }
        }
        Assert.True(scenes >= 3, $"only {scenes} scenes read");
    }

    [Fact]
    public void RowsMergeByIndexAndScalarsReplace()
    {
        var types = WorldFrameTypes.Load(Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "world_frame", "types.json"));
        var world = new WorldFrameState(types);
        world.Apply(JsonDocument.Parse("{\"clock\":65535,\"catalog\":[{\"index\":7,\"kind\":2,\"pool_index\":6}],\"actors\":[{\"index\":0,\"animation\":61,\"animation_frame\":3}]}").RootElement);
        world.Apply(JsonDocument.Parse("{\"clock\":70000,\"catalog\":[{\"index\":7,\"pool_index\":-5},{\"index\":8,\"kind\":1}],\"actors\":[{\"index\":0,\"animation_frame\":4}]}").RootElement);
        Assert.Equal(70000, world.Scalars["clock"]);
        Assert.Equal(2, world.Rows["catalog"][7]["kind"][0]);
        Assert.Equal(-5, world.Rows["catalog"][7]["pool_index"][0]);
        Assert.Equal(1, world.Rows["catalog"][8]["kind"][0]);
        Assert.Equal(61, world.Rows["actors"][0]["animation"][0]);
        Assert.Equal(4, world.Rows["actors"][0]["animation_frame"][0]);
    }
}
