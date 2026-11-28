using DarkSun.Core.Scripting;
using DarkSun.Core.Text;
using DarkSun.Core.World;

namespace DarkSun.Core.Objects;

/// <summary>
/// Builds the records of a creature or item from its RDFF resource: the records of the resource are copied into pool slots and
/// hung from the object handle the caller owns, the way the resource says (its operations), and the creature's items are given
/// equipment slots and its hit points started.
/// </summary>
// orig: RDFF instantiation sub_71570 exe 0x68000 (gpldisk_ictrl_check; named symbolic assembly), its operation helpers
// sub_71907 exe 0x68397, sub_71947 exe 0x683D7 (matched), sub_71986 exe 0x68416, sub_719F4 exe 0x68484, the handle allocator
// sub_71A56 exe 0x684E6, the map entry sub_71F00 exe 0x68990 (matched) and the map lookup sub_71F3C exe 0x689CC;
// the maintainers' notes (not published); tests: ActorCreationReplayTests
// orig: sub_71947 exe 0x683D7
// orig: sub_719F4 exe 0x68484
public sealed class RdffInstantiator(ObjectStore store, CatalogFreeLists freeLists, RecordPools pools, ObjectGraphs graphs,
    ItemSlots itemSlots, IResourceSource resources, IReclaimer reclaimer, PathTable paths)
{
    /// <summary>The result of an instantiation that worked.</summary>
    public const int Done = 0;

    /// <summary>The result when the resource has no bytes, or built a creature with no character record.</summary>
    public const int Unreadable = -1;

    /// <summary>The result of a resource that is not positive, or one that cannot be built (its partial graph is freed).</summary>
    public const int Failed = -2;

    private const int MapCapacity = 80;
    private const int ReclaimLevels = 8;

    /// <summary>The handle being built, while it is (9999 otherwise); the object reclaiming must not drop.</summary>
    // orig: DS:12E0
    public int Root { get; internal set; } = ObjectStore.NoObject;

    /// <summary>
    /// Instantiates the resource under a handle the caller owns. Returns <see cref="Done"/>, <see cref="Unreadable"/> when the
    /// resource has no bytes or builds a creature with no character, or <see cref="Failed"/> when it is not positive or a record or
    /// handle cannot be had (the partial graph is then freed).
    /// </summary>
    /// <param name="handle">the object handle the resource's first record is built under</param>
    /// <param name="resource">the RDFF resource number (a creature's template number, positive)</param>
    /// <param name="priority">how many levels of reclaiming a pool selection may spend; negative: the record says</param>
    // orig: sub_71570 exe 0x68000
    // DIVERGENCE: a handle of 9999 or more and a failed allocation print an error and end the program in the original; here
    // they are fatal errors with its messages. The path direction (byte 17 of a 28-byte record) is the order engine's, reached
    // through its path table
    public int Instantiate(int handle, int resource, int priority)
    {
        handle = (ushort)handle;
        pools.ReclaimBudget = (short)priority;
        var result = Done;
        byte[]? buffer = null;
        if (resource <= 0)
        {
            result = Failed;
        }
        else
        {
            if (handle >= ObjectStore.NoObject)
            {
                throw new ScriptFatalException(OriginalText.Get(OriginalMessage.BadControl));
            }
            buffer = resources.Read(ResourceKind.Records, resource);
            if (buffer is null)
            {
                result = Unreadable;
            }
            else
            {
                Root = handle;
                result = Build(handle, buffer);
            }
        }
        result = Finish(handle, result);
        Root = ObjectStore.NoObject;
        return result;
    }

    /// <summary>Walks the resource's records, building each.</summary>
    private int Build(int handle, byte[] buffer)
    {
        var map = new MapEntry[MapCapacity];
        var count = 0;
        var at = 0;
        while (true)
        {
            var header = Header(buffer, at);
            var source = at + RdffHeader.Size;
            var built = true;
            switch (header.Operation)
            {
                case (byte)RdffOperation.Root:
                    built = BuildRoot(buffer, header, source, handle, map, ref count);
                    break;
                case (byte)RdffOperation.Child:
                    built = BuildChild(buffer, header, source, handle, map, ref count);
                    break;
                case (byte)RdffOperation.Reference:
                    built = BuildReference(buffer, header, source, handle, map, ref count);
                    break;
                case (byte)RdffOperation.Chain:
                    built = BuildChain(buffer, header, source, handle, map, ref count);
                    break;
            }
            if (!built || count >= MapCapacity)
            {
                if (store.Entry(handle).Kind != ObjectKind.None)
                {
                    graphs.Free(handle);
                }
                return Failed;
            }
            at = source + header.PayloadSize;
            if (at >= buffer.Length)
            {
                // DIVERGENCE: the original reads whatever follows the buffer
                throw new ScriptFatalException("An RDFF resource ends without its terminating record.");
            }
            if (buffer[at] == RdffHeader.EndOperation)
            {
                if ((short)handle < PathTable.Slots)
                {
                    paths.SetDirection(handle, PathTable.NoDirection);
                }
                return Done;
            }
        }
    }

    /// <summary>Builds the resource's root record: it takes the caller's handle and its slot request.</summary>
    // orig: sub_71907 exe 0x68397
    private bool BuildRoot(byte[] buffer, RdffHeader header, int source, int handle, MapEntry[] map, ref int count)
    {
        store.SetEntry(handle, (ObjectKind)header.KindByte, store.Entry(handle).Index);
        if (!pools.Copy(Payload(buffer, source), header, handle, handle))
        {
            return false;
        }
        Append(map, ref count, handle);
        return true;
    }

    /// <summary>Builds a child record: a record the parent owns gets a handle of its own, which the parent's property holds.</summary>
    // orig: sub_71947 exe 0x683D7 and the attaching of its caller
    private bool BuildChild(byte[] buffer, RdffHeader header, int source, int root, MapEntry[] map, ref int count)
    {
        var child = AllocateHandle(header);
        if (child == ObjectStore.NoObject || !pools.Copy(Payload(buffer, source), header, child, root))
        {
            return false;
        }
        Append(map, ref count, child);
        store.WriteField(Parent(header, map), header.Property, child);
        return true;
    }

    /// <summary>Builds a reference record: a record the object only refers to; a character record is copied, anything else is named by its index.</summary>
    // orig: sub_71986 exe 0x68416
    private bool BuildReference(byte[] buffer, RdffHeader header, int source, int root, MapEntry[] map, ref int count)
    {
        store.SetEntry(ObjectStore.ReferenceHandle, (ObjectKind)header.KindByte, store.Entry(ObjectStore.ReferenceHandle).Index);
        if (header.Kind == (ushort)ObjectKind.Character)
        {
            if (!pools.Copy(Payload(buffer, source), header, ObjectStore.ReferenceHandle, root))
            {
                return false;
            }
        }
        else
        {
            store.SetIndex(ObjectStore.ReferenceHandle, header.Index);
        }
        Append(map, ref count, ObjectStore.ReferenceHandle);
        store.WriteField(Parent(header, map), header.Property, header.Index);
        return true;
    }

    /// <summary>Builds a chained record: an item put at the head of its parent's chain of items.</summary>
    // orig: sub_719F4 exe 0x68484
    private bool BuildChain(byte[] buffer, RdffHeader header, int source, int root, MapEntry[] map, ref int count)
    {
        store.SetEntry(ObjectStore.ReferenceHandle, (ObjectKind)header.KindByte, store.Entry(ObjectStore.ReferenceHandle).Index);
        if (!pools.Copy(Payload(buffer, source), header, ObjectStore.ReferenceHandle, root))
        {
            return false;
        }
        Append(map, ref count, ObjectStore.ReferenceHandle);
        var parent = store.Entry(Parent(header, map)).Index;
        var old = pools.ItemNext(parent);
        pools.SetItemNext(parent, header.Index);
        pools.SetItemNext(header.Index, old);
        return true;
    }

    /// <summary>A handle of the reserved range for a record of the header's kind and index, reclaiming objects when none is free.</summary>
    // orig: sub_71A56 exe 0x684E6: eight attempts, each failure followed by dropping objects of a class up to its number
    private int AllocateHandle(RdffHeader header)
    {
        var handle = ObjectStore.NoObject;
        for (var level = 0; level < ReclaimLevels && handle == ObjectStore.NoObject; level++)
        {
            handle = freeLists.Allocate(header.Kind, header.Index);
            if (handle == ObjectStore.NoObject)
            {
                reclaimer.DropObjects(level, 0);
            }
        }
        return handle;
    }

    /// <summary>The handle of the entry a header hangs from; the reference handle is made to name that entry's record again.</summary>
    // orig: sub_71F3C exe 0x689CC
    private int Parent(RdffHeader header, MapEntry[] map)
    {
        var entry = map[header.Parent];
        if (entry.Handle == ObjectStore.ReferenceHandle)
        {
            store.SetEntry(entry.Handle, (ObjectKind)entry.Kind, entry.Index);
        }
        return entry.Handle;
    }

    /// <summary>Notes a built record in the map: its handle and what the catalog says it names.</summary>
    // orig: sub_71F00 exe 0x68990 matched
    private void Append(MapEntry[] map, ref int count, int handle)
    {
        var (kind, index) = store.Entry(handle);
        map[count++] = new MapEntry(handle, (ushort)kind, index);
    }

    /// <summary>
    /// What follows the records: a creature must have a character (else it fails and its graph is freed), its hit points start
    /// from the character's (a party member's are kept), and a graph that built gets its items' slots.
    /// </summary>
    private int Finish(int handle, int result)
    {
        // DIVERGENCE: a handle beyond the catalog is read from memory past it by the original; here it names no creature
        if (handle < store.Count && store.Entry(handle).Kind == ObjectKind.Combatant)
        {
            var slot = store.Entry(handle).Index;
            if (pools.CharacterOf(slot) is not { } character)
            {
                result = Unreadable;
                graphs.Free(handle);
            }
            else if ((short)handle >= PartyRoster.FirstNonPartyHandle)
            {
                pools.StartHitPoints(slot, character);
            }
        }
        if (result == Done && handle < ObjectStore.NoObject)
        {
            itemSlots.Repair(handle);
        }
        return result;
    }

    private static RdffHeader Header(byte[] buffer, int at) => at + RdffHeader.Size <= buffer.Length
        ? new RdffHeader(buffer.AsSpan(at, RdffHeader.Size))
        : throw new ScriptFatalException("An RDFF resource ends inside a record header.");

    private static ReadOnlySpan<byte> Payload(byte[] buffer, int at) => buffer.AsSpan(Math.Min(at, buffer.Length));

    private readonly record struct MapEntry(int Handle, ushort Kind, int Index);
}
