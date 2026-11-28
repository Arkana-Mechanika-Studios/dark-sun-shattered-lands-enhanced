using System.Buffers.Binary;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Objects;

/// <summary>
/// The graph of records that hangs from an object (a creature's combat record, its character record and its items): collecting
/// it into a list of entries, and freeing it, which gives every record back to its pool and every handle back to the catalog.
/// </summary>
// orig: collect sub_2BACD exe 0x20ECD, free sub_2BD34 exe 0x21134, release from a node sub_2BD76 exe 0x21176 and its recursion
// sub_2BDB1 exe 0x211B1 (named symbolic assembly), the handle resolver sub_2C0B7 exe 0x214B7 matched; the maintainers' notes (not published)
// "Graph cleanup"; tests: ActorCreationReplayTests, ObjectContentsTests
public sealed class ObjectGraphs(ObjectStore store, CatalogFreeLists freeLists, RecordPools pools)
{
    /// <summary>The entries a graph buffer holds; a graph of 79 entries is the longest that collects with its terminator.</summary>
    public const int Entries = 80;

    /// <summary>The bytes of a graph buffer.</summary>
    public const int BufferSize = Entries * RdffHeader.Size;

    private const int LongestGraph = 79;
    private const byte HandleType = 0x15;
    private const byte FirstWorkingKind = 5;

    /// <summary>
    /// Collects the graph of an object into entries (depth first, through the kinds' traversal descriptors): operation 1 for
    /// the object, 2 for a record it owns, 3 for a reference to a record that is kept elsewhere, 4 for the next record of a
    /// chain; each with its parent entry, pool kind and index, the property that leads to it and the size of its record. A
    /// final entry has operation 0xFF; the first entry's parent byte holds the count. Returns the count, 0 when the object is
    /// not a record of the first five kinds.
    /// </summary>
    // orig: sub_2BACD exe 0x20ECD
    // C: records of the name and template kinds and records with no index are not followed; at 79 entries the walk stops; an
    // object with no record sets the first entry's property to the handle it was given
    public int Collect(int handle, Span<byte> graph)
    {
        var (count, parent, lastKind) = (0, 0, 0);
        var (current, property) = (handle, handle);
        var stack = new ObjectGraph.Stack(store);
        while ((ushort)current < ObjectStore.NoObject && count < LongestGraph)
        {
            var kind = (byte)store.Entry(current).Kind;
            if (kind == 0 || kind > FirstWorkingKind)
            {
                Node(graph, 0).Property = (short)current;
                count = 0;
                break;
            }
            int operation;
            if (lastKind == 0)
            {
                operation = (int)RdffOperation.Root;
            }
            else if (TypeOf(property) == ObjectStore.NextItemType)
            {
                operation = (int)RdffOperation.Chain;
            }
            else
            {
                operation = current == ObjectStore.ReferenceHandle ? (int)RdffOperation.Reference : (int)RdffOperation.Child;
            }
            var node = Node(graph, count);
            node.Operation = (byte)operation;
            if (operation != (int)RdffOperation.Reference)
            {
                lastKind = kind;
            }
            node.Kind = kind;
            node.Index = (short)store.Entry(current).Index;
            node.Parent = (sbyte)parent;
            node.Property = (short)property;
            node.PayloadSize = (ushort)store.Layout.Stride((ObjectKind)kind);
            ObjectGraph.PushChildren(store, current, 0, stack, count);
            do
            {
                current = stack.Pop(out var field, out parent);
                property = field;
                if (TypeOf(field) == ObjectStore.NextItemType)
                {
                    // DIVERGENCE: an empty stack whose first slot held a next-item link is treated as such a link by the original,
                    // which then pops again for ever; here that is a fatal error
                    if (current == ObjectStore.NoObject)
                    {
                        throw new ScriptFatalException("The object graph walk pops an empty stack that last held a next-item link; the original loops forever.");
                    }
                    // a next-item link holds a record index of the kind being walked: it becomes the reference handle's
                    store.SetEntry(ObjectStore.ReferenceHandle, (ObjectKind)lastKind, current);
                    current = ObjectStore.ReferenceHandle;
                }
            }
            while (current != ObjectStore.NoObject && !Followed(current));
            count++;
            if (current == ObjectStore.NoObject)
            {
                break;
            }
        }
        if ((ushort)current < ObjectStore.NoObject && (byte)store.Entry(current).Kind > FirstWorkingKind)
        {
            count = 0;
        }
        Node(graph, count).Operation = RdffHeader.EndOperation;
        Node(graph, 0).Parent = (sbyte)count;
        return count;
    }

    /// <summary>Frees an object's graph: every record goes back to its pool and every handle but the object's own to the catalog.</summary>
    // orig: sub_2BD34 exe 0x21134 (collect, then sub_2BD76 from the first entry)
    public void Free(int handle)
    {
        if ((ushort)handle < ObjectStore.NoObject && store.Entry(handle).Kind != ObjectKind.None)
        {
            var graph = new byte[BufferSize];
            Collect(handle, graph);
            Release(graph, 0);
        }
    }

