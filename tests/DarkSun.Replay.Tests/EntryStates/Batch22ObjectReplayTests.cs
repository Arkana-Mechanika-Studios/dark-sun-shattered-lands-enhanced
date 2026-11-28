using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Powers;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries: the three Powers / PartyScreens functions that move whole object graphs. Give with a guest sub_7445D (exe 0x6B0CD,
/// <c>EffectServices.GiveAway</c>), the weapon corrosion sub_82E4A (exe 0x7AA5A, <c>PowerEngine.CorrodeWeapon</c>) and the class adder sub_8E430 (exe 0x86C80,
/// <c>PartyClassAdder.AddClass</c>). The pools, the catalog and the free lists are loaded over the cells the original observed (a byte it did not observe is zero here and
/// is not compared), run through the C#, and every cell the C# holds is compared with the original's exit bytes where those were observed.
/// </summary>
public sealed class Batch22ObjectReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static int Ds(int offset) => Far.Image(0x4356, offset);

    public static IEnumerable<object[]> States(int offset) => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch22" && f.FileOffset == offset)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    public static IEnumerable<object[]> GiveStates() => States(0x6B0CD);

    public static IEnumerable<object[]> CorrodeStates() => States(0x7AA5A);

    public static IEnumerable<object[]> ClassStates() => States(0x86C80);

    private sealed class Rig
    {
        public required GameWorld World { get; init; }
        public required EntryState State { get; init; }
        public required PowersEntryCase Case { get; init; }
        public required byte[] Items { get; init; }
        public required byte[] Combat { get; init; }
        public required byte[] Characters { get; init; }
        public required int ItemAt { get; init; }
        public required int CombatAt { get; init; }
        public required int CharacterAt { get; init; }
        public List<string> Differences { get; } = [];
        public List<(int Start, int End)> Homed { get; } = [];

        /// <summary>A span the C# holds against the original's exit bytes; only bytes the exit observed are compared.</summary>
        public void Compare(string what, ReadOnlySpan<byte> ours, int linear)
        {
            Homed.Add((linear, linear + ours.Length));
            var exit = State.Exit;
            for (var i = 0; i < ours.Length; i++)
            {
                if (exit.Covers(linear + i, 1) && exit.Bytes[linear + i] != ours[i])
                {
                    Differences.Add($"{what} +{i:X} (at {linear + i:X5}): original {exit.Bytes[linear + i]:X2}, C# {ours[i]:X2}");
                    return;
                }
            }
        }

        public void Cell(string what, int offset, long ours)
        {
            Homed.Add((Ds(offset), Ds(offset) + 2));
            var theirs = State.Exit.Integer(Ds(offset), 2, true, what);
            if (theirs != (short)ours)
            {
                Differences.Add($"{what} DS:{offset:X}: original {theirs}, C# {(short)ours}");
            }
        }

        public void CompareObjects()
        {
            Compare("the object catalog", World.Objects.Catalog.ToArray(), WorldRam.Catalog);
            Compare("the item pool", Items, ItemAt);
            Compare("the combat pool", Combat, CombatAt);
            Compare("the character pool", Characters, CharacterAt);
            var lists = World.Resolver.FreeLists;
            Cell("order slot head", 0x4D70, lists.Head(CatalogList.OrderSlots));
            Cell("reserved head", 0x4D72, lists.Head(CatalogList.Reserved));
            Cell("actors head", 0x4D74, lists.Head(CatalogList.Actors));
            Cell("reserved count", 0x4C48, lists.Count(CatalogList.Reserved));
            Cell("actors count", 0x4C4A, lists.Count(CatalogList.Actors));
            Cell("first free item record DS:4D76", 0x4D76, World.Objects.FreeItemRecord);
        }

        /// <summary>The writes that changed a byte and lie in no compared cell.</summary>
        public List<string> Unhomed(params (int Start, int End)[] more) => [.. State.Writes()
            .Where(w => !w.Before.AsSpan().SequenceEqual(w.After) && !Homed.Concat(more).Any(h => h.Start <= w.Linear && w.Linear + w.After.Length <= h.End))
            .Select(w => $"{w.Linear:X5}[{w.After.Length}]")];
    }

    private Rig? Build(string function, string id, int words, out string missing)
    {
        missing = "";
        var (state, why) = Index.Open(function, id);
        if (state is null)
        {
            missing = "not replayed: " + why;
            return null;
        }
        Assert.Null(state.ContractProblem());
        if (GameDirectory.Locate() is not { } folder)
        {
            missing = "not replayed: no game folder (the object layout comes from GPLDATA.GFF)";
            return null;
        }
        var c = PowersEntryCase.Load(state, words);
        Assert.Null(c.ExitProblem());
        var ram = state.Entry;
        var itemAt = Far.Linear(ram.Integer(Ds(0x165D), 4, false, "DS:165D"));
        var combatAt = Far.Linear(ram.Integer(Ds(0x1665), 4, false, "DS:1665"));
        var characterAt = Far.Linear(ram.Integer(Ds(0x1661), 4, false, "DS:1661"));
        var items = Batch22ReplayTests.Observed(ram, itemAt, 400 * 21);
        var combat = Batch22ReplayTests.Observed(ram, combatAt, 42 * 58);
        var characters = Batch22ReplayTests.Observed(ram, characterAt, (combatAt - characterAt) / 71 * 71);
        // the item templates (kind 5, 20 bytes each) at DS:1669: only the records the original read are filled
        var templates = Batch22ReplayTests.Observed(ram, Far.Linear(ram.Integer(Ds(0x1669), 4, false, "DS:1669")), 1000 * 20);
        var catalog = Batch22ReplayTests.Observed(ram, WorldRam.Catalog, WorldRam.CatalogBytes);
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var store = new ObjectStore(library.ReadObjectLayout(), catalog, [items, combat, null, characters, templates]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
        short Word(int offset) => (short)ram.Integer(Ds(offset), 2, true, $"DS:{offset:X}");
        store.FreeItemRecord = Word(0x4D76);
        world.Resolver.FreeLists.Restore(Word(0x4D70), Word(0x4D72), Word(0x4D74), Word(0x4C48), Word(0x4C4A));
        return new Rig { World = world, State = state, Case = c, Items = items, Combat = combat, Characters = characters, ItemAt = itemAt, CombatAt = combatAt, CharacterAt = characterAt };
    }

    // orig: sub_7445D exe 0x6B0CD (EffectServices.GiveAway(count, item, giver, receiver)): a giver below 4 gives through the guest (DS:179E) first, then the giver gives the rest;
    // the receiver 0x270F destroys the items
    [Theory]
    [MemberData(nameof(GiveStates))]
    public void AGiveWithAGuestReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Build(function, id, 4, out var missing) is not { } rig)
        {
            output.WriteLine(missing);
            return;
        }
        var a = rig.Case.Args;
        rig.World.Objects.Party.GuestHandle = rig.Case.Word(0x4356, 0x179E, "the guest handle DS:179E");
        var moved = new EffectServices(rig.World).GiveAway((short)a[0], (short)a[1], (short)a[2], (short)a[3]);
        rig.CompareObjects();
        if ((ushort)moved != rig.Case.Ax)
        {
            rig.Differences.Add($"the count: the C# moves {(ushort)moved:X}, the original {rig.Case.Ax:X}");
        }
        var unhomed = rig.Unhomed(Latches(), TypeCode());
        output.WriteLine($"{function} {id}: GiveAway({string.Join(", ", a)}) = {moved}: {(rig.Differences.Count == 0 ? "equal" : string.Join("; ", rig.Differences))}; unmapped writes [{string.Join(", ", unhomed)}]");
        Assert.Empty(rig.Differences);
        Assert.Empty(unhomed);
    }

    // the object accessor's latches: DS:42C8 (the far address of the field last accessed), DS:42D0 (the error word) and 377C:0005 (the type code of the field last looked up)
    private static (int Start, int End) Latches() => (Ds(0x42C8), Ds(0x42C8) + 10);

    private static (int Start, int End) TypeCode() => (Far.Image(0x377C, 5), Far.Image(0x377C, 5) + 1);

    // orig: sub_82E4A exe 0x7AA5A (PowerEngine.CorrodeWeapon(actor)): the first fitting melee weapon (sub_6362A from -2, distance 1), then 1d20 >= 8 - its enchantment keeps it (the C# rolls
    // from the seed DS:4122, which the original advances once)
    [Theory]
    [MemberData(nameof(CorrodeStates))]
    public void AWeaponCorrosionRollReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Build(function, id, 1, out var missing) is not { } rig)
        {
            output.WriteLine(missing);
            return;
        }
        var actor = (short)rig.Case.Args[0];
        rig.World.Random.State = (uint)rig.State.Entry.Integer(Ds(0x4122), 4, false, "the random seed DS:4122");
        var corroded = rig.World.Powers.CorrodeWeapon(actor);
        rig.CompareObjects();
        rig.Homed.Add((Ds(0x4122), Ds(0x4122) + 4));
        if (rig.State.Exit.Integer(Ds(0x4122), 4, false, "the seed after") != rig.World.Random.State)
        {
            rig.Differences.Add($"the random seed DS:4122: original {rig.State.Exit.Integer(Ds(0x4122), 4, false, "the seed after"):X8}, C# {rig.World.Random.State:X8}");
        }
        if ((corroded ? 1 : 0) != rig.Case.Ax)
        {
            rig.Differences.Add($"the answer: original {rig.Case.Ax}, C# {(corroded ? 1 : 0)}");
        }
        var unhomed = rig.Unhomed(Latches(), TypeCode());
        output.WriteLine($"{function} {id}: actor {actor} corroded {corroded}: {(rig.Differences.Count == 0 ? "equal" : string.Join("; ", rig.Differences))}; unmapped writes [{string.Join(", ", unhomed)}]");
        Assert.Empty(rig.Differences);
        Assert.Empty(unhomed);
    }

    // orig: sub_8E430 exe 0x86C80 (PartyClassAdder.AddClass(slot, class)): the class arrays shift down, the new class at level 1, hit points / dice / to-hit / saves / legal classes again,
    // the spell bytes of a priest class, then the starting equipment pass
    [Theory]
    [MemberData(nameof(ClassStates))]
    public void ANativeClassAddReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Build(function, id, 2, out var missing) is not { } rig)
        {
            output.WriteLine(missing);
            return;
        }
        var folder = GameDirectory.Locate()!;
        var exe = TestInputs.ReadGameFile(Path.Combine(folder, "DSUN.EXE"));
        var world = rig.World;
        var ram = rig.State.Entry;
        var tables = CreationTables.FromExecutable(exe);
        var rules = new CharacterRules(world, tables);
        world.Spells.LoadTables(exe);
        Batch22ReplayTests.Observed(ram, PowersEntryCase.Image(0x3800, 0x168), 4 * 0x8A).CopyTo(world.CombatAi.Book.PartyBytes, 0);
        Batch22ReplayTests.Observed(ram, PowersEntryCase.Image(0x37F0, 0), world.Spells.Spheres.Length).CopyTo(world.Spells.Spheres, 0);
        var made = new List<string>();
        var equipment = new StartingEquipment(world, tables, (handle, template, priority) =>
        {
            made.Add($"{handle}/{template}/{priority}");
            return 1;
        });
        var adder = new PartyClassAdder(rules, world.Spells, new StartingEquipmentPass(world, equipment));
        var (slot, newClass) = (rig.Case.Args[0], rig.Case.Args[1]);
        adder.AddClass(slot, newClass);
        rig.CompareObjects();
        rig.Compare("the party spell bytes 3800:0168", world.CombatAi.Book.PartyBytes.AsSpan(0, 4 * 0x8A), PowersEntryCase.Image(0x3800, 0x168));
        rig.Compare("the sphere table 37F0:0000", world.Spells.Spheres, PowersEntryCase.Image(0x37F0, 0));
        rig.Homed.Add((Ds(0xE9C), Ds(0xE9C) + 2));
        var unhomed = rig.Unhomed(Latches(), TypeCode());
        output.WriteLine($"{function} {id}: slot {slot} class {newClass}, instantiated [{string.Join(", ", made)}]: {(rig.Differences.Count == 0 ? "equal" : string.Join("; ", rig.Differences))}; unmapped writes [{string.Join(", ", unhomed)}]");
        Assert.Empty(rig.Differences);
        Assert.Empty(unhomed);
    }
}
