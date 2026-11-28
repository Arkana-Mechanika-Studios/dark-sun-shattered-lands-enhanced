using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Time;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The World functions of the recorded function entries: the ellipse point of the effect geometry (sub_6A8A6), the removal of an owner's effects by parameter
/// (sub_7E96A), the queued-effect pool removal (sub_7EA27), and the power lists (sub_66980, sub_67F02, sub_7F618, sub_7F730, sub_7F7A5). Each captured call is loaded from typed
/// cells (only observed bytes: a cell the bundle did not observe is zero in the C# and is never compared), run through the ported method and compared with the original's exit.
/// </summary>
public sealed class WorldBatches1617ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private delegate string? Handler(EntryState state, Projection p);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0x60AB6] = (s, p) => EllipsePoint(new WorldEntryCase(s), p),
        [0x7621A] = RemoveByParameter,
        [0x762D7] = (s, p) => QueuedRemove(new WorldEntryCase(s), p),
        [0x5C8B0] = (s, p) => Lists(s, p, List.Startable),
        [0x5DF12] = (s, p) => Lists(s, p, List.Casting),
        [0x76EC8] = (s, p) => Cures(s, p),
        [0x76FE0] = (s, p) => Lists(s, p, List.CuringSpells),
        [0x77055] = (s, p) => Lists(s, p, List.CuringPowers),
    };

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "World" && f.Batch is "cr17-entry-batch16" or "cr17-entry-batch17" && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheEightWorldFunctionsOfBatches16And17WithFourStatesEach()
    {
        var world = Index.Functions.Where(f => f.Batch is "cr17-entry-batch16" or "cr17-entry-batch17" && f.Subsystem == "World" && Handlers.ContainsKey(f.FileOffset)).ToList();
        Assert.Equal([0x60AB6, 0x7621A, 0x5C8B0, 0x5DF12, 0x762D7, 0x76EC8, 0x76FE0, 0x77055], world.Select(f => f.FileOffset).OrderBy(o => Array.IndexOf(
            [0x60AB6, 0x7621A, 0x5C8B0, 0x5DF12, 0x762D7, 0x76EC8, 0x76FE0, 0x77055], o)));
        Assert.All(world, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void ABatch16Or17WorldCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var projection = new Projection();
        var difference = Handlers[state.FileOffset](state, projection) ?? projection.Compare(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    private static string? Returned(string what, long expected, long actual) =>
        expected == actual ? null : $"{what}: the C# returns {actual:X}, the original {expected:X}";

    /// <summary>The bytes of a span with the unobserved ones zero (the entry's observed ranges are the only inputs).</summary>
    private static byte[] Sparse(EntryRam ram, int at, int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
        {
            if (ram.Covers(at + i, 1))
            {
                bytes[i] = ram.Bytes[at + i];
            }
        }
        return bytes;
    }

    /// <summary>The cells of a C# block where the original's exit has them: the runs of the block the exit observed.</summary>
    private static void Observed(Projection p, EntryState state, string name, int at, byte[] block)
    {
        for (var i = 0; i < block.Length;)
        {
            if (!state.Exit.Covers(at + i, 1))
            {
                i++;
                continue;
            }
            var start = i;
            while (i < block.Length && state.Exit.Covers(at + i, 1))
            {
                i++;
            }
            p.Cell(name, at + start, block[start..i]);
        }
    }

    // ---------------------------------------------------------------- batch 16

    /// <summary>The angle table the turn reads (256 pairs of words from 0x404A0); a word the bundle did not observe is marked, since the original did not read it.</summary>
    private static (short X, short Y)[] AngleTable(WorldEntryCase c)
    {
        const int at = 0x404A0;
        short Word(int linear) => c.Entry.Covers(linear, 2) ? (short)c.Entry.Integer(linear, 2, true, "an angle table word") : short.MinValue;
        return [.. Enumerable.Range(0, 256).Select(k => (Word(at + 4 * k), Word(at + 4 * k + 2)))];
    }

    // orig: sub_6A8A6 exe 0x60AB6 (EffectGeometry.EllipsePoint): (x near pointer, y near pointer, radius x, radius y) far; the point is turned by sub_6A688 from (0, 0) into the angle
    // table, which works in the distance cells 37B7:000B.., and the scaled x and y go back through the pointers; the result is the last word stored (y)
    private static string? EllipsePoint(WorldEntryCase c, Projection p)
    {
        var world = c.World();
        world.Areas.AngleTable = AngleTable(c);
        var (xAt, yAt) = (WorldRam.Ds(c.Argument(0, far: true)), WorldRam.Ds(c.Argument(1, far: true)));
        var (x, y) = (c.Signed(xAt, "the point x"), c.Signed(yAt, "the point y"));
        var made = new EffectGeometry(world).EllipsePoint(x, y, (short)c.Argument(2, far: true), (short)c.Argument(3, far: true));
        p.Word("the point x", xAt, made.X);
        p.Word("the point y", yAt, made.Y);
        var work = world.DistanceCells;
        p.Cell("the distance work 37B7:000B", Far.Image(0x37B7, 0xB), [.. BitConverter.GetBytes(work.AbsDx).Concat(BitConverter.GetBytes(work.AbsDy))]);
        p.Cell("the distance work 37B7:0011", Far.Image(0x37B7, 0x11), [.. BitConverter.GetBytes(work.SignX).Concat(BitConverter.GetBytes(work.SignY))]);
        p.Cell("the distance work 37B7:0017", Far.Image(0x37B7, 0x17), [.. BitConverter.GetBytes(work.SourceX).Concat(BitConverter.GetBytes(work.SourceY))]);
        return Returned("AX", c.ReturnedWord, (ushort)made.Y);
    }

    // orig: sub_7E96A exe 0x7621A (EffectListOperations.RemoveByParameter): (owner, parameter); each removal is sub_7ED32 (effect_remove_serial): the hook, the list compaction,
    // the expiry cancelled in the timed queues and the actor recalculated
    private static string? RemoveByParameter(EntryState state, Projection p)
    {
        var c = PowersEntryCase.Load(state, 2);
        var world = c.TimedWorld();
        world.Effects!.Services = world.EffectServices;
        EffectListOperations.RemoveByParameter(world.Effects, (short)c.Args[0], (short)c.Args[1]);
        c.ProjectEffectsAndQueues(p, world, queues: true);
        // the catalog without the temporary entry a reference read overwrites (handle 520 = ObjectStore.ReferenceHandle, 3972:0C36 + 520 * 3), which the C# does not write
        var (catalog, temporary) = (world.Objects.Catalog.ToArray(), 3 * Core.Objects.ObjectStore.ReferenceHandle);
        p.Cell("the object catalog below the reference entry", PowersEntryCase.Catalog, catalog[..temporary]);
        p.Cell("the object catalog above the reference entry", PowersEntryCase.Catalog + temporary + 3, catalog[(temporary + 3)..]);
        p.Homeless("the temporary catalog entry of a reference read (handle 520)", PowersEntryCase.Catalog + temporary, 3);
        p.Word("the error word DS:42D0", WorldRam.Ds(0x42D0), world.Objects.LastError);
        p.Homeless("the object accessor's field latch DS:42C8", WorldRam.Ds(0x42C8), 4);
        p.Homeless("the object accessor's type latch 377C:0005", Far.Image(0x377C, 5), 1);
        return null;
    }

    // ---------------------------------------------------------------- batch 17

    // orig: sub_7EA27 exe 0x762D7 (QueuedEffectPool.Remove): (owner, kind); the record found by sub_7EA7B is compacted out (one record past the last in use is copied too);
    // the count DS:1E26 falls by one
    private static string? QueuedRemove(WorldEntryCase c, Projection p)
    {
        const int block = 0x4406A;
        var pool = new Core.World.Time.QueuedEffectPool(Sparse(c.Entry, block, QueuedEffectPool.BlockSize), c.Word(WorldRam.Ds(0x1E26), "the pool count DS:1E26"));
        pool.Remove((short)c.Argument(0, far: true), (byte)c.Argument(1, far: true));
        Observed(p, c.State, "the queued-effect pool", block, pool.ToBlock());
        p.Word("the pool count DS:1E26", WorldRam.Ds(0x1E26), pool.Count);
        return null;
    }

    private enum List { Startable, Casting, CuringSpells, CuringPowers }

    // orig: sub_7F618 exe 0x76EC8 (PowerLists.Cures): (power, near mask) -> AX
    private static string? Cures(EntryState state, Projection p)
    {
        var c = PowersEntryCase.Load(state, 2);
        var world = PowerWorld(c);
        var mask = Sparse(state.Entry, WorldRam.Ds(c.Args[1]), 10);
        var got = world.PowerLists.Cures((short)c.Args[0], mask);
        return Returned("AX", c.Ax, got ? 1 : 0);
    }

    /// <summary>A world over the pools, the effect list, the descriptors (3CB4:0030), the power block (3FB9) and the party spell bytes (3800:0168), from observed cells.</summary>
    private static GameWorld PowerWorld(PowersEntryCase c)
    {
        var world = c.World(objects: true, effects: true);
        var descriptors = Sparse(c.Ram, PowersEntryCase.Image(0x3CB4, 0x30), 196 * 32);
        var schoolMasks = Sparse(c.Ram, PowersEntryCase.Image(0x3FB9, 0x19D), 196 * 7);
        var classMasks = Sparse(c.Ram, PowersEntryCase.Image(0x3800, 0x118) - 128 * 4, 256 * 4);
        var table = ExecutablePowerTable.FromRecords(descriptors, schoolMasks, classMasks);
        table.Objects = world.Objects;
        world.PowerTable = table;
        world.Targeting.Powers = table;
        var image = new byte[300_000];
        Sparse(c.Ram, PowersEntryCase.Image(0x3FB9, 0), 1378).CopyTo(image, PowersEntryCase.PowerBlockAt);
        world.CombatAi.Tables = AiTables.FromExecutable(image);
        Sparse(c.Ram, PowersEntryCase.Image(0x3800, 0x168), 4 * 0x8A).CopyTo(world.CombatAi.Book.PartyBytes, 0);
        // the prepared-power flags, 37F0:0077 + 34 * member + power
        Sparse(c.Ram, PowersEntryCase.Image(0x37F0, 0x77), 4 * 0x22).CopyTo(world.CombatState.PowerFlags, 0);
        return world;
    }

    // orig: sub_66980 exe 0x5C8B0 (owner, level, kinds, out far), sub_67F02 exe 0x5DF12 (member, out far, kinds, group), sub_7F730 exe 0x76FE0 (owner, out far, kinds, group, mask near),
    // sub_7F7A5 exe 0x77055 (owner, level, kinds, out far, mask near): the list goes to the far buffer, the answer is the count
    private static string? Lists(EntryState state, Projection p, List which)
    {
        var words = which switch { List.Startable => 5, List.Casting => 5, List.CuringSpells => 6, _ => 6 };
        var c = PowersEntryCase.Load(state, words);
        var world = PowerWorld(c);
        var output = new short[0x40];
        int made, outAt;
        var a = c.Args;
        switch (which)
        {
            case List.Startable:
                outAt = Far.Linear(a[3] | (long)a[4] << 16);
                made = (byte)new PsionicLists(world).Startable(a[0], (byte)a[1], (byte)a[2], output);
                return Finish(c, p, outAt, output, made & 0xFF, (byte)c.Ax);
            case List.Casting:
                outAt = Far.Linear(a[1] | (long)a[2] << 16);
                made = world.SpellLists.Casting((short)a[0], output, (sbyte)a[3], (byte)a[4]);
                return Finish(c, p, outAt, output, made, c.Ax);
            case List.CuringSpells:
                outAt = Far.Linear(a[1] | (long)a[2] << 16);
                made = world.PowerLists.CuringSpells((short)a[0], output, (sbyte)a[3], (byte)a[4], Sparse(c.Ram, WorldRam.Ds(a[5]), 10));
                return Finish(c, p, outAt, output, made & 0xFF, (byte)c.Ax);
            default:
                outAt = Far.Linear(a[3] | (long)a[4] << 16);
                made = new PsionicLists(world).CuringPowers(a[0], (byte)a[1], (byte)a[2], output, Sparse(c.Ram, WorldRam.Ds(a[5]), 10));
                return Finish(c, p, outAt, output, made & 0xFF, (byte)c.Ax);
        }
    }

    private static string? Finish(PowersEntryCase c, Projection p, int outAt, short[] output, int made, long expected)
    {
        var count = Math.Clamp(made, 0, output.Length);
        var (word, bytes) = (made, output.Take(count).SelectMany(v => BitConverter.GetBytes(v)).ToArray());
        if (bytes.Length > 0)
        {
            p.Cell("the output list", outAt, bytes);
        }
        return Returned("AX", expected, word);
    }
}
