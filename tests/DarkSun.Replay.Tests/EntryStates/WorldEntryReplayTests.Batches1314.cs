using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Resting;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The World functions of the recorded function entries: the round clock sub_80560, the equipment tests sub_8802F / sub_8804A / sub_881E2 and the
/// ranged-weapon test sub_281AE. They have their own theory (and so their own handler table) so that the contributors working other parts stay out of each other's files.
/// </summary>
public sealed partial class WorldEntryReplayTests
{
    private static readonly Dictionary<int, Handler> Handlers1314 = new()
    {
        [0x780C0] = RoundClock,
        [0x803EF] = (c, p) => Equipment(c, p, near: true),
        [0x8040A] = (c, p) => Equipment(c, p, near: true),
        [0x805A2] = (c, p) => Equipment(c, p, near: false),
        [0x1D5AE] = Reaches,
    };

    public static IEnumerable<object[]> States1314() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "World" && Handlers1314.ContainsKey(f.FileOffset) && f.Batch is "cr17-entry-batch13" or "cr17-entry-batch14")
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesBatches13And14WorldFunctions()
    {
        var world = Index.Functions.Where(f => f.Subsystem == "World" && f.Batch is "cr17-entry-batch13" or "cr17-entry-batch14").ToList();
        Assert.Equal([0x780C0, 0x803EF, 0x8040A, 0x805A2, 0x1D5AE], world.Select(f => f.FileOffset));
        Assert.All(world, f => Assert.True(Handlers1314.ContainsKey(f.FileOffset)));
    }

    [Theory]
    [MemberData(nameof(States1314))]
    public void ABatch1314WorldCallReplaysToTheOriginalsExitState(string function, string id)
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
            output.WriteLine("not replayed: no game folder (the object layout comes from GPLDATA.GFF)");
            return;
        }
        var projection = new Projection();
        var difference = Handlers1314[state.FileOffset](new WorldEntryCase(state), projection) ?? projection.Compare(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    // orig: sub_80560 exe 0x780C0 (CombatState.RoundClock): returns the byte at 3C80:0000 in AL (AH is left over); it writes nothing
    private static string? RoundClock(WorldEntryCase c, Projection p)
    {
        var combat = new CombatState(c.Objects()) { RoundClock = c.Bytes(Far.Image(0x3C80, 0), 1, "the round clock 3C80:0000")[0] };
        return Returned("the round clock", c.ReturnedWord & 0xFF, combat.RoundClock);
    }

    /// <summary>The world the equipment test and the reach test run on: the pools, the item templates, the effect list and the equipment lists of the entry.</summary>
    private static (GameWorld World, ObjectStore Store, int ItemAt, int CombatAt, int CharacterAt) ObjectWorld(WorldEntryCase c)
    {
        var folder = GameDirectory.Locate() ?? throw new WorldLoaderLimit("no game folder: the object layout comes from GPLDATA.GFF");
        var itemAt = c.Pointer(WorldRam.Ds(0x165D), "the item pool pointer");
        var combatAt = c.Pointer(WorldRam.Ds(0x1665), "the combat pool pointer");
        var characterAt = c.Pointer(WorldRam.Ds(0x1661), "the character pool pointer");
        var templateAt = c.Pointer(WorldRam.Ds(0x1669), "the item template pool pointer");
        var items = c.Bytes(itemAt, 400 * 21, "the item pool");
        var combat = c.Bytes(combatAt, 42 * 58, "the combat pool");
        var characters = c.Bytes(characterAt, (combatAt - characterAt) / 71 * 71, "the character pool");
        var templates = c.Bytes(templateAt, 116 * 20, "the item template pool");
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var store = new ObjectStore(library.ReadObjectLayout(), c.Bytes(WorldRam.Catalog, WorldRam.CatalogBytes, "the object catalog"), [items, combat, null, characters, templates]);
        var effects = new ActorEffects(new EffectTable(c.Bytes(Far.Image(0x3BF6, 0x106), EffectTable.BlockSize + EffectTable.RecordSize, "the effect list"),
            c.Word(WorldRam.Ds(0x1E24), "the effect count DS:1E24")), UnportedEffectServices.Instance);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), c.Registers(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { })) { Effects = effects };
        world.Traps.Skills.Tables = new SkillTables(c.Bytes(Far.Image(0x3FAA, 0), 0x100, "the skill tables 3FAA:0000"), c.Bytes(Far.Image(0x3FB6, 0), 0x100, "the equipment lists 3FB6:0000"));
        return (world, store, itemAt, combatAt, characterAt);
    }

    /// <summary>
    /// The cells every object-graph call leaves: the catalog (the reference entry), the error word DS:42D0, the last field DS:42C8 (compared by its linear address)
    /// and its type 377C:0005, against the original's exit. Returns a difference, or null.
    /// </summary>
    private static string? ObjectLatches(WorldEntryCase c, Projection p, ObjectStore store, int itemAt, int combatAt, int characterAt)
    {
        p.Cell("the object catalog", WorldRam.Catalog, store.Catalog.ToArray());
        p.Word("the error word DS:42D0", WorldRam.Ds(0x42D0), store.LastError);
        var field = store.LastField is { } f
            ? f.Kind switch
            {
                ObjectKind.Item => itemAt + f.Index * 21 + f.Offset,
                ObjectKind.Combatant => combatAt + f.Index * 58 + f.Offset,
                ObjectKind.Character => characterAt + f.Index * 71 + f.Offset,
                _ => -1,
            }
            : Far.Linear(c.Entry.Integer(WorldRam.Ds(0x42C8), 4, false, "DS:42C8"));
        var exitField = Far.Linear(c.State.Exit.Integer(WorldRam.Ds(0x42C8), 4, false, "exit DS:42C8"));
        if (field != exitField)
        {
            return $"the last field DS:42C8: original {exitField:X5}, C# {field:X5}";
        }
        var type = store.LastField is null ? c.Entry.Integer(Far.Image(0x377C, 5), 1, false, "377C:0005") : store.LastType;
        var exitType = c.State.Exit.Integer(Far.Image(0x377C, 5), 1, false, "exit 377C:0005");
        if (type != exitType)
        {
            return $"the last field type 377C:0005: original {exitType:X2}, C# {type:X2}";
        }
        p.Homeless("the object accessor's field latch DS:42C8 (compared by its linear address)", WorldRam.Ds(0x42C8), 4);
        p.Homeless("the object accessor's type latch 377C:0005 (compared)", Far.Image(0x377C, 5), 1);
        return null;
    }

    // orig: sub_8802F exe 0x803EF and sub_8804A exe 0x8040A (near, (actor)) are sub_881E2 exe 0x805A2 (far, (actor, slot list far, id list far)) with the lists 3FB6:0000 / 3FB7:0000
    // and no id list; the answer is AX (1 when a carried item sits in a listed slot). The list pointers are read from the stack, so a list the C# does not know is refused
    private static string? Equipment(WorldEntryCase c, Projection p, bool near)
    {
        var (world, store, itemAt, combatAt, characterAt) = ObjectWorld(c);
        int actor = c.Argument(0, far: !near), slots, ids = -1;
        if (near)
        {
            slots = c.State.FileOffset == 0x803EF ? SkillTables.ListA : SkillTables.ListB;
        }
        else
        {
            var (list, none) = (c.Entry.Integer(StackAt(c, 6), 4, false, "the slot list pointer"), c.Entry.Integer(StackAt(c, 10), 4, false, "the id list pointer"));
            var offset = Far.Linear(list) - Far.Image(0x3FB6, 0);
            slots = offset == 0 ? SkillTables.ListA : offset == 16 ? SkillTables.ListB : throw new WorldLoaderLimit($"the slot list pointer {list:X8} is not a list the C# names");
            ids = none == 0 ? -1 : throw new WorldLoaderLimit("the state passes an id list, which this replay does not model");
        }
        var result = world.Traps.Skills.HasEquipment(actor, slots, ids);
        return ObjectLatches(c, p, store, itemAt, combatAt, characterAt) ?? Returned("whether an item sits in a listed slot", c.ReturnedWord, result ? 1 : 0);
    }

    /// <summary>The linear address of the stack bytes at the given offset from the entry stack pointer (the return address is first: 2 bytes near, 4 far).</summary>
    private static int StackAt(WorldEntryCase c, int bytesAfterEntrySp)
    {
        var frame = c.State.Payload.GetProperty("stack_frame");
        return frame.GetProperty("ss").GetInt32() * 16 + frame.GetProperty("entry_sp").GetInt32() + bytesAfterEntrySp;
    }

    // orig: sub_281AE exe 0x1D5AE (AttackReach.Reaches): (combat record far pointer, distance) far; the C# takes the combat pool index, which the pointer names
    private static string? Reaches(WorldEntryCase c, Projection p)
    {
        var (world, store, itemAt, combatAt, characterAt) = ObjectWorld(c);
        var pointer = Far.Linear(c.Entry.Integer(StackAt(c, 4), 4, false, "the combat record pointer"));
        if ((pointer - combatAt) % 58 != 0 || (pointer - combatAt) / 58 is < 0 or >= 42)
        {
            throw new WorldLoaderLimit($"the record pointer {pointer:X5} is not a combat pool record");
        }
        c.Bytes(Far.Image(0x37BD, 0x181), CombatState.Pool, "the combat counters 37BD:0181").CopyTo(world.CombatState.BlowsUsed, 0);
        c.Bytes(Far.Image(0x37BD, 0x1AB), CombatState.Pool, "the swing flags 37BD:01AB").CopyTo(world.CombatState.Swings, 0);
        var distance = (short)c.Entry.Integer(StackAt(c, 8), 2, true, "the distance");
        var result = new AttackReach(world).Reaches((pointer - combatAt) / 58, distance);
        p.Cell("the attack code scratch byte 37BD:0006", Far.Image(0x37BD, 6), [world.CombatState.AmmunitionEnchant]);
        return ObjectLatches(c, p, store, itemAt, combatAt, characterAt) ?? Returned("whether the weapon reaches", c.ReturnedWord, result);
    }
}
