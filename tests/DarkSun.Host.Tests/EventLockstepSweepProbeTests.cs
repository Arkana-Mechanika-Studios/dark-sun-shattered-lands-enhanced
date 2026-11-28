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
/// The twelve native entries of the recording track's three-save probe (oracle/contracts/sweep/three-save-probe, the maintainers' notes (not published)) replayed by the
/// C# host: each is one CallGlobal entry on a freshly loaded numbered save (arena, desert after the spell fight, Whitesands), answered with the recorded inputs.
/// The C# state after the event must hash to the recorded strict <c>dsun.world-state.v1</c> state and its timing must equal the recorded timing, with no load
/// exclusions. The saves are not in the repository: a case whose save (found by its sha256 among the maintainers' saved games) or game is missing prints NOT REPLAYABLE
/// and does not run, it is not a pass.
/// </summary>
/// <remarks>
/// The first replay of these twelve events failed every comparison on load-time differences: the scene
/// opening the native load runs (region_open_scene sub_277F3: the combatants placed on the map, the party's tile events writing names 0x21, 0x22, 0x26 to 0x28
/// and the first draw's bitmap cache slots) was not done. <see cref="EventLockstep"/> now opens the scene after a v2 load.
/// </remarks>
public sealed class EventLockstepSweepProbeTests(ITestOutputHelper output)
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

    /// <summary>The recorded case and the files to run it, or null (with the reason printed) when this machine lacks one of them.</summary>
    private Case? Locate(string id)
    {
        var root = FindRoot();
        var game = GameDirectory.Locate();
        if (root is null || game is null || !File.Exists(Path.Combine(game, "DSUN.EXE")))
        {
            output.WriteLine($"{id}: NOT REPLAYABLE: the project folder or the player's game is not at hand");
            return null;
        }
        var folder = Path.Combine(root, "oracle", "contracts", "sweep", "three-save-probe");
        if (!File.Exists(Path.Combine(folder, "observation.json.gz")))
        {
            output.WriteLine($"{id}: NOT REPLAYABLE: the three-save probe's observation is not in this checkout");
            return null;
        }
        var index = JsonNode.Parse(File.ReadAllBytes(Path.Combine(folder, "index.json")))!.AsObject();
        Assert.True((bool)index["all_events_returned"]!);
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
        throw new InvalidOperationException($"the probe has no event {id}");
    }

    private static JsonObject Execute(Case c, Action<string, GameWorld, WorldUpdate?>? observe = null)
    {
        GffArchive Read(string file) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(c.Game, file)));
        var (gpl, segobj, resource) = (Read("GPLDATA.GFF"), Read("SEGOBJEX.GFF"), Read("RESOURCE.GFF"));
        var region = Read($"RGN{SavedWorld.RegionNumber(c.Bank):X2}.GFF");
        return EventLockstep.Execute(EventRequest.Parse(c.Request), "probe", c.Bank, gpl, region, new GameResources(segobj, resource),
            new BitmapSizes(resource, segobj, gpl, region), null, observe, c.Game, c.Save);
    }

    [Theory]
    [InlineData("arena-0000")]
    [InlineData("arena-0001")]
    [InlineData("arena-0002")]
    [InlineData("arena-0003")]
    [InlineData("desert-0000")]
    [InlineData("desert-0001")]
    [InlineData("desert-0002")]
    [InlineData("desert-0003")]
    [InlineData("whitesands-0000")]
    [InlineData("whitesands-0001")]
    [InlineData("whitesands-0002")]
    [InlineData("whitesands-0003")]
    public void TheEntryEndsInTheRecordedStateAndTiming(string id)
    {
        if (Locate(id) is not { } c)
        {
            return;
        }
        var actual = Execute(c)["events"]![0]!.AsObject();
        Assert.Equal("ran", (string)actual["status"]!);
        Assert.Equal((string)c.Native["strict_state_sha256"]!, CombatCase.CanonicalHash(actual["state"]!));
        Assert.Equal(CombatCase.CanonicalHash(c.Native["timing"]!), CombatCase.CanonicalHash(actual["timing"]!));
        output.WriteLine($"{id}: state hash and timing equal the native ones (no exclusions)");
    }

    /// <summary>
    /// Desert GPL114:225 decrements global word 85 from 255 to 254 in the original and left it at 255 in the C#: the native load leaves name 0x27 (Target) at 3, the
    /// C# kept the saved 45. The scene opening notifies the party's tile events in order and the last, member 3 at the off-map tile (132,102), writes the event
    /// registers (sub_13BA1 exe 0x8FA1: names 0x21, 0x22 and 0x26 to 0x28). The cause is not the placement or a decrement rule.
    /// </summary>
    [Fact]
    public void TheDesertLoadLeavesTheTargetRegisterTheNativeSceneOpeningWritesSoGpl114_225Decrements()
    {
        if (Locate("desert-0002") is not { } c)
        {
            return;
        }
        var atLoad = new Dictionary<int, short>();
        var response = Execute(c, (id, world, _) =>
        {
            if (id == "<loaded>")
            {
                foreach (var slot in new[] { 0x21, 0x22, 0x26, 0x27, 0x28 })
                {
                    atLoad[slot] = (short)world.Registers.Read(slot);
                }
            }
        });
        Assert.Equal(((short)132, (short)102), (atLoad[0x21], atLoad[0x22]));
        Assert.Equal(((short)3, (short)3, (short)3), (atLoad[0x26], atLoad[0x27], atLoad[0x28]));   // the saved Target is 45
        var state = response["events"]![0]!["state"]!.AsObject();
        Assert.Equal(254L, (long)state["global_words"]!.AsArray()[85]!);                             // 255 with Target 45
    }
}
