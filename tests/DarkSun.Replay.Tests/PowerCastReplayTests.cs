using DarkSun.Content;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the power cast cases (oracle/contracts/powers, the maintainers' notes (not published)): the dispatcher sub_7F9F5 with the psionic wrapper sub_66C00, the
/// power check sub_6766D, the direct cast sub_7D86B, the damage roll sub_7F4F2 and the per-target engine, from the checkpoint before the controlled cast
/// to the one after it. Every cell of the case's projection the C# models is compared; the clock is a recorded input (the capture ran on the running
/// timer), and the cells the C# does not model must be unchanged by the original (reported otherwise, never counted as a pass).
/// </summary>
public sealed class PowerCastReplayTests(ITestOutputHelper output)
{
    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    [Fact]
    public void ThePsionicPowerThreeCastThroughTheDispatcherReplaysTheOriginalsReturn()
    {
        const string file = "psionic3-native-return.json";
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")))
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, the player's game is not at hand");
            return;
        }
        var (c, reason) = PowerCase.Load(file, folder, Save());
        if (c is null)
        {
            output.WriteLine($"{file}: NOT REPLAYABLE, {reason}");
            return;
        }
        var control = c.Root["controlled_preparations"]!.AsArray().First(p => p!["function_file_offset"]!.GetValue<int>() == 488101)!;
        var before = control["before_checkpoint"]!.GetValue<int>();
        var after = control["after_checkpoint"]!.GetValue<int>();
        var world = CombatInputWorld.Build(folder, Save()!, c.States[before], c.Root["load_segment"]!.GetValue<int>());
        var game = world.World;
        var exe = TestInputs.ReadGameFile(Path.Combine(folder, "DSUN.EXE"));
        var table = ExecutablePowerTable.FromExecutable(exe);
        table.Objects = game.Objects;
        game.PowerTable = table;
        game.Powers.GateTables = PowerGateTables.FromExecutable(exe);
        // the party's ownership bytes of the powers (37F0:0077, 34 per member) are the case's party_power_flags
        var rows = c.States[before]["party_power_flags"]!.AsArray();
        for (var member = 0; member < rows.Count; member++)
        {
            for (var power = 0; power < rows[member]!.AsArray().Count; power++)
            {
                game.CombatState.PowerFlags[member * 0x22 + power] = rows[member]![power]!.GetValue<byte>();
            }
        }
        var words = control["argument_words"]!.AsArray().Select(w => w!.GetValue<int>()).ToArray();
        var counter = new RepeatCounter { Value = (sbyte)c.States[before]["power_repeat_counter"]!.GetValue<int>() };

        // the dispatcher's words: source, target, descriptor, level, x1, y1, x2, y2, the counter (DS:942C), auxiliary, display
        var returned = game.Powers.Cast(new CastRequest(words[0], words[1], words[2], (byte)words[3], words[4], words[5], words[6], words[7], counter, words[10], words[11]));
        Assert.Equal(control["returned_ax"]!.GetValue<int>(), returned);

        // the original's attack trigger (descriptor flag 0x4000) then ran the script of trigger list 3 (call script_fired 3, 1068, 1), which created a
        // catalog object (catalog[520]) and drew random numbers (2328943505 -> 572367622); the C# world has no script machine, so those two cells are
        // compared where the original had them before the trigger: the random state at the per-target engine's entry (checkpoint power_engine) and the catalog unchanged
        var entry = c.Checkpoint("power_engine");
        var differences = world.Differences(c.States[after], except: ["game_time", "catalog", "random_state"]);
        if ((long)game.Random.State != c.States[entry]["random_state"]!.GetValue<long>())
        {
            differences.Add($"random_state at the engine: original {c.States[entry]["random_state"]}, C# {(long)game.Random.State}");
        }
        differences.AddRange(world.Differences(c.States[before], only: ["catalog"]));
        output.WriteLine($"{file}: {(differences.Count == 0 ? $"all {world.Compared} modelled cells equal checkpoint {after} but the attack trigger's script (catalog, random state)" : differences.Count + " differ")}");
        output.WriteLine($"the original also changed, outside the C#'s model: {string.Join(", ", CombatInputWorld.Unmodelled(c.States[before], c.States[after]))}");
        output.WriteLine("NOT REPLAYABLE: the attack trigger's script (list 3, script 1068: catalog[520] kind 4 and the draws 2328943505 -> 572367622), the clock (4582 -> 4796, a recorded input)");
        Assert.True(differences.Count == 0, string.Join(Environment.NewLine, differences.Take(20)));
    }
}
