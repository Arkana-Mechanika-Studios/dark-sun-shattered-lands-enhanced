using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the second slice of the original's object-opcode cases (oracle/contracts/object_opcodes/remaining and its
/// controlled argument variants, the maintainers' notes (not published)): NextHeldItem, Award, StoryStatus, LineOfSight and the line walk below it,
/// SetRecordField. Each case file is bound to its contract, pool and the player's files by hash; each complete case rebuilds the world
/// from its projected cells (<see cref="CreationCase"/>), repeats the call (a handler through the script machine, hydrated and
/// compared by <see cref="VmReplayState"/>), and compares every projected cell, the return value at the contract's type and every
/// cell the C# does not model (which the original must have left unchanged).
/// </summary>
public sealed class ObjectOpcodeRemainingReplayTests(ITestOutputHelper output)
{
    private const byte GetLosOpcode = 0x10;
    private const byte SetRecordOpcode = 0x40;

    private delegate CreationCase.Outcome Replay(CreationCase c, ScriptLibrary library, Dictionary<string, JsonElement> pool);

    [Fact]
    public void RemainingObjectOpcodeCasesReplayToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var layout = library.ReadObjectLayout();
        var resources = new GameResources(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "SEGOBJEX.GFF"))));
        var (failures, total) = (new List<string>(), new CaseRunner.Totals());
        foreach (var slice in new[] { "remaining", Path.Combine("remaining", "controlled") })
        {
            var directory = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "object_opcodes", slice);
            var pool = FixtureValues.Pool(Path.Combine(directory, "values.json"));
            var values = new FixtureValues(pool, library);
            foreach (var (function, name, replay) in Functions())
            {
                var path = Path.Combine(directory, "cases", function + ".json");
                if (!File.Exists(path))
                {
                    continue;
                }
                using var fixture = JsonDocument.Parse(File.ReadAllText(path));
                if (CaseFiles.Verify(directory, function, fixture.RootElement, folder) is { } unbound)
                {
                    failures.Add($"{slice} {function} {name}: {unbound}");
                    continue;
                }
                var returnType = CaseFiles.ReturnType(directory, function);
                CaseRunner.Run(output, $"{slice} {function}", name, fixture.RootElement, failures, total,
                    c => replay(new CreationCase(c, values, layout, resources, library) { ReturnType = returnType }, library, pool));
            }
        }
        output.WriteLine($"remaining object opcodes: {total.Pass} pass, {total.Partial} partial, {total.Fail} fail, {total.Skipped} not replayable");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(30)));
        Assert.True(total.Pass + total.Partial >= 20, $"only {total.Pass + total.Partial} of the 22 complete cases replayed");
    }

    private static IEnumerable<(string Function, string Name, Replay Run)> Functions()
    {
        yield return ("21abe", "NextHeldItem", (c, _, _) => NextHeldItem(c));
        yield return ("6b817", "Award", (c, _, _) => Award(c));
        yield return ("1f756", "StoryStatus", (c, _, _) =>
            c.Compare(new NpcStatuses([.. c.Ints("npc_statuses").Select(x => (byte)x)]).Get(c.Int("status"))));
        yield return ("1f553", "los check", (c, _, _) => LineOfSight(c));
        yield return ("0de24", "line walk", (c, _, _) => LineWalkCase(c));
        yield return ("0a5f4", "LineOfSight handler", (c, library, pool) => Handler(c, library, pool, GetLosOpcode));
        yield return ("0af1e", "SetRecordField handler", (c, library, pool) => Handler(c, library, pool, SetRecordOpcode));
    }

    private static CreationCase.Outcome NextHeldItem(CreationCase c)
    {
        var world = ObjectOpcodeReplayTests.World(c);
        world.ThingState = (c.Int("setthing_container"), c.Int("setthing_cursor"));
        c.Model("setthing_container", () => world.ThingState.Container, 2);
        c.Model("setthing_cursor", () => world.ThingState.Cursor, 2);
        return c.Compare(world.NextThing(c.Int("container"), c.Int("previous")));
    }

    private static CreationCase.Outcome Award(CreationCase c)
    {
        ObjectOpcodeReplayTests.World(c).AwardExperience(c.Int("actor"), c.Int("points"));
        return c.Compare(null);
    }

    /// <summary>The live map as the case recorded it: the cells the original read, on a region of zeros; null when it read none.</summary>
    private static RegionGrid? Map(CreationCase c, List<(int X, int Y)> read)
    {
        var grid = new byte[RegionGrid.Cells];
        foreach (var cell in c.Case.GetProperty("memory_map").EnumerateArray())
        {
            var name = cell.GetProperty("name").GetString()!;
            if (name.StartsWith("map_", StringComparison.Ordinal) && name != "map_pointer")
            {
                var parts = name[4..].Split('_');
                var (x, y) = (int.Parse(parts[0]), int.Parse(parts[1]));
                grid[y * RegionGrid.Width + x] = (byte)c.Int(name);
                read.Add((x, y));
            }
        }
        return read.Count == 0 ? null : new RegionGrid(grid);
    }

    private static CreationCase.Outcome LineOfSight(CreationCase c)
    {
        c.World.Map = Map(c, []);
        return c.Compare(c.World.LineOfSight(c.Int("source"), c.Int("selector"), c.Int("range")));
    }

    private static CreationCase.Outcome LineWalkCase(CreationCase c)
    {
        var expected = new List<(int X, int Y)>();
        var map = Map(c, expected);
        var (x0, y0, z0, x1, y1, z1) = (c.Int("x0"), c.Int("y0"), c.Int("z0"), c.Int("x1"), c.Int("y1"), c.Int("z1"));
        // the world's own obstruction test over the live map is the same walk, asked on layer 0
        c.World.Map = map;
        var obstructed = z0 == 0 && z1 == 0 ? c.World.Obstructed(x0, y0, x1, y1) : (bool?)null;
        var read = new List<(int X, int Y)>();
        var result = LineWalk.Run(ref x0, ref y0, ref z0, ref x1, ref y1, ref z1, (x, y) =>
        {
            read.Add((x, y));
            return map is not null && (map[x, y] & RegionGrid.Flag80) != 0;
        });
        // the walk's arguments are stack copies it normalizes in place
        c.ModelStackArguments(("x0", () => x0), ("y0", () => y0), ("z0", () => z0), ("x1", () => x1), ("y1", () => y1), ("z1", () => z1));
        var outcome = c.Compare(result);
        if (obstructed is { } o && o != (c.Typed(result) != LineWalk.Clear))
        {
            outcome.Differences.Add($"GameWorld.Obstructed says {o} where the walk returned {result}");
        }
        if (!read.Order().SequenceEqual(expected.Order()))
        {
            outcome.Differences.Add($"the walk reads map points [{string.Join(" ", read)}] (original [{string.Join(" ", expected)}])");
        }
        return outcome;
    }

    /// <summary>An opcode handler through the script machine in the state the case captured.</summary>
    private static CreationCase.Outcome Handler(CreationCase c, ScriptLibrary library, Dictionary<string, JsonElement> pool, byte opcode)
    {
        var state = new VmReplayState(c.Case, pool, library);
        if (state.ChunkMismatch() is { } mismatch)
        {
            throw new NotReplayable(mismatch);
        }
        var machine = new ScriptMachine(library, new ScriptHost(c.Registers, c.Store, new NoText(), ObjectOpcodeReplayTests.World(c),
            () => throw new NotSupportedException("rand")));
        if (state.Hydrate(machine, c.Input) is { } why)
        {
            throw new NotReplayable(why);
        }
        machine.Invoke(opcode);
        var machineDifferences = state.Compare(machine, c.Registers, c.Expected, _ => true);
        var world = c.Compare(null, VmReplayState.IsMachineCell);
        return new CreationCase.Outcome([.. machineDifferences, .. world.Differences], world.Unmodelled);
    }
}
