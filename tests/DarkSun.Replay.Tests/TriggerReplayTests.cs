using System.Buffers.Binary;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's captured AttackList calls (oracle/contracts/world_stops/cases/0b946.json) at the
/// trigger table: the captured pool (its first 64 nodes), free head and list heads, the registration the handler
/// built (its packet, captured as VM 3781:00FD..0103), inserted by <see cref="TriggerTable"/>, give the original's
/// pool, free head and heads.
/// </summary>
public sealed class TriggerReplayTests(ITestOutputHelper output)
{
    private const int CapturedNodes = 64;

    [Fact]
    public void AttackTriggerInsertsReplayToTheOriginalsTable()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "world_stops");
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var values = new FixtureValues(FixtureValues.Pool(Path.Combine(root, "values.json")), library);
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "cases", "0b946.json")));
        var failures = new List<string>();
        var passed = 0;
        foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray().Where(c => c.GetProperty("complete").GetBoolean()))
        {
            var input = c.GetProperty("input");
            var expected = c.GetProperty("expected").GetProperty("state");
            var table = Table(values, input);
            var packet = values.Ints(expected, "trigger_arguments");
            var trigger = new TriggerRegistration((ushort)packet[0], (short)packet[1], (short)packet[2], 0, 0, 0, 0,
                values.Int(expected, "trigger_from_master") == 1);
            string? outcome;
            try
            {
                table.Insert(TriggerList.Attack, trigger);
                outcome = Compare(table, Table(values, expected));
            }
            catch (ScriptFatalException e)
            {
                outcome = "the insert reached a node past the captured 64: " + e.Message;
            }
            if (outcome is null)
            {
                passed++;
            }
            else
            {
                failures.Add($"case {c.GetProperty("id").GetString()}: {outcome}");
            }
        }
        output.WriteLine($"AttackList inserts: {passed} replay exactly, {failures.Count} differ");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.True(passed >= 10, $"only {passed} cases replayed");
    }

    /// <summary>The captured table: the pool's first 64 nodes, the free head, and the heads (unaligned words in 377E).</summary>
    private static TriggerTable Table(FixtureValues values, JsonElement state)
    {
        var words = values.Ints(state, "trigger_heads");
        var segment = new byte[words.Length * 2];
        for (var i = 0; i < words.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(segment.AsSpan(2 * i), (short)words[i]);
        }
        var heads = Enum.GetValues<TriggerList>().ToDictionary(l => l, l => BinaryPrimitives.ReadInt16LittleEndian(segment.AsSpan((int)l)));
        return new TriggerTable(values.Bytes(state, "trigger_pool_first_64"), values.Int(state, "trigger_free_head"), heads);
    }

    private static string? Compare(TriggerTable ours, TriggerTable theirs)
    {
        var differences = new List<string>();
        if (ours.FreeHead != theirs.FreeHead)
        {
            differences.Add($"free head {ours.FreeHead} (original {theirs.FreeHead})");
        }
        differences.AddRange(Enum.GetValues<TriggerList>().Where(l => ours.Head(l) != theirs.Head(l))
            .Select(l => $"{l} head {ours.Head(l)} (original {theirs.Head(l)})"));
        for (var node = 0; node < CapturedNodes; node++)
        {
            if (!ours.Node(node).SequenceEqual(theirs.Node(node)))
            {
                differences.Add($"node {node} differs");
            }
        }
        return differences.Count == 0 ? null : string.Join("; ", differences.Take(6));
    }
}
