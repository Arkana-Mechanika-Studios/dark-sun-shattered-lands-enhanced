using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The trigger table: 13-byte nodes in one pool, linked into ten event lists (next index at +11, -1 ends a list) and a
/// free list. A node is entry (+0), chunk (+2), a key or X (+4), a second key or Y (+6; one-key nodes keep their
/// persistence byte here), box width or two-key persistence (+8), box height (+9) and spatial priority (+10).
/// Firing a trigger neither unlinks nor rearms it.
/// </summary>
// orig: the node pool DS:42CC, free head 3781:032D, list heads 377E:0005..0017; trigger_record_alloc exe 0xCFFF,
// trigger_list_link exe 0xCFAB, trigger_insert exe 0xCD25, trigger_insert_twokey exe 0xCC71, the tile insert
// exe 0xCDD5 and box insert exe 0xCEC0 (the maintainers' notes (not published), the maintainers' notes (not published)); tests: TriggerTableTests
// orig: sub_13D8C exe 0x918C (mapped by the gap audit: this reproduces it)
// orig: sub_14189 exe 0x9589 (mapped by the gap audit: this reproduces it)
public sealed class TriggerTable
{
    public const int NodeSize = 13;
    public const int End = -1;
    private const int NextOffset = 11;

    private readonly byte[] _pool;
    private readonly Dictionary<TriggerList, short> _heads = Enum.GetValues<TriggerList>().ToDictionary(l => l, _ => (short)End);

    /// <summary>An empty table: every node on the free list, in order.</summary>
    public TriggerTable(int capacity)
    {
        _pool = new byte[capacity * NodeSize];
        for (var node = 0; node < capacity; node++)
        {
            SetNext(node, node + 1 < capacity ? node + 1 : End);
        }
        FreeHead = capacity > 0 ? 0 : End;
    }

