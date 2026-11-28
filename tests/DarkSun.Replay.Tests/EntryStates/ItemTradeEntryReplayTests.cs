using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, sub_7C86D exe 0x73EBD (ItemTrade.Greeted(actor, target), the order update's greeting: the actor takes the target's first item into a free
/// storage position). The call moves an item between two object graphs, so the typed map covers every cell it writes: the object catalog 3972:0C36 (524
/// handles of 3 bytes), the item pool DS:165D (400 records of 21 bytes) with the combat pool DS:1665 and character pool DS:1661 the graphs hang from, the
/// catalog free-list heads DS:4D70 (order slots), DS:4D72 (reserved) and DS:4D74 (actors) with the counts DS:4C48 (reserved) and DS:4C4A (actors) that
/// The recording track's recorded-session projection names, and the object accessor's latches DS:42C8 (the far address of the field last accessed), DS:42D0 (the error word) and
/// 377C:0005 (the type code of the field last looked up). Every one is compared with the original's exit state.
/// </summary>
public sealed class ItemTradeEntryReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private const int Catalog = PowersEntryCase.Catalog;
    private const int CatalogBytes = PowersEntryCase.CatalogHandles * 3;
    private const int ItemRecords = 400;
    private const int ItemStride = 21;
    private const int CombatRecords = 42;
    private const int CombatStride = 58;
    private const int CharacterStride = 71;

    public static IEnumerable<object[]> States() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.FileOffset == 0x73EBD)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    private static int Ds(int offset) => Far.Image(0x4356, offset);

    [Fact]
    public void TheIndexNamesTheFourItemTradeStates()
    {
        var f = Index.Functions.Single(x => x.FileOffset == 0x73EBD);
        Assert.Equal(4, f.Cases.Count);
    }

    [Theory]
    [MemberData(nameof(States))]
    public void AGreetingReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        if (GameDirectory.Locate() is not { } folder)
        {
            output.WriteLine("not replayed: no game folder (the object layout comes from GPLDATA.GFF)");
            return;
        }
        var c = PowersEntryCase.Load(state, 2);
        Assert.Null(c.ExitProblem());
        var (actor, target) = ((short)c.Args[0], (short)c.Args[1]);
        var ram = state.Entry;

        // the pools: DS:165D items, DS:1665 combat records, DS:1661 character records (far pointer cells), sized to the next pool's start
        var itemAt = Far.Linear(ram.Integer(Ds(0x165D), 4, false, "DS:165D"));
        var combatAt = Far.Linear(ram.Integer(Ds(0x1665), 4, false, "DS:1665"));
        var characterAt = Far.Linear(ram.Integer(Ds(0x1661), 4, false, "DS:1661"));
        var characterBytes = (combatAt - characterAt) / CharacterStride * CharacterStride;
        var items = ram.Read(itemAt, ItemRecords * ItemStride, "the item pool");
        var combat = ram.Read(combatAt, CombatRecords * CombatStride, "the combat pool");
        var characters = ram.Read(characterAt, characterBytes, "the character pool");
        var catalog = ram.Read(Catalog, CatalogBytes, "the object catalog");

        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var store = new ObjectStore(library.ReadObjectLayout(), catalog, [items, combat, null, characters, null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
        var lists = world.Resolver.FreeLists;
        short Word(int offset) => (short)ram.Integer(Ds(offset), 2, true, $"DS:{offset:X}");
        lists.Restore(Word(0x4D70), Word(0x4D72), Word(0x4D74), Word(0x4C48), Word(0x4C4A));
        world.Inventory.State.HeldNode = -1;

        world.ItemTrade.Greeted(actor, target);

        // every pool, the catalog, the heads and counts and the accessor's latches against the exit
        var exit = state.Exit;
        var differences = new List<string>();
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
        Compare("the object catalog", store.Catalog.ToArray(), Catalog);
        Compare("the item pool", items, itemAt);
        Compare("the combat pool", combat, combatAt);
        Compare("the character pool", characters, characterAt);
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
        Cell("error word", 0x42D0, store.LastError);
        // DS:42C8 is the far address of the field last accessed: its pool's pointer plus index * stride plus offset (unchanged when none was)
        var field = store.LastField is { } f
            ? f.Kind switch
            {
                ObjectKind.Item => itemAt + f.Index * ItemStride + f.Offset,
                ObjectKind.Combatant => combatAt + f.Index * CombatStride + f.Offset,
                ObjectKind.Character => characterAt + f.Index * CharacterStride + f.Offset,
                _ => -1,
            }
            : Far.Linear(ram.Integer(Ds(0x42C8), 4, false, "DS:42C8"));
        var exitField = Far.Linear(exit.Integer(Ds(0x42C8), 4, false, "exit DS:42C8"));
        if (field != exitField)
        {
            differences.Add($"the last field DS:42C8: original {exitField:X5}, C# {field:X5}");
        }
        // 377C:0005 is the type code of the field last looked up
        var exitType = exit.Integer(Far.Image(0x377C, 5), 1, false, "exit 377C:0005");
        if (store.LastType != exitType)
        {
            differences.Add($"the last field type 377C:0005: original {exitType:X2}, C# {store.LastType:X2}");
        }

        // every cell the original wrote lies in a mapped region (nothing is silently dropped)
        var homed = new (int Start, int End)[]
        {
            (Catalog, Catalog + CatalogBytes), (itemAt, itemAt + items.Length), (combatAt, combatAt + combat.Length),
            (characterAt, characterAt + characters.Length), (Ds(0x4D70), Ds(0x4D70) + 6), (Ds(0x4C48), Ds(0x4C48) + 4), (Ds(0x42C8), Ds(0x42C8) + 10),
            (Far.Image(0x377C, 5), Far.Image(0x377C, 5) + 1),
        };
        var unhomed = state.Writes().Where(w => !homed.Any(h => h.Start <= w.Linear && w.Linear + w.After.Length <= h.End)).Select(w => $"{w.Linear:X5}[{w.After.Length}]").ToList();
        output.WriteLine($"{function} {id}: greeted({actor}, {target}): {(differences.Count == 0 ? "equal" : string.Join("; ", differences))}; {state.Writes().Count()} original writes, unmapped [{string.Join(", ", unhomed)}]");
        Assert.Empty(unhomed);
        Assert.Empty(differences);
    }
}
