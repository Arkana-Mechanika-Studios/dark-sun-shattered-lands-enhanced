using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The World and Scripting functions of recorded-entry batch 21. The trigger matches run installed GPL instructions, so the five event functions
/// (talk sub_13BEF exe 0x8FEF, look sub_13CC3 exe 0x90C3, use-with sub_13D0F exe 0x910F with its matcher-runner sub_13D8C exe 0x918C, and the single-object
/// matcher-runner sub_14189 exe 0x9589) replay through a script machine over the entry state's cells, as the batch 7 box states do. MatchText
/// (sub_1613C exe 0xB53C) replays in <see cref="Cr17EntryReplayTests"/>.
/// </summary>
public sealed class Batch21ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static bool InBatch(EntryIndex.Function f) => f.Batch == "cr17-entry-batch21";

    public static IEnumerable<object[]> TriggerStates() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && InBatch(f) && f.FileOffset is 0x8FEF or 0x90C3 or 0x910F or 0x918C or 0x9589)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesBatchTwentyOnesTenFunctionsWithFourStatesEach()
    {
        var batch = Index.Functions.Where(InBatch).ToList();
        Assert.Equal([0x8FEF, 0x90C3, 0x910F, 0x918C, 0x9589, 0xB53C, 0x1B32F, 0x24117, 0x242AC, 0x69ECB], batch.Select(f => f.FileOffset));
        Assert.All(batch, f => Assert.Equal(4, f.Cases.Count));
    }

    private sealed class BoundNames : IScriptNames
    {
        public IScriptNames? Machine { get; set; }
        public int Read(int slot) => Machine!.Read(slot);
        public void Write(int slot, int value) => Machine!.Write(slot, value);
    }

    [Theory]
    [MemberData(nameof(TriggerStates))]
    public void ATriggerMatchThatRanAScriptReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        if (GameDirectory.Locate() is null)
        {
            output.WriteLine("not replayed: no game folder (the script chunks come from GPLDATA.GFF)");
            return;
        }
        var (outcome, homeless) = Replay(state);
        output.WriteLine($"{function} {id}: {outcome ?? "equal"}; writes to cells the C# does not model: [{homeless}]");
        Assert.Null(outcome);
    }

    /// <summary>
    /// The event id cell 377B:0005 and the second id DS:427C (the dispatchers store the objects' external ids there; the C# keeps them in the calls it makes, and the replay
    /// compares them with the ids it read), and the object search's latch of the last field address DS:42C8.. (a far pointer and the error word, which have no C# field).
    /// </summary>
    private static readonly (string Name, int Linear, int Size)[] ExtraHomes =
    [
        ("event_id", WorldRam.Events(5), 2), ("second_id", WorldRam.Ds(0x427C), 2), ("field_latch", WorldRam.Ds(0x42C8), 10),
    ];

    internal static (string? Outcome, string Homeless) Replay(EntryState state)
    {
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(GameDirectory.Locate()!, "GPLDATA.GFF"))));
        var loaded = VmEntryCase.Build(state, library, TriggerEntryCells.Homes(state).Concat(ExtraHomes));
        Assert.True(loaded.Refusal is null, $"{state.Id}: {loaded.Refusal}");
        var c = new WorldEntryCase(state);
        var names = new BoundNames();
        var table = TriggerEntryCells.Table(state);
        // the external id of a target is read through the player's object layout (GPLX/1)
        var world = new GameWorld(c.ObjectsFor(library.ReadObjectLayout()), c.Actors(), new WorldRegisters(names), table, new LoggedScriptWorld(_ => { })) { Map = c.Grid().Grid };
        var far = state.FileOffset is 0x8FEF or 0x90C3 or 0x910F;
        Func<ScriptMachine, string?> call = machine =>
        {
            names.Machine = machine.Names;
            var events = new ScriptEvents(machine, world) { Enabled = c.Word(Far.Image(0x377C, 0xB), "the script gate 377C:000B") == 2 };
            // orig: the matchers read the event cells: the id at 377B:0005 and, for a pair, the second id at DS:427C
            // the id cells the wrapper wrote must be the ids of the objects the C# read
            string? Ids(int target, int? second)
            {
                short Id(int obj) => (short)world.Objects.ReadField((short)obj, 72);
                var exit = state.Exit;
                string? Differs(string cell, int linear, short ours) => exit.Integer(linear, 2, true, cell) == ours ? null : $"{cell}: the C# reads {ours}, the original stored {exit.Integer(linear, 2, true, cell)}";
                return Differs("the event id 377B:0005", WorldRam.Events(5), Id(target)) ?? (second is { } s ? Differs("the second id DS:427C", WorldRam.Ds(0x427C), Id(s)) : null);
            }
            short First() => c.Signed(WorldRam.Events(5), "the event id 377B:0005");
            switch (state.FileOffset)
            {
                case 0x8FEF:
                    events.Talk(c.Argument(0, far), c.Argument(1, far));
                    return Ids(c.Argument(1, far), null) ?? TriggerEntryCells.Compare(state, table);
                case 0x90C3:
                    events.Look(c.Argument(0, far), c.Argument(1, far));
                    return Ids(c.Argument(1, far), null) ?? TriggerEntryCells.Compare(state, table);
                case 0x910F:
                {
                    var ran = events.UseWith(c.Argument(0, far), c.Argument(1, far), c.Argument(2, far));
                    return Returned("whether a script ran", state.ReturnedEax & 0xFF, ran ? 1 : 0) ?? Ids(c.Argument(1, far), c.Argument(2, far)) ?? TriggerEntryCells.Compare(state, table);
                }
                case 0x918C:
                {
                    var ran = events.RunPair((short)c.Argument(0, false), First(), c.Signed(WorldRam.Ds(0x427C), "the second id DS:427C"));
                    return Returned("whether a script ran", state.ReturnedEax & 0xFF, ran ? 1 : 0) ?? TriggerEntryCells.Compare(state, table);
                }
                default:
                {
                    var ran = events.RunKey((short)c.Argument(0, false), First());
                    return Returned("whether a script ran", state.ReturnedEax & 0xFF, ran ? 1 : 0) ?? TriggerEntryCells.Compare(state, table);
                }
            }
        };
        var outcome = new ScriptVmReplayTests.Case(loaded.Case, loaded.Pool, library) { World = world }.Run(state.FileOffset, [], null, call);
        return (outcome, string.Join(", ", loaded.WritesWithoutHome));
    }

    [Fact]
    public void AWrongNameCellOrReturnedByteOfATriggerStateIsReportedAsADifference()
    {
        var (state, missing) = Index.Open("sub_13BEF", "b21-f008fef-state01");
        if (state is null || GameDirectory.Locate() is null)
        {
            output.WriteLine("not replayed: " + (missing ?? "no game folder"));
            return;
        }
        // the original's exit has the event actor (3781:0367, name slot 0x26) one off
        var bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[Far.Image(0x3781, 0x367)]++;
        Assert.NotNull(Replay(state.With(exit: state.Exit.WithBytes(bytes))).Outcome);
        // and the id the dispatcher stored (377B:0005) one off
        bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[WorldRam.Events(5)]++;
        Assert.Contains("event id", Replay(state.With(exit: state.Exit.WithBytes(bytes))).Outcome);
    }

    private static string? Returned(string what, long expected, long actual) =>
        expected == actual ? null : $"{what}: the C# returns {actual:X}, the original {expected:X}";
}
