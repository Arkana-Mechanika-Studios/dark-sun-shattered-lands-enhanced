using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The overlay and object functions of the recorded function entries, which no opcode handler fronts: the object field offset lookup sub_2A2D4 (exe 0x1F6D4), the handle to
/// record address sub_2AA43 (exe 0x1FE43), the Give-with-slot wrapper sub_744B1 (exe 0x6B121), the Log sink sub_74CA3 (exe 0x6B913) and the power start-up sub_7F824 (exe 0x770D4).
/// The batch's Scripting handlers (Award, Log, Fetch, RollSkill, RollAbility) replay in <see cref="Cr17EntryReplayTests"/> and <see cref="Batch20Checks"/>.
/// </summary>
public sealed class Batch20ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static int Ds(int offset) => Far.Image(0x4356, offset);

    public static IEnumerable<object[]> States(int offset) => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch20" && f.FileOffset == offset)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    public static IEnumerable<object[]> OffsetStates() => States(0x1F6D4);

    public static IEnumerable<object[]> RecordStates() => States(0x1FE43);

    public static IEnumerable<object[]> GiveStates() => States(0x6B121);

    public static IEnumerable<object[]> LogStates() => States(0x6B913);

    public static IEnumerable<object[]> StartupStates() => States(0x770D4);

    [Fact]
    public void TheIndexNamesBatchTwentysTenFunctionsWithFourStatesEach()
    {
        var batch = Index.Functions.Where(f => f.Batch == "cr17-entry-batch20").ToList();
        Assert.Equal(10, batch.Count);
        Assert.Equal([0xA8BC, 0xAA4D, 0xAB8E, 0xB367, 0xB413, 0x1F6D4, 0x1FE43, 0x6B121, 0x6B913, 0x770D4], batch.Select(f => f.FileOffset).Order());
        Assert.All(batch, f => Assert.Equal(4, f.Cases.Count));
    }

    private EntryState? Open(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return null;
        }
        Assert.Null(state.ContractProblem());
        return state;
    }

    private ObjectLayout? Layout()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            output.WriteLine("not replayed: no game folder (the object layout comes from GPLDATA.GFF)");
            return null;
        }
        return new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")))).ReadObjectLayout();
    }

    /// <summary>The word the caller pushed at a stack position after the (far) return address; the width is what the original read of it.</summary>
    private static long Pushed(EntryState state, int index, int width)
    {
        var frame = state.Payload.GetProperty("stack_frame");
        var at = frame.GetProperty("ss").GetInt32() * 16 + frame.GetProperty("entry_sp").GetInt32() + 4 + 2 * index;
        return state.Entry.Integer(at, width, false, $"argument {index}");
    }

    private static bool Changes(EntryState state) => state.Writes().Any(w => !w.Before.AsSpan().SequenceEqual(w.After));

    // orig: sub_2A2D4 exe 0x1F6D4 (ObjectLayout.Offset): (kind, field) far; the word at DS:4CB4 + kind * 198 + field * 2 (the original read the low byte of each argument and the word)
    [Theory]
    [MemberData(nameof(OffsetStates))]
    public void AFieldOffsetLookupReplaysToTheOriginalsReturnedWord(string function, string id)
    {
        if (Open(function, id) is not { } state || Layout() is not { } layout)
        {
            return;
        }
        var (kind, field) = ((int)Pushed(state, 0, 1), (int)Pushed(state, 1, 1));
        var cell = state.Entry.Integer(Ds(0x4CB4 + kind * 198 + field * 2), 2, true, "the offset table word");
        var ours = layout.Offset((ObjectKind)kind, field);
        var returned = (short)state.ReturnedEax;
        output.WriteLine($"{function} {id}: Offset({kind}, {field}) = {ours}; the table cell {cell}, the original returned {returned}");
        Assert.Equal(returned, ours);
        Assert.Equal(cell, ours);
        Assert.False(Changes(state));
    }

    // orig: sub_2AA43 exe 0x1FE43 (ObjectStore.Entry + Layout.Stride): (handle) far; the catalog entry 3972:0C36 + 3 * handle is (kind byte, index word); the record is the
    // pool pointer of the kind plus the kind's stride times the index
    [Theory]
    [MemberData(nameof(RecordStates))]
    public void AHandleToRecordAddressReplaysToTheOriginalsReturnedPointer(string function, string id)
    {
        if (Open(function, id) is not { } state || Layout() is not { } layout)
        {
            return;
        }
        var handle = (int)Pushed(state, 0, 2);
        var catalog = state.Entry.Read(WorldRam.Catalog + 3 * handle, 3, "the catalog entry");
        var store = new ObjectStore(layout, new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]);
        store.SetEntry(handle, (ObjectKind)catalog[0], BitConverter.ToInt16(catalog, 1));
        var (kind, index) = store.Entry(handle);
        var reads = state.Reads().Where(r => r.Linear >= Ds(0) && r.Linear < Ds(0x10000)).ToList();
        var raw = state.Entry.Integer(reads.Single(r => r.Length == 4).Linear, 4, false, "the pool pointer");
        var stride = (int)state.Entry.Integer(reads.Single(r => r.Length == 2).Linear, 2, false, "the stride");
        Assert.Equal(layout.Stride(kind), stride);
        // the original returns a near offset in the pool's segment (AX; DX is not set): the pointer's offset word plus stride * index
        var ours = ((int)(raw & 0xFFFF) + layout.Stride(kind) * index) & 0xFFFF;
        var linear = Far.Linear(raw) + layout.Stride(kind) * index;
        output.WriteLine($"{function} {id}: handle {handle} is kind {kind} record {index}; pool {Far.Linear(raw):X5} + {stride} * {index} = {linear:X5} (offset {ours:X4}); the original returned AX {state.ReturnedEax & 0xFFFF:X4}");
        Assert.Equal(state.ReturnedEax & 0xFFFF, ours);
        Assert.False(Changes(state));
    }

    // orig: sub_744B1 exe 0x6B121 (GameWorld.Give): five words (count, item, receiver, giver, slot -2) far; the worker moves the stacks between the object graphs
    [Theory]
    [MemberData(nameof(GiveStates))]
    public void AGiveReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id) is not { } state || Layout() is not { } layout)
        {
            return;
        }
        var c = new WorldEntryCase(state);
        var args = Enumerable.Range(0, 5).Select(i => (short)c.Argument(i, far: true)).ToArray();
        var ram = state.Entry;
        var itemAt = Far.Linear(ram.Integer(Ds(0x165D), 4, false, "DS:165D"));
        var combatAt = Far.Linear(ram.Integer(Ds(0x1665), 4, false, "DS:1665"));
        var characterAt = Far.Linear(ram.Integer(Ds(0x1661), 4, false, "DS:1661"));
        var items = ram.Read(itemAt, 400 * 21, "the item pool");
        var combat = ram.Read(combatAt, 42 * 58, "the combat pool");
        var characters = ram.Read(characterAt, (combatAt - characterAt) / 71 * 71, "the character pool");
        var catalog = ram.Read(WorldRam.Catalog, WorldRam.CatalogBytes, "the object catalog");
        var store = new ObjectStore(layout, catalog, [items, combat, null, characters, null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
        var lists = world.Resolver.FreeLists;
        short Word(int offset) => (short)ram.Integer(Ds(offset), 2, true, $"DS:{offset:X}");
        lists.Restore(Word(0x4D70), Word(0x4D72), Word(0x4D74), Word(0x4C48), Word(0x4C4A));
        Assert.Equal(-2, args[4]);
        var moved = world.Give(args[0], args[1], args[2], args[3]);
        var differences = new List<string>();
        var exit = state.Exit;
        void Compare(string what, byte[] ours, int linear)
        {
            var theirs = exit.Read(linear, ours.Length, what);
            for (var i = 0; i < ours.Length; i++)
            {
                if (ours[i] != theirs[i])
                {
                    differences.Add($"{what} +{i:X}: original {theirs[i]:X2}, C# {ours[i]:X2}");
                    break;
                }
            }
        }
        Compare("the object catalog", store.Catalog.ToArray(), WorldRam.Catalog);
        Compare("the item pool", items, itemAt);
        Compare("the combat pool", combat, combatAt);
        Compare("the character pool", characters, characterAt);
        if (moved != (short)state.ReturnedEax)
        {
            differences.Add($"the count: the C# moves {moved}, the original {(short)state.ReturnedEax}");
        }
        void Cell(string what, int offset, long ours)
        {
            var theirs = exit.Integer(Ds(offset), 2, true, what);
            if (theirs != (short)ours)
            {
                differences.Add($"{what} DS:{offset:X}: original {theirs}, C# {(short)ours}");
            }
        }
        Cell("order slot head", 0x4D70, lists.Head(CatalogList.OrderSlots));
        Cell("reserved head", 0x4D72, lists.Head(CatalogList.Reserved));
        Cell("actors head", 0x4D74, lists.Head(CatalogList.Actors));
        Cell("reserved count", 0x4C48, lists.Count(CatalogList.Reserved));
        Cell("actors count", 0x4C4A, lists.Count(CatalogList.Actors));
        var homed = new (int Start, int End)[]
        {
            (WorldRam.Catalog, WorldRam.Catalog + WorldRam.CatalogBytes), (itemAt, itemAt + items.Length), (combatAt, combatAt + combat.Length),
            (characterAt, characterAt + characters.Length), (Ds(0x4D70), Ds(0x4D70) + 6), (Ds(0x4C48), Ds(0x4C48) + 4),
            // the accessor's latches (DS:42C8 far address, DS:42D0 error word, 377C:0005 type code) are the object search's, not the transfer's
            (Ds(0x42C8), Ds(0x42C8) + 10), (Far.Image(0x377C, 5), Far.Image(0x377C, 5) + 1),
        };
        var unhomed = state.Writes().Where(w => !w.Before.AsSpan().SequenceEqual(w.After) && !homed.Any(h => h.Start <= w.Linear && w.Linear + w.After.Length <= h.End))
            .Select(w => $"{w.Linear:X5}[{w.After.Length}]").ToList();
        output.WriteLine($"{function} {id}: Give({string.Join(", ", args)}) = {moved}: {(differences.Count == 0 ? "equal" : string.Join("; ", differences))}; unmapped writes [{string.Join(", ", unhomed)}]");
        Assert.Empty(unhomed);
        Assert.Empty(differences);
    }

    // orig: sub_74CA3 exe 0x6B913 (ScriptMachine.Log): (string far) far; reads the first byte of the string and passes it to an empty overlay routine: nothing changes
    [Theory]
    [MemberData(nameof(LogStates))]
    public void ALogCallChangesNothingAndReadsOneByte(string function, string id)
    {
        if (Open(function, id) is not { } state)
        {
            return;
        }
        var text = Far.Linear(Pushed(state, 0, 4));
        var first = state.Entry.Read(text, 1, "the string's first byte");
        ScriptMachine.Log(first);
        Assert.Contains(state.Reads(), r => r.Linear == text && r.Length == 1);
        Assert.False(Changes(state));
        output.WriteLine($"{function} {id}: the string at {text:X5} starts with {first[0]:X2}; the call changes no cell");
    }

    // orig: sub_7F824 exe 0x770D4 (GameWorld.LoadExecutableTables): the class masks (sub_68583: 3800:0118.., classes 0..19), the empty overlay routine, the angle table (sub_6A930: VECT, already
    // resident here) and the clock start-up (sub_32DC0: the divisors DS:9B70 = 1 and DS:9B71 = 4); a repeat of work already done, so no cell changes
    [Theory]
    [MemberData(nameof(StartupStates))]
    public void ThePowerStartupWritesTheTablesTheCSharpHoldsAsConstants(string function, string id)
    {
        if (Open(function, id) is not { } state)
        {
            return;
        }
        const int masksAt = 0x40218;
        var masks = ExecutablePowerTable.StartupClassMasks;
        var exitMasks = state.Exit.Read(masksAt, masks.Length * 4, "the class masks");
        for (var i = 0; i < masks.Length; i++)
        {
            Assert.Equal(masks[i], BitConverter.ToUInt32(exitMasks, 4 * i));
        }
        var world = new GameWorld(new ObjectStore(new ObjectLayout(new short[ObjectLayout.Kinds * ObjectLayout.FieldCount], new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]),
            new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]), new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
            new TriggerTable(8), new LoggedScriptWorld(_ => { }));
        var divisors = state.Exit.Read(Ds(0x9B70), 2, "the clock divisors");
        Assert.Equal((sbyte)divisors[0], world.Time.DivisorOf(0));
        Assert.Equal((sbyte)divisors[1], world.Time.DivisorOf(1));
        // the original repeats work already done: every write stores the byte the cell held, inside the mask array or the clock cells
        Assert.False(Changes(state));
        Assert.All(state.Writes(), w => Assert.True((w.Linear >= masksAt && w.Linear + w.After.Length <= masksAt + 128) || (w.Linear >= Ds(0x9B70) && w.Linear + w.After.Length <= Ds(0x9B70) + 20), $"{w.Linear:X5}"));
        output.WriteLine($"{function} {id}: {masks.Length} class masks and the divisors {divisors[0]}, {divisors[1]} equal the C# constants; {state.Writes().Count()} writes, all of cells already holding the value");
    }
}
