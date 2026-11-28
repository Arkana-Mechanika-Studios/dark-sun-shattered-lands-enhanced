using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.World;
using DarkSun.Core.World;
using DarkSun.Core.World.Resting;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays oracle/contracts/step6/party-trap-condition14-bypass.json and party-trap-damage.json: the native preparation (effect 14 inserted on actor 0, or removed), then the trap helper sub_88651 with the five recorded words. Compared at
/// the end: the returned AX, the combat rows, the random state, the death count, the effect list, the catalog and (the temporary object persists on a
/// bypass) the actor rows.
/// </summary>
public sealed class Step6TrapReplayTests(ITestOutputHelper output)
{
    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private (Step6Case Case, CombatInputWorld World, GameWorld Game)? Open(string file)
    {
        var folder = GameDirectory.Locate();
        var save = Save();
        if (folder is null || save is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return null;
        }
        var (loaded, reason) = Step6Case.Load(file, folder, save);
        if (loaded is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return null;
        }
        var world = CombatInputWorld.Build(folder, save, loaded.States[loaded.Checkpoint("before_trap") - 2], loaded.Root["load_segment"]!.GetValue<int>());
        world.World.BitmapSizes = new BitmapSizes(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "RESOURCE.GFF"))),
            GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "SEGOBJEX.GFF"))), GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))),
            GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "RGN02.GFF"))));
        world.World.Traps.Skills.Tables = SkillTables.FromExecutable(TestInputs.ReadGameFile(Path.Combine(folder, "DSUN.EXE")));
        return (loaded, world, world.World);
    }

    private List<string> Run(Step6Case c, CombatInputWorld world, GameWorld game, bool insert, string[] only)
    {
        // the native preparation: effect 14 on actor 0 (inserted with the recorded words, or removed)
        if (insert)
        {
            game.Effects!.Insert(0, 0, 0, 14, -1, 0);
        }
        else
        {
            game.Effects!.RemoveKind(0, 14);
        }
        var before = c.Checkpoint("before_trap");
        world.Apply(c.States[before]);
        var call = c.Calls.First(x => x!["name"]!.GetValue<string>() == "trap")!;
        var words = call["argument_words"]!.AsArray().Select(w => w!.GetValue<int>()).ToArray();
        Assert.Equal(5, words.Length);
        var ax = game.Traps.Spring((short)words[0], words[1] | words[2] << 16, words[3] | words[4] << 16);
        var expected = c.States[c.Checkpoint("after_trap")];
        var returned = c.Calls.First(x => x!["name"]!.GetValue<string>() == "trap_return")!["returned_ax"]!.GetValue<int>();
        var differences = world.Differences(expected, only: only);
        if (ax != returned)
        {
            differences.Add($"return: original {returned}, C# {ax}");
        }
        var table = game.Effects!.Table;
        if (table.Count != expected["effect_count"]!.GetValue<int>())
        {
            differences.Add($"effect_count: original {expected["effect_count"]}, C# {table.Count}");
        }
        output.WriteLine($"{differences.Count} differences over {world.Compared} compared cells");
        return differences;
    }

    [Fact]
    public void TheCondition14BypassKeepsTheTemporaryObject()
    {
        if (Open("party-trap-condition14-bypass.json") is not { } open)
        {
            return;
        }
        var differences = Run(open.Case, open.World, open.Game, true, ["combat", "random_state", "death_count", "catalog", "actors"]);
        output.WriteLine(string.Join(Environment.NewLine, differences));
        // NOT REPLAYABLE (one cell): actors[306].bitmap_cache_index. The trap code never writes it; the creation's bitmap preparation (sub_30AFF) takes the
        // slot the original's bitmap cache (sub_30BA6, 300 slots with its eviction state, 60 here) hands out, and ActorBitmaps does not model that cache
        // (its documented DIVERGENCE: a bitmap keeps the first slot it got). Width, height, sprite origin and cached position (loaded from RESOURCE.GFF)
        // and every other cell are compared.
        differences = [.. differences.Where(d => !d.StartsWith("actors[306].bitmap_cache_index", StringComparison.Ordinal))];
        Assert.Empty(differences);
    }

    [Fact]
    public void TheTrapDamagesThePartyThroughThePowerWrapper()
    {
        if (Open("party-trap-damage.json") is not { } open)
        {
            return;
        }
        var differences = Run(open.Case, open.World, open.Game, false, ["combat", "random_state", "death_count", "catalog"]);
        output.WriteLine(string.Join(Environment.NewLine, differences));
        Assert.Empty(differences);
    }
}