    /// <summary>A table as stored: the pool, the free head and the list heads.</summary>
    public TriggerTable(byte[] pool, int freeHead, IReadOnlyDictionary<TriggerList, short> heads)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(heads);
        _pool = pool;
        FreeHead = freeHead;
        foreach (var (list, head) in heads)
        {
            _heads[list] = head;
        }
    }

    /// <summary>Puts a stored table over this one, in place: the pool, the free head and the list heads.</summary>
    public void Load(TriggerTable other)
    {
        ArgumentNullException.ThrowIfNull(other);
        other._pool.AsSpan().CopyTo(_pool);
        FreeHead = other.FreeHead;
        foreach (var list in Enum.GetValues<TriggerList>())
        {
            _heads[list] = other._heads[list];
        }
    }

    public ReadOnlySpan<byte> Pool => _pool;

    public int FreeHead { get; private set; }

    public short Head(TriggerList list) => _heads[list];

    /// <summary>A node's bytes.</summary>
    public ReadOnlySpan<byte> Node(int node) => Span(node);

    /// <summary>Sets the script a node runs, as the load's reference decoding does.</summary>
    public void SetScript(int node, short chunk, short entry)
    {
        BinaryPrimitives.WriteInt16LittleEndian(Span(node), entry);
        BinaryPrimitives.WriteInt16LittleEndian(Span(node)[2..], chunk);
    }

    public int Next(int node) => BinaryPrimitives.ReadInt16LittleEndian(Span(node)[NextOffset..]);

    /// <summary>The script a node runs: (chunk, entry).</summary>
    public (short Chunk, ushort Entry) Script(int node) =>
        (BinaryPrimitives.ReadInt16LittleEndian(Span(node)[2..]), BinaryPrimitives.ReadUInt16LittleEndian(Span(node)));

    /// <summary>
    /// Registers a one-key trigger: the list stays in ascending key order (signed); a trigger with the key already
    /// listed replaces the first seven bytes of that node, otherwise a new node is linked in.
    /// </summary>
    /// <param name="list">the list</param>
    /// <param name="trigger">the trigger</param>
    /// <param name="fixedMode">the Fixed mode (<see cref="GameplayMode.Fixed"/>): with the pool full the trigger is dropped</param>
    // orig: trigger_insert exe 0xCD25
    public void Insert(TriggerList list, TriggerRegistration trigger, bool fixedMode = false)
    {
        var at = Cell.Of(list);
        while (Get(at) != End && Key(Get(at)) < trigger.Key)
        {
            at = Cell.NextOf(Get(at));
        }
        // BUG: with the pool full nothing is linked, and the packet overwrites the node the walk stopped at (kept)
        if (Get(at) == End || Key(Get(at)) != trigger.Key)
        {
            // FIX(trigger_insert-pool-full): with the pool full the trigger is not registered and no other node is overwritten
            if (fixedMode && FreeHead == End)
            {
                return;
            }
            Link(at);
        }
        // the packet of vm_build_trigger exe 0xC94A: entry, chunk, key, persistence at +6
        Write(at, Packet(trigger, persistenceAt: 6)[..7]);
    }

    /// <summary>Registers a use-with trigger: it goes before the first node with both keys not smaller (signed),
    /// always as a new node.</summary>
    // orig: trigger_insert_twokey exe 0xCC71
    // C: the walk continues while either key is smaller, not in lexicographic order
    public void InsertTwoKey(TriggerList list, TriggerRegistration trigger)
    {
        var at = Cell.Of(list);
        while (Get(at) != End && (Key(Get(at)) < trigger.Key || SecondKey(Get(at)) < trigger.SecondKey))
        {
            at = Cell.NextOf(Get(at));
        }
        Link(at);
        // the packet of exe 0xC9B5: entry, chunk, both keys, persistence at +8
        Write(at, Packet(trigger, persistenceAt: 8)[..9]);
    }

    /// <summary>Registers a tile trigger (unsigned X/Y order); the same tile replaces nine bytes of its node.</summary>
    // orig: the tile insert exe 0xCDD5
    // C: nine bytes are written; the priority byte the tile matcher reads (+10) is left as the node had it
    public void InsertTile(TriggerList list, TriggerRegistration trigger)
    {
        // the packet of exe 0xC89A: entry, chunk, X, Y, and the priority parameter at +8
        var packet = Packet(trigger, persistenceAt: null);
        packet[8] = trigger.Priority;
        InsertSpatial(list, trigger, packet[..9]);
    }

    /// <summary>Registers a box trigger (unsigned X/Y order); the same corner replaces eleven bytes of its node.</summary>
    // orig: the box insert exe 0xCEC0
    public void InsertBox(TriggerList list, TriggerRegistration trigger)
    {
        // the packet of exe 0xC8EB: entry, chunk, X, Y, width, height, priority
        var packet = Packet(trigger, persistenceAt: null);
        (packet[8], packet[9], packet[10]) = (trigger.Width, trigger.Height, trigger.Priority);
        InsertSpatial(list, trigger, packet);
    }

    /// <summary>Takes every node out of a list and gives it back to the free list, first node first.</summary>
    // orig: the loop of region_run_master exe 0x8DD0 over lists 5, 7, 9 and B: trigger_list_remove_head sub_14216 (exe 0x9616) while the head is not -1
    public void Empty(TriggerList list)
    {
        while (Head(list) != End)
        {
            RemoveAfter(Cell.Of(list));
        }
    }

    /// <summary>
    /// Takes the nodes whose persistence byte (+6, a one-key list) is 0 out of a list and keeps the others in order; the freed nodes
    /// go to the front of the free list in the order they were met.
    /// </summary>
    // orig: sub_13ACB exe 0x8ECB (trigger_flush_nonpersistent), called by region_run_master exe 0x8DD0 for lists D, 11, 13, 15 and F
    public void FlushNonPersistent(TriggerList list) => Flush(list, persistenceAt: 6);

    /// <summary>The same for the use-with list, whose persistence byte is +8.</summary>
    // orig: sub_13B36 exe 0x8F36 (region_run_master's call at 039D:0166 for list 17)
    public void FlushNonPersistentTwoKey(TriggerList list) => Flush(list, persistenceAt: 8);

    private void Flush(TriggerList list, int persistenceAt)
    {
        var at = Cell.Of(list);
        while (Get(at) != End)
        {
            if (Span(Get(at))[persistenceAt] == 0)
            {
                RemoveAfter(at);
            }
            else
            {
                at = Cell.NextOf(Get(at));
            }
        }
    }

    // orig: trigger_list_remove_head sub_14216 exe 0x9616: the cell takes its node's next, the node becomes the free head
    private void RemoveAfter(Cell at)
    {
        var node = Get(at);
        Set(at, Next(node));
        SetNext(node, FreeHead);
        FreeHead = node;
    }

    /// <summary>The first node of a list waiting for an object id, or -1.</summary>
    // orig: the single-object matcher exe 0x9520/0x9589
    public int MatchKey(TriggerList list, short id) => MatchKeyFrom(Head(list), id);

    /// <summary>The first node from a given node on that waits for the object id, or -1 (the matcher is handed the list's head).</summary>
    // orig: sub_14189 exe 0x9589 takes the head node index as its argument and compares the id at 377B:0005 with the key at +4
    public int MatchKeyFrom(int head, short id)
    {
        for (int node = head; node != End; node = Next(node))
        {
            if (Key(node) == id)
            {
                return node;
            }
        }
        return End;
    }

    /// <summary>The first use-with node for the two ids, in either order, or -1.</summary>
    // orig: the use-with matcher exe 0x918C
    public int MatchPair(TriggerList list, short first, short second) => MatchPairFrom(Head(list), first, second);

    /// <summary>The first use-with node from a given node on for the two ids, in either order, or -1 (the matcher is handed the list's head).</summary>
    // orig: sub_13D8C exe 0x918C takes the head node index as its argument
    public int MatchPairFrom(int head, short first, short second)
    {
        for (int node = head; node != End; node = Next(node))
        {
            if ((Key(node) == first && SecondKey(node) == second) || (Key(node) == second && SecondKey(node) == first))
            {
                return node;
            }
        }
        return End;
    }

    /// <summary>The first tile node at the tile whose priority byte (+10) is at least the event's, or -1.</summary>
    // orig: the tile matcher exe 0x9247/0x92B9
    // orig: sub_13EB9 exe 0x92B9 (mapped by the gap audit: this reproduces it)
    public int MatchTile(TriggerList list, short x, short y, short priority) => MatchTileFrom(Head(list), x, y, priority);

    /// <summary>The first tile node from a given node on (the matcher is handed the list's head), or -1.</summary>
    // orig: sub_13EB9 exe 0x92B9 takes the head node index as its argument
    public int MatchTileFrom(int head, short x, short y, short priority)
    {
        for (int node = head; node != End; node = Next(node))
        {
            if (Key(node) == x && SecondKey(node) == y && Span(node)[10] >= priority)
            {
                return node;
            }
        }
        return End;
    }

    /// <summary>The first box node containing the tile (inclusive, signed bounds) with enough priority, or -1.</summary>
    // orig: the box matcher exe 0x938E/0x9400
    // orig: sub_14000 exe 0x9400 (mapped by the gap audit: this reproduces it)
    public int MatchBox(TriggerList list, short x, short y, short priority) => MatchBoxFrom(Head(list), x, y, priority);

    /// <summary>The first box node from a given node on (the matcher is handed the list's head), or -1.</summary>
    // orig: sub_14000 exe 0x9400 takes the head node index as its argument
    public int MatchBoxFrom(int head, short x, short y, short priority)
    {
        for (int node = head; node != End; node = Next(node))
        {
            var n = Span(node);
            var (left, top) = (Key(node), SecondKey(node));
            if (left <= x && x <= (short)(left + n[8] - 1) && top <= y && y <= (short)(top + n[9] - 1) && n[10] >= priority)
            {
                return node;
            }
        }
        return End;
    }

    private void InsertSpatial(TriggerList list, TriggerRegistration trigger, byte[] packet)
    {
        var (x, y) = ((ushort)trigger.Key, (ushort)trigger.SecondKey);
        var at = Cell.Of(list);
        while (Get(at) != End && ((ushort)Key(Get(at)) < x || (ushort)SecondKey(Get(at)) < y))
        {
            at = Cell.NextOf(Get(at));
        }
        if (Get(at) == End || (ushort)Key(Get(at)) != x || (ushort)SecondKey(Get(at)) != y)
        {
            Link(at);
        }
        Write(at, packet);
    }

    /// <summary>A registration's packet: entry, chunk, key, second key (or the persistence byte), and the rest zero.</summary>
    private static byte[] Packet(TriggerRegistration trigger, int? persistenceAt)
    {
        var packet = new byte[11];
        BinaryPrimitives.WriteUInt16LittleEndian(packet, trigger.Entry);
        BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(2), trigger.Chunk);
        BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(4), trigger.Key);
        if (persistenceAt != 6)
        {
            BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(6), trigger.SecondKey);
        }
        if (persistenceAt is { } at)
        {
            packet[at] = trigger.Persistent ? (byte)1 : (byte)0;
        }
        return packet;
    }

    /// <summary>Takes a node from the free list (-1 when there is none); its next becomes -1.</summary>
    // orig: trigger_record_alloc exe 0xCFFF matched
    private int Allocate()
    {
        if (FreeHead == End)
        {
            return End;
        }
        var node = FreeHead;
        FreeHead = Next(node);
        SetNext(node, End);
        return node;
    }

    /// <summary>Puts a new node where the cell points; when the pool is full the cell keeps its node (or becomes -1).</summary>
    // orig: trigger_list_link exe 0xCFAB
    private void Link(Cell at)
    {
        if (Get(at) == End)
        {
            Set(at, Allocate());
            return;
        }
        var old = Get(at);
        var node = Allocate();
        if (node != End)
        {
            SetNext(node, old);
            Set(at, node);
        }
    }

    /// <summary>Writes a packet over the start of the node the cell points to (nothing when it points nowhere).</summary>
    private void Write(Cell at, ReadOnlySpan<byte> packet)
    {
        if (Get(at) != End)
        {
            packet.CopyTo(Span(Get(at)));
        }
    }

    private short Key(int node) => BinaryPrimitives.ReadInt16LittleEndian(Span(node)[4..]);

    private short SecondKey(int node) => BinaryPrimitives.ReadInt16LittleEndian(Span(node)[6..]);

    private void SetNext(int node, int next) => BinaryPrimitives.WriteInt16LittleEndian(Span(node)[NextOffset..], (short)next);

    // DIVERGENCE: the original follows any index into memory; an index outside the pool is a fatal error here
    private Span<byte> Span(int node) => (uint)node < _pool.Length / NodeSize ? _pool.AsSpan(node * NodeSize, NodeSize)
        : throw new Scripting.ScriptFatalException($"Trigger node {node} lies outside the pool.");

    private int Get(Cell at) => at.List is { } list ? _heads[list] : Next(at.Node);

    private void Set(Cell at, int value)
    {
        if (at.List is { } list)
        {
            _heads[list] = (short)value;
        }
        else
        {
            SetNext(at.Node, value);
        }
    }

    /// <summary>A link cell: a list head, or a node's next field (the original passes far pointers to either).</summary>
    private readonly record struct Cell(TriggerList? List, int Node)
    {
        public static Cell Of(TriggerList list) => new(list, End);

        public static Cell NextOf(int node) => new(null, node);
    }
}
