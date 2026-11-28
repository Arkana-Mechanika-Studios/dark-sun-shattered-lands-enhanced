using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's captured world calls (oracle/contracts/world_stops) against <see cref="GameWorld"/>.
/// So far world_get_range: the catalog, the actors' cached positions and the name slots come from the case; record
/// pools are empty (the captures do not record external ids, so no negative selector matches).
/// </summary>
public sealed class WorldReplayTests(ITestOutputHelper output)
{
    [Fact]
    public void GetRangeCasesReplayToTheOriginalsResult()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "world_stops");
        var archive = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var library = new ScriptLibrary(archive);
        var layout = library.ReadObjectLayout();
        var values = new FixtureValues(FixtureValues.Pool(Path.Combine(root, "values.json")), library);
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "cases", "1f640.json")));
        var failures = new List<string>();
        var passed = 0;
        foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray().Where(c => c.GetProperty("complete").GetBoolean()))
        {
            var input = c.GetProperty("input");
            var expected = c.GetProperty("expected");
            var catalog = values.Bytes(input, "object_catalog");
            var pools = Enumerable.Range(1, ObjectLayout.Kinds).Select(k => (byte[]?)new byte[0x10000]).ToArray();
            var store = new ObjectStore(layout, catalog, pools) { LastType = (byte)values.Int(input, "field_format") };
            var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
            for (var a = 0; a < ActorTable.Capacity; a++)
            {
                if (input.TryGetProperty($"actor_{a}_x", out _))
                {
                    actors.SetCachedPosition(a, (ushort)values.Int(input, $"actor_{a}_x"), (ushort)values.Int(input, $"actor_{a}_y"));
                }
            }
            var names = new WorldRegisters();
            foreach (var slot in Enumerable.Range(0x20, 13))
            {
                names.Write(slot, values.Int(input, $"name_{slot:x2}"));
            }
            var world = new GameWorld(store, actors, names, new TriggerTable(0), new LoggedScriptWorld(_ => { }));
            var range = world.GetRange(values.Int(input, "source"), values.Int(input, "selector"));
            var state = expected.GetProperty("state");
            var differences = new List<string>();
            if (range != expected.GetProperty("return_value").GetInt32())
            {
                differences.Add($"range {range} (original {expected.GetProperty("return_value").GetInt32()})");
            }
            foreach (var slot in Enumerable.Range(0x20, 13).Where(s => names.Read(s) != values.Int(state, $"name_{s:x2}")))
            {
                differences.Add($"name {slot:x2} = {names.Read(slot)} (original {values.Int(state, $"name_{slot:x2}")})");
            }
            if (store.LastType != values.Int(state, "field_format"))
            {
                differences.Add($"field format {store.LastType} (original {values.Int(state, "field_format")})");
            }
            if (!store.Catalog.SequenceEqual(values.Bytes(state, "object_catalog")))
            {
                differences.Add("the catalog changed");
            }
            if (differences.Count == 0)
            {
                passed++;
            }
            else
            {
                failures.Add($"case {c.GetProperty("id").GetString()}: {string.Join("; ", differences)}");
            }
        }
        output.WriteLine($"world_get_range: {passed} cases replay exactly, {failures.Count} differ");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.True(passed >= 16, $"only {passed} cases replayed");
    }
}
