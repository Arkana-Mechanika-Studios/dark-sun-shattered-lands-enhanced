using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using DarkSun.Content;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Powers;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries: the PartyScreens, Powers and InventoryParts functions of the batch through the C#. The popup answer callback sub_5FB98 (exe 0x55258),
/// the quick-spell window callback sub_603BC (0x55A7C) and the inventory cell callback sub_75F08 (0x6CD48) replay their message branches over the cells the bundle observed;
/// LearnClassSpells sub_683F1 (0x5E401), the visible-object collectors sub_7FB98 / sub_7FCB5 / sub_7FDCB (0x77448 / 0x77565 / 0x7767B) run over records and actors filled
/// only where the original read them (<see cref="Observed"/>). The Give, corrosion and AddClass states are in <see cref="Batch22ObjectReplayTests"/>.
/// </summary>
public sealed class Batch22ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static int Ds(int offset) => Far.Image(0x4356, offset);

    public static IEnumerable<object[]> States(int offset) => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch22" && f.FileOffset == offset)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    public static IEnumerable<object[]> PopupStates() => States(0x55258);

    public static IEnumerable<object[]> QuickStates() => States(0x55A7C);

    public static IEnumerable<object[]> CellStates() => States(0x6CD48);

    public static IEnumerable<object[]> LearnStates() => States(0x5E401);

    public static IEnumerable<object[]> SectorStates() => States(0x77448);

    public static IEnumerable<object[]> RectangleStates() => States(0x77565);

    public static IEnumerable<object[]> BoxStates() => States(0x7767B);

    [Fact]
    public void TheIndexNamesBatchTwentyTwosTenFunctionsWithFourStatesEach()
    {
        var batch = Index.Functions.Where(f => f.Batch == "cr17-entry-batch22").ToList();
        Assert.Equal(10, batch.Count);
        Assert.Equal([0x55258, 0x55A7C, 0x5E401, 0x6B0CD, 0x6CD48, 0x77448, 0x77565, 0x7767B, 0x7AA5A, 0x86C80], batch.Select(f => f.FileOffset).Order());
        Assert.All(batch, f => Assert.Equal(4, f.Cases.Count));
    }

    private (PowersEntryCase? Case, EntryState? State) Open(string function, string id, int words)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return (null, null);
        }
        Assert.Null(state.ContractProblem());
        var c = PowersEntryCase.Load(state, words);
        Assert.Null(c.ExitProblem());
        return (c, state);
    }

    /// <summary>The bytes of a span the original observed; the others are zero (a read of one would have been refused by the loader, and the original did not make it).</summary>
    internal static byte[] Observed(EntryRam ram, int linear, int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
        {
            if (ram.Covers(linear + i, 1))
            {
                bytes[i] = ram.Bytes[linear + i];
            }
        }
        return bytes;
    }

    private static GameWorld Bare(PowersEntryCase c) => c.World();

    // orig: sub_5FB98 exe 0x55258 (PopupButtonMenu.Callback): the message (event, control) by value; a control click sets the answer DS:4943 from the control and answers 0
    [Theory]
    [MemberData(nameof(PopupStates))]
    public void APopupControlAnswerReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 7) is not { Case: { } c })
        {
            return;
        }
        var menu = new PopupButtonMenu { Answer = (short)c.Word(0x4356, 0x4943, "the answer DS:4943") };
        var message = GuiMessage.Of([.. c.Args.Select(w => (int)w)]);
        var returned = menu.Callback(message);
        var p = new Projection();
        p.Word("the answer DS:4943", Ds(0x4943), menu.Answer);
        var outcome = Same("AX", c.Ax, (ushort)returned) ?? p.Compare(c.State);
        output.WriteLine($"{function} {id}: event {message.Event} control {message.ControlId} answer {menu.Answer} -> {outcome ?? "equal"}");
        Assert.Null(outcome);
    }

    private static string? Same(string what, long expected, long actual) => expected == actual ? null : $"{what}: original {expected:X}, C# {actual:X}";

    // the queue the callbacks flush: free bytes DS:3CDC, head DS:3CDE, tail DS:3CE0 over the ring of DS:3CDA bytes
    private static InputQueue Queue(PowersEntryCase c)
    {
        var queue = new InputQueue((short)c.Word(0x4356, 0x3CDA, "the queue capacity DS:3CDA"));
        queue.Restore((short)c.Word(0x4356, 0x3CDC, "free DS:3CDC"), (short)c.Word(0x4356, 0x3CDE, "head DS:3CDE"), (short)c.Word(0x4356, 0x3CE0, "tail DS:3CE0"), 0);
        return queue;
    }

    private static void ProjectQueue(Projection p, InputQueue queue)
    {
        var cells = new byte[6];
        BitConverter.GetBytes(queue.Free).CopyTo(cells, 0);
        BitConverter.GetBytes(queue.Head).CopyTo(cells, 2);
        BitConverter.GetBytes(queue.Tail).CopyTo(cells, 4);
        p.Cell("the input queue DS:3CDC", Ds(0x3CDC), cells);
    }

    // orig: sub_603BC exe 0x55A7C (QuickSpellWindow.Callback): the message (event 5, control 0x2BCD + slot, word 2 = 0x100) arms the window (DS:9CDC = 1), then sub_29325 flushes the input queue
    [Theory]
    [MemberData(nameof(QuickStates))]
    public void AQuickSlotArmingReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 7) is not { Case: { } c })
        {
            return;
        }
        var world = Bare(c);
        world.SpellWindow.GroupPictureArmed = c.Word(0x4356, 0x9CDC, "the armed word DS:9CDC") != 0;
        var queue = Queue(c);
        var input = new ScreenOpenServices(null!, null!, null!, queue, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
        var popups = (PopupWindows)RuntimeHelpers.GetUninitializedObject(typeof(PopupWindows));
        var spell = (SpellScreenOpener)RuntimeHelpers.GetUninitializedObject(typeof(SpellScreenOpener));
        var window = new QuickSpellWindow(world, input, popups, (GuiOpenWindow? _, out GuiMessage m) => { m = default; return 0; }, spell);
        var returned = window.Callback(GuiMessage.Of([.. c.Args.Select(w => (int)w)]));
        var p = new Projection();
        p.Word("the armed word DS:9CDC", Ds(0x9CDC), world.SpellWindow.GroupPictureArmed ? 1 : 0);
        ProjectQueue(p, queue);
        var outcome = Same("AX", c.Ax, (ushort)returned) ?? p.Compare(c.State);
        output.WriteLine($"{function} {id}: control {c.Args[1]:X} word {c.Args[2]:X} armed {world.SpellWindow.GroupPictureArmed}, queue free {queue.Free} -> {outcome ?? "equal"}");
        Assert.Null(outcome);
    }

    // orig: sub_75F08 exe 0x6CD48 (InventoryCellCallback.Message): the action 0x40 arms the window (DS:9CDC = 1); the cell rectangle the original asks the controls for is the C# window's
    [Theory]
    [MemberData(nameof(CellStates))]
    public void AnInventoryCellArmingReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 7) is not { Case: { } c })
        {
            return;
        }
        var world = Bare(c);
        world.SpellWindow.GroupPictureArmed = c.Word(0x4356, 0x9CDC, "the armed word DS:9CDC") != 0;
        var callback = new InventoryCellCallback(world, new CellCallbackServices(null!, null!, () => null, () => null, (_, _) => { }, _ => { }, _ => { }, _ => false));
        var returned = callback.Message(GuiMessage.Of([.. c.Args.Select(w => (int)w)]));
        var p = new Projection();
        p.Word("the armed word DS:9CDC", Ds(0x9CDC), world.SpellWindow.GroupPictureArmed ? 1 : 0);
        var outcome = Same("AX", c.Ax, (ushort)returned) ?? p.Compare(c.State);
        output.WriteLine($"{function} {id}: control {c.Args[1]:X} action {c.Args[2]:X} armed {world.SpellWindow.GroupPictureArmed} -> {outcome ?? "equal"}");
        Assert.Null(outcome);
    }

    // orig: sub_683F1 exe 0x5E401 (SpellMemory.LearnClassSpells(member)): the classes' masks scan the spells, each eligible one asking the held predicate (sub_68065); the states hold every spell already
    [Theory]
    [MemberData(nameof(LearnStates))]
    public void AClassSpellScanReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 1) is not { Case: { } c })
        {
            return;
        }
        if (GameDirectory.Locate() is not { } game)
        {
            output.WriteLine("not replayed: no game folder (the power block comes from DSUN.EXE)");
            return;
        }
        var world = c.World(objects: true);
        var party = Observed(c.Ram, PowersEntryCase.Image(0x3800, 0x168), 4 * 0x8A);
        party.CopyTo(world.CombatAi.Book.PartyBytes, 0);
        world.Spells.LoadTables(TestInputs.ReadGameFile(Path.Combine(game, "DSUN.EXE")));
        var member = c.Args[0];
        world.Spells.LearnClassSpells(member);
        var p = new Projection();
        p.Cell("the party spell bytes 3800:0168", PowersEntryCase.Image(0x3800, 0x168), world.CombatAi.Book.PartyBytes[..(4 * 0x8A)]);
        // the original read only the member's row of spell bytes and every byte it did read must be unchanged
        var changed = Enumerable.Range(0, party.Length).Count(i => party[i] != world.CombatAi.Book.PartyBytes[i]);
        var outcome = changed == 0 ? p.Compare(c.State) : $"the C# changed {changed} spell bytes the original left";
        output.WriteLine($"{function} {id}: member {member}, {changed} spell bytes changed -> {outcome ?? "equal"}");
        Assert.Null(outcome);
    }

    // the world a collector runs in: the visible records the far pointer DS:6690 names (8 bytes each, DS:1F72 of them), the actor records at DS:6694 (32 bytes each), the descriptor
    // table 3CB4:0030, the effect rows of DSUN.EXE and the angle table 0x404A0, each filled only where the original read it
    private GameWorld? Collector(PowersEntryCase c)
    {
        if (GameDirectory.Locate() is not { } game)
        {
            output.WriteLine("not replayed: no game folder (the effect rows come from DSUN.EXE)");
            return null;
        }
        var world = c.World();
        var ram = c.Ram;
        var records = Far.Linear(ram.Integer(Ds(0x6690), 4, false, "the visible records pointer DS:6690"));
        var count = (int)ram.Integer(Ds(0x1F72), 2, false, "the visible count DS:1F72");
        var visible = world.Resolver.Visible;
        var target = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref System.Runtime.InteropServices.MemoryMarshal.GetReference(visible.Records), visible.Records.Length);
        Observed(ram, records, count * VisibleObjects.RecordSize).CopyTo(target);
        visible.Count = count;
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            Observed(ram, Ds(WorldRam.ActorTableAt) + actor * ActorTable.RecordSize, ActorTable.RecordSize).CopyTo(world.Actors.RecordBytes(actor));
        }
        world.PowerTable = ExecutablePowerTable.FromRecords(Observed(ram, PowersEntryCase.Image(0x3CB4, 0x30), 196 * 32));
        world.Powers.GateTables = PowerGateTables.FromExecutable(TestInputs.ReadGameFile(Path.Combine(game, "DSUN.EXE")));
        const int angles = 0x404A0;
        short Word(int linear) => ram.Covers(linear, 2) ? (short)ram.Integer(linear, 2, true, "an angle table word") : short.MinValue;
        world.Areas.AngleTable = [.. Enumerable.Range(0, 256).Select(k => (Word(angles + 4 * k), Word(angles + 4 * k + 2)))];
        return world;
    }

    private string? CollectorCompare(PowersEntryCase c, List<(int Handle, int Distance)> list, int returned, out string detail)
    {
        var at = Ds(0x9E1A);
        var p = new Projection();
        // the angle routine (41FF:004D, sector only) keeps its working words in 3781:036B.. (three dwords, 6 bytes apart): scratch the C# angle search does not hold
        p.Homeless("the angle routine's working cells 3781:036B", WorldRam.Vm(0x36B), 0x1C);
        for (var k = 0; k < list.Count; k++)
        {
            p.Word($"list entry {k} handle", at + 4 * k + 2, list[k].Handle);
        }
        detail = $"{returned} entries [{string.Join(", ", list.Select(e => e.Handle))}]";
        return Same("AX", c.Ax, (ushort)returned) ?? p.Compare(c.State);
    }

    // orig: sub_7FB98 exe 0x77448 (PowerEngine.VisibleSector(descriptor, x, y, radius, from, to, list)): list a near pointer to DS:9E1A, entries of (distance, handle) words
    [Theory]
    [MemberData(nameof(SectorStates))]
    public void AVisibleSectorReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 8) is not { Case: { } c } || Collector(c) is not { } world)
        {
            return;
        }
        var a = c.Args;
        Assert.Equal(0x9E1A, a[6]);
        var list = new List<(int Handle, int Distance)>();
        var returned = world.Powers.VisibleSector((short)a[0], (short)a[1], (short)a[2], (short)a[3], (short)a[4], (short)a[5], list);
        var outcome = CollectorCompare(c, list, returned, out var detail);
        output.WriteLine($"{function} {id}: {detail} -> {outcome ?? "equal"}");
        Assert.Null(outcome);
    }

    // orig: sub_7FCB5 exe 0x77565 (PowerEngine.VisibleRectangle(descriptor, x1, y1, x2, y2, length, list))
    [Theory]
    [MemberData(nameof(RectangleStates))]
    public void AVisibleColumnReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 8) is not { Case: { } c } || Collector(c) is not { } world)
        {
            return;
        }
        var a = c.Args;
        Assert.Equal(0x9E1A, a[6]);
        var list = new List<(int Handle, int Distance)>();
        var returned = world.Powers.VisibleRectangle((short)a[0], (short)a[1], (short)a[2], (short)a[3], (short)a[4], (short)a[5], list);
        var outcome = CollectorCompare(c, list, returned, out var detail);
        output.WriteLine($"{function} {id}: {detail} -> {outcome ?? "equal"}");
        Assert.Null(outcome);
    }

    // orig: sub_7FDCB exe 0x7767B (PowerEngine.VisibleBox(descriptor, x1, y1, x2, y2, list))
    [Theory]
    [MemberData(nameof(BoxStates))]
    public void AVisibleBoxReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 8) is not { Case: { } c } || Collector(c) is not { } world)
        {
            return;
        }
        var a = c.Args;
        Assert.Equal(0x9E1A, a[5]);
        var list = new List<(int Handle, int Distance)>();
        var returned = world.Powers.VisibleBox((short)a[0], (short)a[1], (short)a[2], (short)a[3], (short)a[4], list);
        var outcome = CollectorCompare(c, list, returned, out var detail);
        output.WriteLine($"{function} {id}: {detail} -> {outcome ?? "equal"}");
        Assert.Null(outcome);
    }
}
