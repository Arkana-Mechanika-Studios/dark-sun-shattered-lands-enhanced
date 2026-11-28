using DarkSun.Core.World.Combat;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the three Combat functions (12 captured calls): each state is loaded from typed cells (<see cref="CombatEntryCase"/>), run through the
/// C# method named in map.csv (or the smallest seam: <c>ActorTable.IsMoving</c> for the inlined flag test) and compared on the returned register; none of
/// the three writes memory, so the C# must leave every observed cell as it found it. A state whose private objects are absent returns early with the reason.
/// </summary>
public sealed class CombatEntryReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static readonly int[] Functions = [0x1BF9D, 0x595C4, 0x7C2B1];

    public static IEnumerable<object[]> States() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch08" && Functions.Contains(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheThreeCombatFunctionsOfBatchEight()
    {
        var functions = Index.Functions.Where(f => f.Batch == "cr17-entry-batch08" && f.Subsystem == "Combat").ToList();
        Assert.Equal(Functions.Order(), functions.Select(f => f.FileOffset).Order());
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void ACombatCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var c = CombatEntryCase.Load(state);
        Assert.Null(c.ExitProblem());
        Assert.Empty(state.Writes());
        var outcome = Replay(c, out var detail);
        output.WriteLine($"{function} {id}: {outcome ?? "equal"} ({detail})");
        Assert.Null(outcome);
    }

    [Fact]
    public void AWrongReturnedRegisterIsReportedAsADifference()
    {
        var (state, missing) = Index.Open("sub_26B9D", "b08-f01bf9d-state00");
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        var c = CombatEntryCase.Load(state);
        Assert.Null(Replay(c, out _));
        Assert.NotNull(Same("AX", c.Ax ^ 1, c.Ax));
    }

    private static string? Same(string what, long expected, long actual) => expected == actual ? null : $"{what}: original {expected:X}, C# {actual:X}";

    private static string? Replay(CombatEntryCase c, out string detail)
    {
        detail = "";
        var argument = c.Argument;
        switch (c.State.FileOffset)
        {
            case 0x1BF9D: // ds_record_has_flag_20(actor): bit 0x20 of byte 0 of the cache record DS:6694 + 32 * actor
            {
                var actors = c.Actors();
                var got = actors.IsMoving(argument);
                detail = $"actor {argument}: flags {actors.Flags(argument):X2} -> {got}";
                return Same("AX", c.Ax, got ? 1 : 0);
            }
            case 0x595C4: // BackstabMultiplier(attacker) = (thief skill 0x11 - 1) / 4 + 2, at most 5
            {
                var world = c.World();
                var skill = CombatStats.SkillLevel(world.Objects, argument, 0x11);
                var got = world.Rules.BackstabMultiplier(argument);
                detail = $"attacker {argument}: skill {skill} -> {got}{(got == 5 ? " (capped)" : "")}";
                return Same("AX", c.Ax, got);
            }
            case 0x7C2B1: // IsMeleePower(power): the kind (low two bits of byte 0 of the descriptor 3CB4:0030 + 32 * power) is 0 or 2
            {
                var world = c.World(powers: true);
                var kind = world.CombatEffects.PowerKind(argument);
                var got = world.Rules.IsMeleePower(argument);
                detail = $"power {argument}: kind {kind} -> {got}";
                return Same("AL", c.Ax & 0xFF, got ? 1 : 0);
            }
            default:
                return $"no C# seam is mapped for exe {c.State.FileOffset:X}";
        }
    }
}
