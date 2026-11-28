using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The common shell of the replays of the recording track's original-engine boundary packets (oracle/contracts/unverified, oracle/contracts/presentation_gaps): reads a packet,
/// checks it against the player's executable (the executable hash and the bytes of every function the packet names, so the packet is the one the
/// ports are compared with), keeps the tally of replayed, equal, documented-divergent and not-replayable cases, and fails with every difference listed.
/// A case a port cannot express is reported NOT REPLAYABLE with the reason and never counts as equal.
/// </summary>
internal sealed class OriginalCasePacket
{
    private readonly ITestOutputHelper _output;
    private readonly List<string> _failures = [];
    private readonly List<string> _notReplayable = [];
    private readonly List<string> _documented = [];
    private int _replayed;
    private int _equal;

    private OriginalCasePacket(ITestOutputHelper output, string name, JsonElement root)
    {
        (_output, Name, Root) = (output, name, root);
    }

    /// <summary>The packet's file name.</summary>
    public string Name { get; }

    /// <summary>The packet's JSON.</summary>
    public JsonElement Root { get; }

    /// <summary>The player's game folder, or null.</summary>
    public string? Game { get; private set; }

    /// <summary>The player's executable, or null when the game is not at hand.</summary>
    public byte[]? Exe { get; private set; }

    public static OriginalCasePacket Load(ITestOutputHelper output, string folder, string file)
    {
        var path = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", folder, file);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var packet = new OriginalCasePacket(output, folder + "/" + file, document.RootElement.Clone());
        packet.Bind();
        return packet;
    }

    private void Bind()
    {
        Game = GameDirectory.Locate();
        if (Game is null || !File.Exists(Path.Combine(Game, "DSUN.EXE")))
        {
            _output.WriteLine($"{Name}: the player's game is not at hand; the packet's executable and function bindings are NOT CHECKED");
            return;
        }
        Exe = TestInputs.ReadGameFile(Path.Combine(Game, "DSUN.EXE"));
        if (Hash(Exe) != Root.GetProperty("exe_sha256").GetString())
        {
            _failures.Add($"{Name}: DSUN.EXE is not the executable the cases were captured from");
            return;
        }
        if (!Root.TryGetProperty("functions", out var functions))
        {
            return;
        }
        foreach (var function in functions.EnumerateArray())
        {
            var (offset, size) = (function.GetProperty("file_offset").GetInt32(), function.GetProperty("size").GetInt32());
            if (Hash(Exe[offset..(offset + size)]) != function.GetProperty("sha256").GetString())
            {
                _failures.Add($"{Name}: {function.GetProperty("name").GetString()}: the function bytes differ from the captured ones");
            }
        }
    }

    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The cases of the packet.</summary>
    public IEnumerable<JsonElement> Cases => Root.GetProperty("cases").EnumerateArray();

    /// <summary>The cases of one function, by its file offset.</summary>
    public IEnumerable<JsonElement> CasesAt(int offset) => Cases.Where(c => c.GetProperty("file_offset").GetInt32() == offset);

    public static string Id(JsonElement c) => c.GetProperty("id").GetString()!;

    /// <summary>The integer value of the case's recorded return.</summary>
    public static long Returned(JsonElement c) => c.GetProperty("returned").GetProperty("value").GetInt64();

    /// <summary>The numbers of a JSON array.</summary>
    public static long[] Numbers(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetInt64())];

    /// <summary>A case compared; <paramref name="problems"/> are the differences (none: equal).</summary>
    public void Compared(string id, params string[] problems)
    {
        _replayed++;
        var found = problems.Where(p => p.Length > 0).ToArray();
        _equal += found.Length == 0 ? 1 : 0;
        foreach (var problem in found)
        {
            _failures.Add($"{id}: {problem}");
        }
    }

    /// <summary>A case compared whose difference is a documented one (the C# says so at its site); it is counted apart and does not fail.</summary>
    public void Documented(string id, string why, params string[] problems)
    {
        _replayed++;
        if (problems.Any(p => p.Length > 0))
        {
            _documented.Add($"{id}: {why} ({string.Join("; ", problems.Where(p => p.Length > 0))})");
        }
        else
        {
            _failures.Add($"{id}: documented as different ({why}) but the C# now agrees: remove the documentation");
        }
    }

    /// <summary>A case the port cannot express.</summary>
    public void NotReplayable(string id, string reason) => _notReplayable.Add($"{id}: {reason}");

    /// <summary>A checked value; the empty string when equal.</summary>
    public static string Check(string what, long original, long actual) => original == actual ? "" : $"{what} original {original}, C# {actual}";

    public static string Check(string what, string original, string actual) => original == actual ? "" : $"{what} original '{original}', C# '{actual}'";

    public static string Check(string what, IEnumerable<long> original, IEnumerable<long> actual)
    {
        var (a, b) = (original.ToArray(), actual.ToArray());
        return a.SequenceEqual(b) ? "" : $"{what} original [{string.Join(",", a)}], C# [{string.Join(",", b)}]";
    }

    /// <summary>Prints the tally and fails when any case differs without documentation.</summary>
    public void Finish()
    {
        _output.WriteLine($"{Name}: {_replayed} replayed, {_equal} equal, "
            + $"{_documented.Count} documented differences, {_notReplayable.Count} NOT REPLAYABLE, {_failures.Count} failures");
        foreach (var line in _documented)
        {
            _output.WriteLine("DOCUMENTED DIFFERENCE " + line);
        }
        foreach (var line in _notReplayable)
        {
            _output.WriteLine("NOT REPLAYABLE " + line);
        }
        Assert.True(_failures.Count == 0, string.Join(Environment.NewLine, _failures));
    }

    /// <summary>The number of replayed cases (the equal and the differing ones).</summary>
    public int Replayed => _replayed;
}
