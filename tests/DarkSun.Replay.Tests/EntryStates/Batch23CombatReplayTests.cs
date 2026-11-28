using DarkSun.Content;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the view and targeting functions: the walking order of a click sub_25C97 (exe 0x1B097), the right button's mode cycle sub_25A37 (0x1AE37),
/// the Tab target cycle sub_64D88 (0x5AA48) and the area collector sub_8C24D (0x84A1D).
/// </summary>
public sealed class Batch23CombatReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static int Ds(int offset) => Batch23Rig.Ds(offset);

    public static IEnumerable<object[]> OrderStates() => Batch23ReplayTests.States(0x1B097);

    public static IEnumerable<object[]> ModeStates() => Batch23ReplayTests.States(0x1AE37);

    public static IEnumerable<object[]> CycleStates() => Batch23ReplayTests.States(0x5AA48);

    public static IEnumerable<object[]> AreaStates() => Batch23ReplayTests.States(0x84A1D);

    private Batch23Rig? Open(string function, string id, int words, bool full = false)
    {
        var rig = Batch23Rig.Build(Index, function, id, words, out var missing, full: full);
        if (rig is null)
        {
            output.WriteLine(missing);
            return null;
        }
        Assert.Null(rig.State.ContractProblem());
        Assert.Null(rig.Case.ExitProblem());
        return rig;
    }

    private void Finish(Batch23Rig rig, string function, string id, string what, params (int Start, int End)[] more)
    {
        var unhomed = rig.Unhomed(more);
        output.WriteLine($"{function} {id}: {what}: {(rig.Differences.Count == 0 ? "equal" : string.Join("; ", rig.Differences))}; unmapped writes [{string.Join(", ", unhomed)}]");
        Assert.Empty(rig.Differences);
        Assert.Empty(unhomed);
    }

    private sealed class NoBitmaps : IBitmapData
    {
        public byte[]? Resource(int bitmap) => null;
    }

    // orig: sub_25C97 exe 0x1B097 (CombatCommands.Order(actor, x, y)): a click on a free tile issues the coordinate order and runs the path service
    [Theory]
    [MemberData(nameof(OrderStates))]
    public void AWalkingOrderReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 3, full: true) is not { } rig)
        {
            return;
        }
        var a = rig.Case.Args;
        // the click's object hit test is sub_30752 (ObjectAtPoint.Find), which also leaves the visible range in DS:57CA
        var finder = new ObjectAtPoint(rig.World, new NoBitmaps());
        rig.World.CombatInput.HitTest = (x, y) => finder.Find(rig.World.Engine.View.X, rig.World.Engine.View.Y, x, y) is var hit and not ObjectAtPoint.None ? hit : null;
        var result = rig.World.CombatInput.Order((short)a[0], (short)a[1], (short)a[2]);
        rig.CompareFull(ignoreStackTail: true);
        if ((result != ClickResult.Ignored ? 1 : 0) != rig.Case.Ax)
        {
            rig.Differences.Add($"the answer: original {rig.Case.Ax}, C# {result}");
        }
        Finish(rig, function, id, $"Order({a[0]}, {a[1]}, {a[2]}) = {result}");
    }

    // orig: sub_25A37 exe 0x1AE37 (CombatCommands.CycleMode(sceneMode)) then the cursor choice of the new mode at the click point (sub_29FA over sub_2826A, HoverCursor.Choose): the
    // function's answer is that cursor. The hint window the original opens in mode 4 (sub_6C103 with the cursor, 1) is the host's: its record 3FC7B..3FC8B is the one write left
    [Theory]
    [MemberData(nameof(ModeStates))]
    public void ARightClickModeChangeReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 8, full: true) is not { } rig)
        {
            return;
        }
        var ram = rig.State.Entry;
        short Word(int offset) => (short)ram.Integer(Ds(offset), 2, true, $"DS:{offset:X}");
        var a = rig.Case.Args;
        var world = rig.World;
        world.CombatState.TurnActor = Word(0x4B75);
        world.Engine.Input.CursorSource = Word(0x4979);
        var changed = world.CombatInput.CycleMode(Word(0xBC9));
        var finder = new ObjectAtPoint(world, new NoBitmaps());
        var hover = new HoverCursor(world, (viewX, viewY, x, y) => finder.Find(viewX, viewY, x, y));
        var cursor = hover.Choose((short)a[6], (short)a[7]);
        rig.CompareFull();
        rig.Cell("the input mode DS:11B8", 0x11B8, world.Engine.Input.UpdateMode);
        if (!changed || cursor != (short)rig.Case.Ax)
        {
            rig.Differences.Add($"the answer: original cursor {(short)rig.Case.Ax:X}, C# changed {changed} cursor {cursor:X}");
        }
        Finish(rig, function, id, $"CycleMode: mode {world.Engine.Input.UpdateMode}, cursor {cursor:X} at ({(short)a[6]}, {(short)a[7]})", (Far.Image(0x37B7, 0xB), Far.Image(0x37B7, 0xB) + 0x11));
    }

    // orig: sub_64D88 exe 0x5AA48 (CombatAi.CycleTarget(forward)): the hostiles around the selected member (mask 2, radius 24) after the original removed the only one: the list is empty,
    // so the cursor 37BD:0229 is cleared to 9999 and the view stays
    [Theory]
    [MemberData(nameof(CycleStates))]
    public void ATargetCycleReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 1, full: true) is not { } rig)
        {
            return;
        }
        var ram = rig.State.Entry;
        var state = rig.World.CombatState;
        state.CycleCursor = (ushort)ram.Integer(Far.Image(0x37BD, 0x229), 2, false, "the cycle cursor");
        for (var pool = 0; pool < CombatState.Pool; pool++)
        {
            if (ram.Covers(Far.Image(0x37BD, 0xD9 + 4 * pool), 2))
            {
                state.Initiative[pool] = (short)ram.Integer(Far.Image(0x37BD, 0xD9 + 4 * pool), 2, true, "initiative");
            }
        }
        var before = (rig.World.Engine.View.X, rig.World.Engine.View.Y);
        rig.World.CombatAi.CycleTarget(rig.Case.Args[0] != 0);
        rig.CompareFull();
        rig.WordAt("the cycle cursor 37BD:0229", Far.Image(0x37BD, 0x229), (short)state.CycleCursor);
        if (before != (rig.World.Engine.View.X, rig.World.Engine.View.Y))
        {
            rig.Differences.Add("the view moved: the original found no target");
        }
        Finish(rig, function, id, $"CycleTarget(forward {rig.Case.Args[0]}): cursor {state.CycleCursor}");
    }

    // orig: sub_8C24D exe 0x84A1D (IAiLinks.AreaTargets -> PowerEngine.TargetList(actor, power, x, y, mask, followUp: false)): the answer is the number of creatures the area holds,
    // and the near buffer (arg 5) receives their handles; the area geometry's scratch record (37B7:000B..) is the original's
    [Theory]
    [MemberData(nameof(AreaStates))]
    public void AnAreaCollectionReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 6, full: true) is not { } rig)
        {
            return;
        }
        var ram = rig.State.Entry;
        var a = rig.Case.Args;
        var world = rig.World;
        var table = ExecutablePowerTable.FromRecords(Batch23Rig.Observed(ram, Far.Image(0x3CB4, 0x30), 196 * 32), Batch23Rig.Observed(ram, Far.Image(0x3FB9, 0x19D), 196 * 7),
            Batch23Rig.Observed(ram, Far.Image(0x3800, 0x118) - 128 * 4, 256 * 4));
        table.Objects = world.Objects;
        world.PowerTable = table;
        world.Powers.GateTables = PowerGateTables.FromExecutable(TestInputs.ReadGameFile(Path.Combine(GameDirectory.Locate()!, "DSUN.EXE")));
        var targets = world.Powers.TargetList((short)a[0], (short)a[1], (short)a[2], (short)a[3], (byte)a[4], followUp: false);
        rig.CompareFull();
        var buffer = Ds(a[5]);
        var listed = Enumerable.Range(0, targets.Count).Select(i => (short)targets[i]).ToArray();
        var original = Enumerable.Range(0, targets.Count).Select(i => (short)rig.State.Exit.Integer(buffer + 4 * i + 2, 2, true, "a listed handle")).ToArray();
        if (targets.Count != rig.Case.Ax || !listed.SequenceEqual(original))
        {
            rig.Differences.Add($"the targets: original {rig.Case.Ax} [{string.Join(",", Enumerable.Range(0, 4).Select(i => rig.State.Exit.Integer(buffer + 2 * i, 2, true, "buffer")))}], C# {targets.Count} [{string.Join(",", listed)}]");
        }
        rig.Homed.Add((buffer, buffer + 8));
        Finish(rig, function, id, $"TargetList(actor {a[0]}, power {a[1]}, ({a[2]}, {a[3]}), mask {a[4]}) = [{string.Join(",", listed)}]", (Far.Image(0x37B7, 0xB), Far.Image(0x37B7, 0xB) + 0x11));
    }
}
