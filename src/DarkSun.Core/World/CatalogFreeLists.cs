using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>The three free lists of catalog handles, by the range they serve.</summary>
public enum CatalogList
{
    /// <summary>Handles 5..47: the actors that can hold orders.</summary>
    // orig: head DS:4D70
    OrderSlots,

    /// <summary>Handles 48..319.</summary>
    // orig: head DS:4D74, in-use count DS:4C4A
    Actors,

    /// <summary>Handles 320..519.</summary>
    // orig: head DS:4D72, in-use count DS:4C48
    Reserved,
}

/// <summary>
/// The free lists of the object catalog. A free handle's index word holds the next free handle (9999 ends a list), so
/// the lists live in the catalog's own bytes; the heads and the in-use counts of the two larger lists are engine state.
/// </summary>
// orig: sub_2A87E exe 0x1FC7E (pop) and sub_2A901 exe 0x1FD01 (push) matched; the heads DS:4D70/4D72/4D74 and counts
// DS:4C48/4C4A; tests: CatalogFreeListsTests, ActorReplayTests
// the saved game keeps the heads and counts as words (blocks 10, 14, 12, 16, 15; the maintainers' notes (not published)): Restore puts them back
// orig: sub_2A137 exe 0x1F537 (mapped by the gap audit: this reproduces it)
// orig: sub_2A870 exe 0x1FC70 (mapped by the gap audit: this reproduces it)
public sealed class CatalogFreeLists(ObjectStore objects)
{
    private const int FirstListed = 5;
    private const int EndListed = 0x208;
    private const int OrderSlotEnd = 48;
    private readonly short[] _heads = [ObjectStore.NoObject, ObjectStore.NoObject, ObjectStore.NoObject];
    private readonly short[] _counts = new short[3];

    /// <summary>Whether the heads and counts are a saved game's (Restore), which a load must not rebuild from the catalog.</summary>
    public bool Restored { get; private set; }

    /// <summary>A list's first free handle (9999 for none).</summary>
    public short Head(CatalogList list) => _heads[(int)list];

    public void SetHead(CatalogList list, int head) => _heads[(int)list] = (short)head;

    /// <summary>The count the original keeps for the two larger lists: it rises on every pop and falls on every push.</summary>
    // orig: DS:4C4A (actors) and DS:4C48 (reserved); the order-slot list has none
    public short Count(CatalogList list) => _counts[(int)list];

    public void SetCount(CatalogList list, int count) => _counts[(int)list] = (short)count;

    /// <summary>Puts a saved game's heads and counts back; the lists themselves are in the catalog's index words, which the save holds.</summary>
    // orig: save_restore_bank exe 0x68DDE reads blocks 10, 14, 12 (heads DS:4D70, 4D72, 4D74) and 16, 15 (counts DS:4C48, 4C4A)
    public void Restore(short orderSlots, short reserved, short actors, short reservedCount, short actorsCount)
    {
        _heads[(int)CatalogList.OrderSlots] = orderSlots;
        _heads[(int)CatalogList.Reserved] = reserved;
        _heads[(int)CatalogList.Actors] = actors;
        _counts[(int)CatalogList.Reserved] = reservedCount;
        _counts[(int)CatalogList.Actors] = actorsCount;
        Restored = true;
    }

    /// <summary>Takes the first handle off a list and clears its index word; 9999 when the list is empty.</summary>
    // orig: sub_2A87E exe 0x1FC7E matched
    public int Pop(CatalogList list)
    {
        var head = _heads[(int)list];
        if (head == ObjectStore.NoObject)
        {
            return ObjectStore.NoObject;
        }
        if (list != CatalogList.OrderSlots)
        {
            _counts[(int)list]++;
        }
        _heads[(int)list] = (short)objects.Entry(head).Index;
        objects.SetIndex(head, 0);
        return head;
    }

    /// <summary>
    /// Rebuilds the three lists from the catalog, as a loaded game needs them: every handle without a kind goes on the list of its
    /// range, lowest first, so the highest free handle is the first to be taken; the counts are the handles in use.
    /// </summary>
    // orig: the only world without saved lists (a save holds them: Restore) is a new game, whose lists the start-up reset sub_742A5 builds: 0x30..0x13F
    // released onto the actors' list, 0x140..0x207 onto the reserved list and 4..0x2F pushed through sub_2A901, which refuses handles below 5, so handle 4
    // is never listed and the order-slot list is 47..5. The native creation stage (oracle/contracts/sweeps/creations/creation-halfling-cleric-c1,
    // cr16_reads free_list_heads, free_list_counts, order_slot_chain, actor/reserved chains and catalog_sha256) equals this rebuild at the title and after
    // every event to the title's Start; a rebuild from handle 4 makes all 29 events differ (forced, temporary)
    public void Rebuild()
    {
        Restored = false;
        foreach (var list in new[] { CatalogList.OrderSlots, CatalogList.Reserved, CatalogList.Actors })
        {
            _heads[(int)list] = ObjectStore.NoObject;
            _counts[(int)list] = 0;
        }
        for (var handle = FirstListed; handle < EndListed; handle++)
        {
            var list = handle < OrderSlotEnd ? CatalogList.OrderSlots : handle < ObjectStore.ActorHandles ? CatalogList.Actors : CatalogList.Reserved;
            if (objects.Entry(handle).Kind != ObjectKind.None)
            {
                _counts[(int)list]++;
                continue;
            }
            objects.SetIndex(handle, _heads[(int)list]);
            _heads[(int)list] = (short)handle;
        }
        _counts[(int)CatalogList.OrderSlots] = 0;
    }

    /// <summary>Takes a handle of the reserved range (320..519) and gives it a record kind and index; 9999 when none is free.</summary>
    // orig: sub_2A987 exe 0x1FD87 (pop of the reserved list, then the catalog entry's kind byte and index word)
    public int Allocate(int kind, int index)
    {
        var handle = Pop(CatalogList.Reserved);
        if (handle != ObjectStore.NoObject)
        {
            objects.SetEntry(handle, (ObjectKind)(byte)kind, index);
        }
        return handle;
    }

    /// <summary>Frees a handle: one of the reserved range (320..519) goes back on its list, any other only loses its kind.</summary>
    // orig: sub_2A8D1 exe 0x1FCD1 matched
    public void Free(int handle)
    {
        if (handle is >= 0x140 and < EndListed)
        {
            Push(handle, CatalogList.Reserved);
        }
        else
        {
            objects.ClearKind(handle);
        }
    }

    /// <summary>Releases a handle onto a list: its kind is cleared and it becomes the head, unless it is listed already.</summary>
    // orig: sub_2A901 exe 0x1FD01 matched; handles below 5 (the party) and above 519 are never listed
    // DIVERGENCE: the original walks a list that loops back on itself forever; here that is a fatal error
    public void Push(int handle, CatalogList list)
    {
        if (handle < FirstListed || handle >= EndListed)
        {
            return;
        }
        var visited = 0;
        for (var cell = _heads[(int)list]; cell != ObjectStore.NoObject; cell = (short)objects.Entry(cell).Index)
        {
            if (cell == handle)
            {
                return;
            }
            if (++visited > objects.Count)
            {
                throw new ScriptFatalException("A catalog free list loops back on itself.");
            }
        }
        if (list != CatalogList.OrderSlots)
        {
            _counts[(int)list]--;
        }
        objects.ClearKind(handle);
        var next = _heads[(int)list];
        _heads[(int)list] = (short)handle;
        objects.SetIndex(handle, next);
    }
}
