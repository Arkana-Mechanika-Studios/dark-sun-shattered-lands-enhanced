using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>How an entry of a contents list was reached from its parent.</summary>
public enum ContentRole : byte
{
    /// <summary>The object the list was made for.</summary>
    Root = 1,

    /// <summary>Through a field holding an object handle (equipment, a pack).</summary>
    Held = 2,

    /// <summary>Through a field holding a record reference (a combatant's character).</summary>
    Referenced = 3,

    /// <summary>Through an item's next-item link: the following item of the chain.</summary>
    Next = 4,
}

/// <summary>One object found by a contents walk: a typed view of an entry of the graph buffer.</summary>
public readonly struct ContentEntry(byte[] graph, int at)
{
    public ContentRole Role => (ContentRole)ObjectGraphs.Node(graph, at).Operation;

    /// <summary>The entry whose field led here (the list's own count for the first entry).</summary>
    public int Parent => ObjectGraphs.Node(graph, at).Parent;

    public ObjectKind Kind => (ObjectKind)ObjectGraphs.Node(graph, at).KindByte;

    /// <summary>The record's index in its kind's pool.</summary>
    public int Index => ObjectGraphs.Node(graph, at).Index;

    /// <summary>The parent's field that led here; for the first entry, the object's handle.</summary>
    public int Field => ObjectGraphs.Node(graph, at).Property;
}

/// <summary>The objects an object holds, in the order the walk met them: the object itself first, at most 79 entries.</summary>
public sealed class ContentList(byte[] graph, int count, int root)
{
    /// <summary>The handle the list was made for.</summary>
    public int Root { get; } = root;

    /// <summary>The graph buffer the entries are views of (see <see cref="ObjectGraphs.Collect"/>).</summary>
    public byte[] Graph { get; } = graph;

    public int Count { get; } = count;

    public IReadOnlyList<ContentEntry> Entries => [.. Enumerable.Range(0, Count).Select(i => this[i])];

    public ContentEntry this[int index] => new(Graph, index);
}

/// <summary>
/// The contents of an object (a combatant's equipment and pack, an item's contents and the items after it in its chain) as typed
/// entries over the object graph, and the move of an item into another holder's pack. Collecting a graph, resolving its handles,
/// releasing it and finding an item's slot are <see cref="ObjectGraphs"/> and <see cref="ItemSlots"/>.
/// </summary>
// orig: the mover sub_2C18C exe 0x2158C (named symbolic assembly); the walk, release and slot search are ObjectGraphs' and
// ItemSlots'; tests: ObjectContentsTests
// orig: sub_2C16C exe 0x2156C (mapped by the gap audit: this reproduces it)
public sealed class ObjectContents
{
    /// <summary>The most entries a list holds (the walk stops there).</summary>
    public const int MaxEntries = 0x4F;

    /// <summary>The field of a combatant or an item that holds its pack.</summary>
    public const int PackField = ObjectStore.PackLink;

    /// <summary>The slot request meaning "any free pack slot".</summary>
    public const int AnyPackSlot = -2;

    private const int NextItemField = 1;
    private const int EquippedSlotField = 85;
    private const byte HandleType = 0x15;

    private readonly ObjectStore store;
    private readonly CatalogFreeLists freeLists;
    private readonly ItemSlots slots;

    public ObjectContents(ObjectStore store, CatalogFreeLists freeLists)
    {
        (this.store, this.freeLists) = (store, freeLists);
        var pools = new RecordPools(store);
        Graphs = new ObjectGraphs(store, freeLists, pools);
        slots = new ItemSlots(pools, Graphs);
    }

    /// <summary>Contents over services that already exist (a replay shares the record pools and graphs with the world it rebuilt).</summary>
    public ObjectContents(ObjectStore store, CatalogFreeLists freeLists, ObjectGraphs graphs, ItemSlots slots)
    {
        (this.store, this.freeLists, Graphs, this.slots) = (store, freeLists, graphs, slots);
    }

    /// <summary>The graphs the lists are collected, resolved and released by.</summary>
    public ObjectGraphs Graphs { get; }

    /// <summary>Makes the list of an object's contents.</summary>
    // orig: sub_2BACD exe 0x20ECD, as ObjectGraphs.Collect
    public ContentList Gather(int obj) => Gather(obj, new byte[ObjectGraphs.BufferSize]);

    /// <summary>The same into a buffer the caller owns (the original's callers keep theirs on the stack, stale entries included).</summary>
    public ContentList Gather(int obj, byte[] graph)
    {
        var count = Graphs.Collect(obj, graph);
        return new ContentList(graph, count, count > 0 ? (ushort)ObjectGraphs.Node(graph, 0).Property : obj);
    }

