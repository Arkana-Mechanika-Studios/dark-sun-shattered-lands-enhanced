using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.World;
using DarkSun.Core.World;
using DarkSun.Host.Headless;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The recording track's native sweep follow-up (oracle/contracts/sweep/native-followup, the maintainers' notes (not published) and 3): seven CallGlobal entries
/// the C# sweep stopped on, each run on the three numbered saves. Nine returned natively: GPL12:1 and 41:1227 on every save, whose LineOfSight reads map points
/// outside the 128 x 98 grid (the party stands at (132,102)), and on the desert save GPL14:1581, 14:1587 and 114:2702, which nest 49 contexts deep. The other
/// twelve hit the capture's wall bound and decide nothing.
/// </summary>
/// <remarks>
/// The bytes past the map are heap memory next to the map's allocation and differ per save (arena (131,101) = 20, desert (131,102) = 31, Whitesands
/// (132,101) = 221): each case gives the C# world the bytes its native run read (<see cref="GameWorld.MapNeighbourhood"/>), as the recorded
/// <c>outside_map_reads</c>. The deep nesting is declared, not replayed: the original's context arrays hold 16 entries and are written without a bound
/// (the unpublished byte-exact C reconstruction vm_set_context), so contexts 16 to 49 overwrite the VM's other cells in segment 3781 (the type array from 3781:01B9,
/// the chunk array from 3781:027D into the IP ring at 3781:0295); the C# stops such a script at the 16th context.
/// </remarks>
public sealed class EventLockstepSweepFollowupTests(ITestOutputHelper output)
{
    private static string? FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return dir.FullName;
            }
        }
        return null;
    }

    private static string Sha(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private sealed record Case(JsonObject Request, JsonObject Native, SaveGame Save, string Game)
    {
        public SaveBank Bank => Save.Banks[0];
    }

    private Case? Locate(string id)
    {
        var root = FindRoot();
        var game = GameDirectory.Locate();
        if (root is null || game is null || !File.Exists(Path.Combine(game, "DSUN.EXE")))
        {
            output.WriteLine($"{id}: NOT REPLAYABLE: the project folder or the player's game is not at hand");
            return null;
        }
        var folder = Path.Combine(root, "oracle", "contracts", "sweep", "native-followup");
        if (!File.Exists(Path.Combine(folder, "observation.json.gz")))
        {
            output.WriteLine($"{id}: NOT REPLAYABLE: the native follow-up observation is not in this checkout");
            return null;
        }
        using var gz = new GZipStream(File.OpenRead(Path.Combine(folder, "observation.json.gz")), CompressionMode.Decompress);
        var observation = JsonNode.Parse(gz)!.AsObject();
        foreach (var context in observation["contexts"]!.AsArray())
        {
            foreach (var row in context!["events"]!.AsArray())
            {
                if ((string)row!["event"]!["id"]! != id)
                {
                    continue;
                }
                var request = (JsonObject)context["request"]!.DeepClone();
                var wanted = (string)request["save"]!["sha256"]!;
                var save = TestInputs.AllSaves().FirstOrDefault(f => Sha(File.ReadAllBytes(f)) == wanted);
                if (save is null)
                {
                    output.WriteLine($"{id}: NOT REPLAYABLE: no the maintainers' saved games has the sha256 {wanted[..8]} of the case's numbered save");
                    return null;
                }
                if ((string)request["exe_sha256"]! != Sha(File.ReadAllBytes(Path.Combine(game, "DSUN.EXE"))))
                {
                    output.WriteLine($"{id}: NOT REPLAYABLE: the player's DSUN.EXE is not the one the case was captured from");
                    return null;
                }
                foreach (var (name, hash) in request["archives"]!.AsObject())
                {
                    var path = Path.Combine(game, name);
                    if (File.Exists(path) && Sha(File.ReadAllBytes(path)) != (string)hash!)
                    {
                        output.WriteLine($"{id}: NOT REPLAYABLE: the player's {name} is not the captured archive");
                        return null;
                    }
                }
                request["events"] = new JsonArray(row["event"]!.DeepClone());
                request["save"]!["path"] = save;
                return new Case(request, row.AsObject(), SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))), game);
            }
        }
        throw new InvalidOperationException($"the follow-up has no event {id}");
    }

    /// <summary>The bytes past the map the native run read, by segment offset.</summary>
    private static MapNeighbourhood? Neighbourhood(JsonObject native)
    {
        var reads = native["native_diagnostic"]?["outside_map_reads"]?.AsArray();
        if (reads is null || reads.Count == 0)
        {
            return null;
        }
        var bytes = new Dictionary<ushort, byte>();
        ushort? pointer = null;
        foreach (var read in reads)
        {
            var offset = (ushort)(int)read!["map_pointer"]!["offset"]!;
            Assert.True(pointer is null || pointer == offset);
            pointer = offset;
            bytes[(ushort)(int)read["read_offset"]!] = (byte)(int)read["value"]!;
            Assert.Equal((ushort)(offset + (int)read["y"]! * RegionGrid.Width + (int)read["x"]!), (ushort)(int)read["read_offset"]!);
        }
        return new MapNeighbourhood(pointer!.Value, bytes);
    }

    /// <summary>Runs the case; the neighbourhood travels in the request's <c>map_neighbourhood</c> (docs/LOCKSTEP_HOST.md).</summary>
    private static JsonObject Execute(Case c, MapNeighbourhood? neighbourhood)
    {
        GffArchive Read(string file) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(c.Game, file)));
        var (gpl, segobj, resource) = (Read("GPLDATA.GFF"), Read("SEGOBJEX.GFF"), Read("RESOURCE.GFF"));
        var region = Read($"RGN{SavedWorld.RegionNumber(c.Bank):X2}.GFF");
        var request = (JsonObject)c.Request.DeepClone();
        if (neighbourhood is not null)
        {
            request["map_neighbourhood"] = new JsonObject
            {
                ["pointer_offset"] = neighbourhood.PointerOffset,
                ["bytes"] = new JsonArray(neighbourhood.Bytes.Select(b => (JsonNode)new JsonObject { ["offset"] = b.Key, ["value"] = b.Value }).ToArray()),
            };
        }
        return EventLockstep.Execute(EventRequest.Parse(request), "followup", c.Bank, gpl, region, new GameResources(segobj, resource),
            new BitmapSizes(resource, segobj, gpl, region), null, null, c.Game, c.Save);
    }

    [Theory]
    [InlineData("arena-0001")]       // GPL12:1
    [InlineData("arena-0004")]       // GPL41:1227
    [InlineData("desert-0001")]
    [InlineData("desert-0004")]
    [InlineData("whitesands-0001")]
    [InlineData("whitesands-0004")]
    public void AGetlosPastTheGridReadsTheNativeNeighbourhoodAndEndsInTheRecordedStateAndTiming(string id)
    {
        if (Locate(id) is not { } c)
        {
            return;
        }
        Assert.Equal("ran", (string)c.Native["status"]!);
        var neighbourhood = Neighbourhood(c.Native);
        Assert.NotNull(neighbourhood);
        var actual = Execute(c, neighbourhood)["events"]![0]!.AsObject();
        Assert.True((string)actual["status"]! == "ran", $"{id}: {actual["status"]} {actual["reason"]}");
        Assert.Equal((string)c.Native["strict_state_sha256"]!, CombatCase.CanonicalHash(actual["state"]!));
        Assert.Equal(CombatCase.CanonicalHash(c.Native["timing"]!), CombatCase.CanonicalHash(actual["timing"]!));
        output.WriteLine($"{id}: state hash and timing equal the native ones; bytes past the map {string.Join(", ", neighbourhood.Bytes.Select(b => $"{b.Key}={b.Value}"))}");
    }

    /// <summary>
    /// Without recorded bytes the game's own layout answers: the UI font the native heap places after the map (MapNeighbourhood.FontAfterMap, the
    /// getlos-verification evidence), which gives the recorded state and timing for all six events.
    /// </summary>
    [Theory]
    [InlineData("arena-0001")]
    [InlineData("arena-0004")]
    [InlineData("desert-0001")]
    [InlineData("desert-0004")]
    [InlineData("whitesands-0001")]
    [InlineData("whitesands-0004")]
    public void WithoutRecordedBytesTheFontAfterTheMapGivesTheRecordedStateAndTiming(string id)
    {
        if (Locate(id) is not { } c)
        {
            return;
        }
        var actual = Execute(c, null)["events"]![0]!.AsObject();
        Assert.True((string)actual["status"]! == "ran", $"{id}: {actual["status"]} {actual["reason"]}");
        Assert.Equal((string)c.Native["strict_state_sha256"]!, CombatCase.CanonicalHash(actual["state"]!));
        Assert.Equal(CombatCase.CanonicalHash(c.Native["timing"]!), CombatCase.CanonicalHash(actual["timing"]!));
    }

    /// <summary>
    /// The desert save's GPL14:1581, 14:1587 and 114:2702 return natively after nesting 49 contexts (the original writes its 16-entry context arrays without a
    /// bound); the C# stops them at the 16th context with a fatal error. Declared, not equal.
    /// </summary>
    [Theory]
    [InlineData("desert-0002")]
    [InlineData("desert-0003")]
    [InlineData("desert-0005")]
    public void DeepNestingIsADeclaredDivergence(string id)
    {
        if (Locate(id) is not { } c)
        {
            return;
        }
        Assert.Equal("ran", (string)c.Native["status"]!);
        Assert.Equal(49, (int)c.Native["native_diagnostic"]!["maximum_context_depth"]!);
        var actual = Execute(c, null)["events"]![0]!.AsObject();
        Assert.Equal("fatal", (string)actual["status"]!);
        Assert.Contains("16 contexts", (string)actual["reason"]!);
        output.WriteLine($"{id}: DIVERGENCE declared: native returns after 49 nested contexts, the C# stops at 16");
    }

    /// <summary>The twelve attempts that hit the capture's wall bound decide nothing.</summary>
    [Fact]
    public void TheWallBoundedAttemptsAreNotReplayable()
    {
        var root = FindRoot();
        if (root is null)
        {
            return;
        }
        if (!File.Exists(Path.Combine(root, "oracle", "contracts", "sweep", "native-followup", "observation.json.gz")))
        {
            output.WriteLine("NOT REPLAYABLE: the native follow-up observation is not in this checkout");
            return;
        }
        using var gz = new GZipStream(File.OpenRead(Path.Combine(root, "oracle", "contracts", "sweep", "native-followup", "observation.json.gz")),
            CompressionMode.Decompress);
        var observation = JsonNode.Parse(gz)!.AsObject();
        var statuses = observation["contexts"]!.AsArray().SelectMany(context => context!["events"]!.AsArray())
            .GroupBy(row => (string)row!["status"]!).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(9, statuses["ran"]);
        Assert.Equal(12, statuses["unsupported"]);
        output.WriteLine("12 wall-bounded native attempts: NOT REPLAYABLE (capture limit)");
    }
}
