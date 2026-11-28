using System.Diagnostics.CodeAnalysis;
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
/// The recording track's native LineOfSight verification (oracle/contracts/sweep/getlos-verification, the maintainers' notes (not published)): the 73
/// save-specific requests the C# sweep stopped on with a line of sight past the grid, run natively up to the first off-grid LineOfSight return. 49 attempts
/// recorded their reads past the grid (1,753 reads), one script returned whole (desert GPL8:1), 24 were bounded before any line of sight.
/// </summary>
/// <remarks>
/// The C# reads past the grid from the UI font the native heap places after the map (<see cref="MapNeighbourhood.FontAfterMap"/>, set by the game's
/// set-up from the player's RESOURCE.GFF), with no recorded bytes supplied. Every recorded read (point and value, in order) must be a prefix of the
/// C#'s reads in the same event (the native run stops after the first off-grid LineOfSight return; the C# goes on); the whole returned script must equal the
/// native strict state hash and timing.
/// </remarks>
public sealed class EventLockstepGetlosVerificationTests(ITestOutputHelper output)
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

    /// <summary>Records every segment offset the line of sight looks up past the grid and finds no explicit byte for (the font answers).</summary>
    private sealed class Recorder : IReadOnlyDictionary<ushort, byte>
    {
        public List<ushort> Offsets { get; } = [];
        public bool TryGetValue(ushort key, [MaybeNullWhen(false)] out byte value)
        {
            Offsets.Add(key);
            value = 0;
            return false;
        }
        public byte this[ushort key] => throw new KeyNotFoundException();
        public IEnumerable<ushort> Keys => [];
        public IEnumerable<byte> Values => [];
        public int Count => 0;
        public bool ContainsKey(ushort key) => false;
        public IEnumerator<KeyValuePair<ushort, byte>> GetEnumerator() => Enumerable.Empty<KeyValuePair<ushort, byte>>().GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void TheReadsPastTheGridAreTheFontAfterTheMapInEveryNativeAttempt()
    {
        var root = FindRoot();
        var game = GameDirectory.Locate();
        if (root is null || game is null || !File.Exists(Path.Combine(game, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the project folder or the player's game is not at hand");
            return;
        }
        if (!File.Exists(Path.Combine(root, "oracle", "contracts", "sweep", "getlos-verification", "observation.json.gz")))
        {
            output.WriteLine("NOT REPLAYABLE: the getlos verification observation is not in this checkout");
            return;
        }
        var byHash = TestInputs.AllSaves().GroupBy(f => Sha(File.ReadAllBytes(f))).ToDictionary(g => g.Key, g => g.First());
        GffArchive Read(string file) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, file)));
        var (gpl, segobj, resource) = (Read("GPLDATA.GFF"), Read("SEGOBJEX.GFF"), Read("RESOURCE.GFF"));
        using var gz = new GZipStream(File.OpenRead(Path.Combine(root, "oracle", "contracts", "sweep", "getlos-verification", "observation.json.gz")),
            CompressionMode.Decompress);
        var observation = JsonNode.Parse(gz)!.AsObject();
        var (attempts, compared, reads, whole, bounded, skipped) = (0, 0, 0, 0, 0, 0);
        var failures = new List<string>();
        foreach (var context in observation["contexts"]!.AsArray())
        {
            var wanted = (string)context!["request"]!["save"]!["sha256"]!;
            if (!byHash.TryGetValue(wanted, out var savePath))
            {
                output.WriteLine($"{context["id"]}: NOT REPLAYABLE: no the maintainers' saved games has the sha256 {wanted[..8]}");
                skipped += context["events"]!.AsArray().Count;
                continue;
            }
            var save = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath)));
            var bank = save.Banks[0];
            var region = Read($"RGN{SavedWorld.RegionNumber(bank):X2}.GFF");
            foreach (var row in context["events"]!.AsArray())
            {
                attempts++;
                var id = (string)row!["event"]!["id"]!;
                var native = row["native_diagnostic"]!["outside_map_reads"]!.AsArray();
                var returned = (string)row["status"]! == "ran";
                if (native.Count == 0 && !returned)
                {
                    bounded++;   // the native run was bounded before any line of sight: nothing to compare
                    continue;
                }
                var request = (JsonObject)context["request"]!.DeepClone();
                request["events"] = new JsonArray(row["event"]!.DeepClone());
                request["save"]!["path"] = savePath;
                var recorder = new Recorder();
                MapNeighbourhood? layout = null;
                var response = EventLockstep.Execute(EventRequest.Parse(request), "getlos", bank, gpl, region, new GameResources(segobj, resource),
                    new BitmapSizes(resource, segobj, gpl, region), null, (step, world, _) =>
                    {
                        if (step == "<loaded>")
                        {
                            layout = world.MapNeighbourhood;
                            world.MapNeighbourhood = new MapNeighbourhood(4, recorder, layout!.Font);
                        }
                    }, game, save);
                Assert.NotNull(layout);
                compared++;
                for (var i = 0; i < native.Count; i++)
                {
                    var expected = native[i]!;
                    var offset = (ushort)(int)expected["read_offset"]!;
                    var value = (int)expected["value"]!;
                    var actual = i < recorder.Offsets.Count ? recorder.Offsets[i] : (ushort?)null;
                    var actualValue = actual is { } a ? layout!.Font.Span[a - 4 - MapNeighbourhood.FontDistance] : -1;
                    if (actual != offset || actualValue != value)
                    {
                        failures.Add($"{id}: read {i} native offset {offset} = {value}, C# {actual?.ToString() ?? "none"} = {actualValue}");
                        break;
                    }
                    reads++;
                }
                if (returned)
                {
                    whole++;
                    var actual = response["events"]![0]!.AsObject();
                    if ((string)actual["status"]! != "ran" || (string)row["strict_state_sha256"]! != CombatCase.CanonicalHash(actual["state"]!)
                        || CombatCase.CanonicalHash(row["timing"]!) != CombatCase.CanonicalHash(actual["timing"]!))
                    {
                        failures.Add($"{id}: the whole returned script differs: {actual["status"]} {actual["reason"]}");
                    }
                }
            }
        }
        output.WriteLine($"{attempts} attempts: {compared} compared ({reads} native reads past the grid equal the font's bytes, {whole} whole script equal), " +
            $"{bounded} bounded before any line of sight, {skipped} not replayable");
        foreach (var failure in failures)
        {
            output.WriteLine(failure);
        }
        Assert.Empty(failures);
        if (skipped == 0)
        {
            Assert.Equal((73, 1753, 24), (attempts, reads, bounded));
        }
    }
}