    // the handles of a list's entries, as ObjectGraphs.ResolveHandles works them out
    private short[] HandlesOf(ContentList list)
    {
        var handles = new short[ObjectGraphs.Entries];
        Graphs.ResolveHandles(list.Graph, list.Count, list.Root, handles);
        return handles;
    }

    /// <summary>
    /// Moves an entry (an item with what it holds) of one list to the front of a holder's chain under a link field of the holder
    /// (the pack, usually), giving it a slot; the item after it in its old chain takes its place there.
    /// </summary>
    /// <param name="source">the contents the entry belongs to</param>
    /// <param name="index">the entry</param>
    /// <param name="request">the slot asked for (-2: any free pack slot)</param>
    /// <param name="holder">the contents of the object receiving it</param>
    /// <param name="link">the holder's field the chain hangs from</param>
    /// <param name="parent">the entry of the holder the link belongs to (0: the object itself)</param>
    /// <returns>whether it was moved</returns>
    // orig: sub_2C18C exe 0x2158C (named symbolic assembly), called with the entry of the holder to use as 0 and a mode of 0x4F
    // (the pack field), or with a negative link (the held item: the record goes under the holder's own handle); the slot is ItemSlots.FreeSlot (sub_2C469 exe 0x21869)
    // C: the entry's own record becomes the chain's first item by repointing the chain's handle at it, and its next-item link takes
    // the old first item; only an item can be moved and only into a chain of items
    // C: the holder's handles are worked out for their effect on the reference handle only
    public bool Move(ContentList source, int index, int request, ContentList holder, int link, int parent = 0)
    {
        if (holder.Count >= MaxEntries || slots.FreeSlot(holder.Graph, request) is not { } slot)
        {
            return false;
        }
        HandlesOf(holder);
        if (link < 0)
        {
            // the negative link: the holder is an object of its own with at most its own entry (the held item of the inventory screens);
            // the entry's record goes under the holder's own handle, in front of nothing
            // orig: sub_2C18C exe 0x2158C, the branch at +0x4C (parent word 0 and a count of at most 1, else it fails)
            if (parent != 0 || holder.Count > 1)
            {
                return false;
            }
            var held = (short)holder.Root;
            Insert(source, index, held, ObjectStore.NoObject);
            store.WriteField(held, EquippedSlotField, slot);
            return true;
        }
        CopyToReference(holder[parent]);
        var anchor = (short)store.ReadField(ObjectStore.ReferenceHandle, link);
        var first = ObjectStore.NoObject;
        if ((ushort)anchor >= ObjectStore.NoObject)
        {
            anchor = (short)freeLists.Pop(CatalogList.Reserved);
            if (anchor == ObjectStore.NoObject)
            {
                return false;
            }
            store.WriteField(ObjectStore.ReferenceHandle, link, anchor);
        }
        else
        {
            if (store.LastError != 0 || store.Entry(anchor).Kind != ObjectKind.Item || source[index].Kind != ObjectKind.Item)
            {
                return false;
            }
            first = store.Entry(anchor).Index;
        }
        var entry = source[index];
        if (store.Entry(anchor).Kind != entry.Kind || entry.Index != first)
        {
            Insert(source, index, anchor, first);
        }
        store.WriteField(anchor, EquippedSlotField, slot);
        return true;
    }

    /// <summary>The anchor handle now names the entry's record, and the record is linked in front of the old first item.</summary>
    private void Insert(ContentList source, int index, int anchor, int first)
    {
        var entry = source[index];
        store.SetEntry(anchor, entry.Kind, entry.Index);
        var following = (short)store.ReadField(anchor, NextItemField);
        if (store.LastError != 0)
        {
            following = ObjectStore.NoObject;
        }
        store.WriteField(anchor, NextItemField, first);
        if (following != ObjectStore.NoObject)
        {
            // the entry had an item after it in its old chain: that takes its place under the old holder
            switch (store.Layout.Type(entry.Field))
            {
                case HandleType:
                    store.SetIndex(HandlesOf(source)[index], following);
                    break;
                case ObjectStore.NextItemType:
                    CopyToReference(source[entry.Parent]);
                    store.WriteField(ObjectStore.ReferenceHandle, NextItemField, following);
                    break;
            }
            return;
        }
        freeLists.Free(HandlesOf(source)[index]);
        if (index != 0)
        {
            CopyToReference(source[entry.Parent]);
            store.WriteField(ObjectStore.ReferenceHandle, entry.Field, ObjectStore.NoObject);
        }
    }

    private void CopyToReference(ContentEntry entry) => store.SetEntry(ObjectStore.ReferenceHandle, entry.Kind, entry.Index);
}