    /// <summary>Resolves the graph's handles, then releases it from an entry on.</summary>
    // orig: sub_2BD76 exe 0x21176
    public void Release(Span<byte> graph, int start)
    {
        var handles = new short[Entries];
        var first = Node(graph, 0);
        ResolveHandles(graph, first.Parent, (ushort)first.Property, handles);
        Release(graph, start, handles);
    }

    /// <summary>
    /// The catalog handle each entry's record is reached through: the object's own for the first, the value of the parent's
    /// property for a record the object owns (operation 2), the reference handle for the others.
    /// </summary>
    // orig: sub_2C0B7 exe 0x214B7 matched
    public void ResolveHandles(Span<byte> graph, int count, int root, Span<short> handles)
    {
        for (var i = 0; i < count; i++)
        {
            var node = Node(graph, i);
            if (node.Operation == (int)RdffOperation.Child)
            {
                var parent = Node(graph, node.Parent);
                store.SetEntry(ObjectStore.ReferenceHandle, (ObjectKind)parent.KindByte, parent.Index);
                handles[i] = (short)store.ReadField(ObjectStore.ReferenceHandle, node.Property);
            }
            else
            {
                handles[i] = ObjectStore.ReferenceHandle;
            }
        }
        handles[0] = (short)root;
    }

    /// <summary>
    /// Releases one entry's record and handle, repairs the reference that led to it, hands its chained successors to its
    /// parent, and releases the entries below it.
    /// </summary>
    // orig: sub_2BDB1 exe 0x211B1
    // DIVERGENCE: when a successor cannot be linked, or a handle for it cannot be allocated, the original loops forever; here
    // that is a fatal error, so the failure is exposed instead of looking like a cleanup
    public void Release(Span<byte> graph, int entry, Span<short> handles)
    {
        var node = Node(graph, entry);
        switch (node.Kind)
        {
            case (ushort)ObjectKind.Item:
                pools.ReleaseItem(node.Index);
                break;
            case (ushort)ObjectKind.Combatant:
                pools.ReleaseCombat(node.Index);
                break;
            case (ushort)ObjectKind.Character:
                pools.ReleaseCharacter(node.Index);
                break;
            default:
                return;
        }
        var released = handles[entry];
        if (released < 0x20C)
        {
            freeLists.Free(released);
        }
        var parentEntry = -1;
        var property = 0;
        if (entry != 0)
        {
            property = node.Property;
            parentEntry = node.Parent;
            if (handles[parentEntry] != ObjectStore.NoObject)
            {
                var parent = Node(graph, parentEntry);
                store.SetEntry(ObjectStore.ReferenceHandle, (ObjectKind)parent.KindByte, parent.Index);
                store.WriteField(ObjectStore.ReferenceHandle, property, ObjectStore.NoObject);
            }
            else
            {
                parentEntry = -1;
            }
        }
        handles[entry] = ObjectStore.NoObject;
        var count = Node(graph, 0).Parent;
        for (var i = entry + 1; i < count; i++)
        {
            var child = Node(graph, i);
            if (child.Parent == entry && TypeOf(child.Property) == ObjectStore.NextItemType && handles[i] != ObjectStore.NoObject && parentEntry >= 0
                && handles[parentEntry] != ObjectStore.NoObject && store.Entry(ObjectStore.ReferenceHandle).Kind != ObjectKind.None)
            {
                Relink(child, i, property, handles);
                child.Parent = (sbyte)parentEntry;
                child.Property = (short)property;
            }
        }
        for (var i = entry + 1; i < count; i++)
        {
            if (Node(graph, i).Parent == entry && handles[i] != ObjectStore.NoObject)
            {
                Release(graph, i, handles);
            }
        }
    }

    // a chained successor takes the place of the released record in its parent's property
    private void Relink(RdffHeader child, int entry, int property, Span<short> handles)
    {
        switch (TypeOf(property))
        {
            case HandleType:
                var handle = freeLists.Pop(CatalogList.Reserved);
                if (handle == ObjectStore.NoObject)
                {
                    throw new ScriptFatalException("No reserved handle is free to relink a released record's successor; the original loops forever.");
                }
                store.SetEntry(handle, (ObjectKind)child.KindByte, child.Index);
                store.WriteField(ObjectStore.ReferenceHandle, property, handle);
                handles[entry] = (short)handle;
                break;
            case ObjectStore.NextItemType:
                store.WriteField(ObjectStore.ReferenceHandle, property, child.Index);
                break;
            default:
                throw new ScriptFatalException($"Property {property} cannot take a released record's successor; the original loops forever.");
        }
    }

    // a record the walk follows: it has an index, and its kind is an item, combatant or character
    private bool Followed(int handle)
    {
        var (kind, index) = store.Entry(handle);
        return index != ObjectStore.NoObject && (short)index >= 0 && kind is ObjectKind.Item or ObjectKind.Combatant or ObjectKind.Character;
    }

    private byte TypeOf(int field) => (uint)field < ObjectLayout.FieldCount ? store.Layout.Type(field) : (byte)0;

    internal static RdffHeader Node(Span<byte> graph, int entry) => new(graph.Slice(entry * RdffHeader.Size, RdffHeader.Size));
}
