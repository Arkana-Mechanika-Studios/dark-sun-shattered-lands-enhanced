using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.Objects;

/// <summary>
/// The game's objects as scripts see them: a catalog of handles, each naming a record of one kind ({kind, index}),
/// and the five record pools. Fields are read and written through the object layout. Handle 9999 is "no object".
/// </summary>
// orig: object_read_field exe 0xD669, object_write_field exe 0xD78A, object_read_path exe 0xD8F8,
// object_write_path exe 0xD94A, object_lookup_id exe 0x1FAC3, object_name exe 0x1FB37 matched
// (the unpublished byte-exact C reconstruction/, the maintainers' notes (not published)); tests: ObjectStoreTests
// orig: sub_18628 exe 0xDA28 and sub_2AA43 exe 0x1FE43 (further object functions this class reproduces)
public sealed class ObjectStore : IScriptObjects
{
    /// <summary>The handle (and record index) that means "no object": 9999, 0x270F.</summary>
    public const int NoObject = 9999;

    /// <summary>The handles of the actors, 0 to 319: the actor table's records, the catalog entries the scripts and the world scan; 320 and above are the reserved handles.</summary>
    public const int ActorHandles = 320;

    /// <summary>The field number of an object's external id (a template number, negative for a party character).</summary>
    public const int ExternalIdField = 72;

    /// <summary>The field numbers of a character's three item lists: the ready items, the weapons and the pack.</summary>
    public const int ReadyLink = 77;
    public const int WeaponLink = 78;
    public const int PackLink = 79;

    /// <summary>The field number of an item's quantity.</summary>
    public const int ItemQuantityField = 82;

    /// <summary>The field type of the link from an item to the next one of its list.</summary>
    public const byte NextItemType = 0x16;

    /// <summary>The catalog entries a negative id is looked for in.</summary>
    public const int SearchedHandles = ActorHandles;

    /// <summary>The handle a reference field's read is placed in.</summary>
    // orig: DS:5378, set to 0x208 when a game starts (exe 0x6A3B0's overlay, sub_742A5)
    public const int ReferenceHandle = 0x208;

    private const int CatalogEntrySize = 3;
    private const int AddressKindShift = 24;
    private const int AddressPositionMask = (1 << AddressKindShift) - 1;
    private const int CombatNameOffset = 40;
    private const int CombatNameLength = 16;

    private readonly byte[] _catalog;
    private readonly byte[]?[] _pools;

    /// <param name="catalog">the handle table: three bytes per handle, the kind and the little-endian index</param>
    /// <param name="pools">the record pools of kinds 1 to 5, in order</param>
    public ObjectStore(ObjectLayout layout, byte[] catalog, IReadOnlyList<byte[]?> pools)
    {
        Layout = layout ?? throw new ArgumentNullException(nameof(layout));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        ArgumentNullException.ThrowIfNull(pools);
        _pools = [.. pools];
        if (_pools.Length != ObjectLayout.Kinds)
        {
            throw new ArgumentException("An object store has five pools.", nameof(pools));
        }
    }

    /// <summary>The field layout the store reads and writes records through.</summary>
    public ObjectLayout Layout { get; }

    /// <summary>Who is in the party: the four members' records, and a guest.</summary>
    public PartyRoster Party { get; } = new();

    /// <summary>Set when a graph walk's 32-entry stack was full and an entry was overwritten (it is never cleared here).</summary>
    // orig: DS:01D9, set by exe 0xDC96
    public bool TraversalOverflowed { get; internal set; }

    /// <summary>The number of handles.</summary>
    public int Count => _catalog.Length / 3;

    /// <summary>The record pool of a kind (null when not loaded).</summary>
    public byte[]? Pool(ObjectKind kind) => _pools[(int)kind - 1];

    /// <summary>The catalog bytes.</summary>
    public ReadOnlySpan<byte> Catalog => _catalog;

    /// <summary>
    /// Puts a bank's catalog and record pools over the store's in place (blocks 3, 7, 5 and 6): a pool the store does not hold is
    /// taken whole; one it holds takes the bank's bytes as far as they go.
    /// </summary>
    // orig: save_restore_bank exe 0x68DDE reads the SAVE blocks into the catalog 3972:0C36 and the pool buffers in place
    public void Load(ReadOnlySpan<byte> catalog, IReadOnlyDictionary<ObjectKind, byte[]> pools)
    {
        ArgumentNullException.ThrowIfNull(pools);
        catalog[..Math.Min(catalog.Length, _catalog.Length)].CopyTo(_catalog);
        foreach (var (kind, bytes) in pools)
        {
            if (_pools[(int)kind - 1] is { } pool)
            {
                bytes.AsSpan(0, Math.Min(bytes.Length, pool.Length)).CopyTo(pool);
            }
            else
            {
                _pools[(int)kind - 1] = (byte[])bytes.Clone();
            }
        }
    }

    /// <summary>Called with the kind, record and byte offset of every record access; lets a replay refuse accesses to records it does not hold.</summary>
    internal Action<ObjectKind, int, int>? AccessObserver { get; set; }

    /// <summary>The first free item record: free records chain through their next-item field and a record whose id is 0 is free.</summary>
    // orig: DS:4D76
    // C: it is save block 13 (SavedWorld, RegionBanks, SavedBanks); 9999 (none) at start
    public int FreeItemRecord { get; set; } = NoObject;

    /// <summary>The last access's result: 0 ok, -1 the kind has no such field, -2 no such object.</summary>
    // orig: DS:42D0
    public int LastError { get; internal set; }

    /// <summary>The field last read or written successfully (it is not cleared by a failure).</summary>
    // orig: DS:42C8 (the field's far address)
    public (ObjectKind Kind, int Index, int Offset)? LastField { get; internal set; }

    /// <inheritdoc/>
    public bool FieldAddressSet => LastField is not null;

    /// <summary>The type code of the field last looked up on an existing object, even one the kind lacks.</summary>
    // orig: 377C:0005
    public byte LastType { get; internal set; }

    /// <summary>The kind and record index a handle names in the catalog (kind None when the handle is unused).</summary>
    public (ObjectKind Kind, int Index) Entry(int handle) =>
        ((ObjectKind)_catalog[Handle(handle) * CatalogEntrySize], BinaryPrimitives.ReadInt16LittleEndian(_catalog.AsSpan(Handle(handle) * CatalogEntrySize + 1)));

    /// <summary>Writes a catalog entry. A free handle's index word holds the next free handle, so the index is any word.</summary>
    // orig: the catalog cells 3972:0C36 + handle * 3 written by the free-list routines exe 0x1FC7E and exe 0x1FD01
    public void SetEntry(int handle, ObjectKind kind, int index)
    {
        _catalog[Handle(handle) * CatalogEntrySize] = (byte)kind;
        BinaryPrimitives.WriteInt16LittleEndian(_catalog.AsSpan(handle * CatalogEntrySize + 1), (short)index);
    }

    /// <summary>Clears the whole catalog: every handle has no kind and an index of 0.</summary>
    // orig: the memset of 0x624 bytes at 3972:0C36 of the start-up reset sub_742A5 exe 0x6AF15
    public void ClearCatalog() => Array.Clear(_catalog);

    /// <summary>Clears an entry's kind byte and leaves its index word.</summary>
    // orig: the kind store of sub_2A901 exe 0x1FD01
    public void ClearKind(int handle) => _catalog[Handle(handle) * CatalogEntrySize] = (byte)ObjectKind.None;

    /// <summary>Sets an entry's index word and leaves its kind.</summary>
    // orig: the link stores of sub_2A87E exe 0x1FC7E and sub_2A901 exe 0x1FD01
    public void SetIndex(int handle, int index) =>
        BinaryPrimitives.WriteInt16LittleEndian(_catalog.AsSpan(Handle(handle) * CatalogEntrySize + 1), (short)index);

    /// <summary>Copies an entry (kind and index) over another.</summary>
    // orig: the 3-byte far memcpy of actor_resolve_order_slot exe 0x21BDE
    public void CopyEntry(int from, int to) => _catalog.AsSpan(Handle(from) * CatalogEntrySize, CatalogEntrySize).CopyTo(_catalog.AsSpan(Handle(to) * CatalogEntrySize, CatalogEntrySize));

    /// <summary>The handle of an object id: a nonnegative id is a handle already; a negative one is looked up.</summary>
    // orig: object_lookup_id exe 0x1FAC3
    public int Find(int id)
    {
        var cursor = 0;
        return Next(ref cursor, id);
    }

    /// <summary>
    /// The next object a selector names: a nonnegative selector is that handle, once; a negative one is an external
    /// id (field 72), matched over the occupied handles 0..319 from the cursor on. The cursor moves past the match,
    /// or to 320 when the selection is exhausted. Returns 9999 for no (more) objects.
    /// </summary>
    // orig: selector_next exe 0x1FDC2 matched
    public int Next(ref int cursor, int selector)
    {
        selector = (short)selector;
        if (selector >= 0)
        {
            cursor = SearchedHandles;
            return selector;
        }
        for (var handle = cursor; handle < SearchedHandles; handle++)
        {
            if (Entry(handle).Kind != ObjectKind.None && (short)ReadField(handle, ExternalIdField) == selector)
            {
                cursor = handle + 1;
                return handle;
            }
        }
        cursor = SearchedHandles;
        return NoObject;
    }

    /// <summary>
    /// The first object at or after a handle whose external id (field 72) is the given one, or 9999. A start of 9999 or more
    /// (as an unsigned word) begins at handle 0.
    /// </summary>
    // orig: sub_2A3ED exe 0x1F7ED matched (no cursor, unlike selector_next exe 0x1FDC2)
    public int NextWithExternalId(int start, int id)
    {
        for (var handle = (ushort)start < NoObject ? (ushort)start : 0; handle < SearchedHandles; handle++)
        {
            if (Entry(handle).Kind != ObjectKind.None && ReadField(handle, ExternalIdField) == (short)id)
            {
                return handle;
            }
        }
        return NoObject;
    }

    /// <summary>A field path read: each field's value is the next handle; stops at the first error.</summary>
    public int Read(int obj, ReadOnlySpan<byte> fields)
    {
        if (fields.Length == 0)
        {
            throw new ScriptUnsupportedException("An empty object field path reads past its fields in the original.");
        }
        return ReadPath(obj, fields, fields.Length);
    }

    /// <summary>Reads count fields of a path (at least one: the original's loop is a do/while).</summary>
    // orig: object_read_path exe 0xD8F8
    public int ReadPath(int obj, ReadOnlySpan<byte> fields, int count)
    {
        var value = obj;
        var i = 0;
        do
        {
            value = ReadField((short)value, fields[i++]);
        }
        while (LastError == 0 && i < count);
        return value;
    }

    /// <summary>
    /// The original's path write: reads all but the last field (at least one, so a one-field path reads that field
    /// first), then writes the last field through the object reached, unless a read failed or it is no object.
    /// </summary>
    // orig: object_write_path exe 0xD94A
    public void WritePath(int obj, ReadOnlySpan<byte> fields, int value)
    {
        var target = ReadPath(obj, fields, fields.Length - 1);
        if (LastError == 0 && target != NoObject)
        {
            WriteField((short)target, fields[^1], value);
        }
    }

    /// <summary>
    /// A field path write: one field is written directly; a longer path reads all but the last field, then writes
    /// the last one through the object reached, unless that is no object or a read failed.
    /// </summary>
    // orig: the VM's complex store exe 0xC750 (one field: object_write_field exe 0xD78A; a path:
    // object_write_path exe 0xD94A)
    public void Write(int obj, ReadOnlySpan<byte> fields, int value)
    {
        switch (fields.Length)
        {
            case 0:
                throw new ScriptUnsupportedException("An empty object field path writes past its fields in the original.");
            case 1:
                WriteField(obj, fields[0], value);
                return;
            default:
                WritePath(obj, fields, value);
                return;
        }
    }

    /// <summary>One field: a signed byte, word or long; a reference becomes the reference handle, naming the record.</summary>
    // orig: object_read_field exe 0xD669, the reference conversion exe 0xDA28
    public int ReadField(int obj, int field)
    {
        if (Locate(obj, field) is not var (pool, start, type))
        {
            return 0;
        }
        if (type >= ObjectLayout.Inline)
        {
            // orig: an inline field reads as its far address
            LastError = 0;
            return InlineAddress(Entry(obj).Kind, start);
        }
        var value = ReadValue(pool.AsSpan(start), type);
        if (ObjectLayout.IsReference(type))
        {
            SetEntry(ReferenceHandle, (ObjectKind)type, (short)value);
            value = ReferenceHandle;
        }
        LastError = 0;
        return value;
    }

    /// <summary>
    /// The number a read of an inline field returns in place of its far address: the record kind and the field's byte position
    /// in that kind's pool.
    /// </summary>
    // orig: the original returns DX:AX, the field's real address. The number is never 0 (a result of 0 still means "nothing read")
    // and names one pool position, so two are equal exactly when the pointers are; the installed scripts never add to, order or
    // print it and test it only with Equal and NotEqual (GPL 26:239), so they see the original's results
    // (docs/verification/inline-address-scan.json, made by the recorder (not published) --complex)
    public static int InlineAddress(ObjectKind kind, int position) => ((int)kind << AddressKindShift) | position;

    /// <summary>The text at an inline field address, up to the first zero byte (or the end of the pool).</summary>
    // orig: the string operand reads the characters at the far address the field read returned; the text may run past the
    // field's own length when it has no terminator
    public byte[] InlineText(int address)
    {
        var kind = (ObjectKind)(address >> AddressKindShift);
        var pool = kind is >= ObjectKind.Item and <= ObjectKind.ItemTemplate ? Pool(kind) : null;
        var start = address & AddressPositionMask;
        if (pool is null || start >= pool.Length)
        {
            throw new ScriptFatalException($"Inline text address 0x{address:X} lies outside its pool.");
        }
        var text = pool.AsSpan(start);
        var end = text.IndexOf((byte)0);
        return (end < 0 ? text : text[..end]).ToArray();
    }

    /// <summary>The bytes of an inline field from its address to the end of its pool.</summary>
    // orig: the far address object_read_field exe 0xD669 returns; a copy through it runs on into the records that follow
    public Memory<byte> InlineMemory(int address)
    {
        var kind = (ObjectKind)(address >> AddressKindShift);
        var pool = kind is >= ObjectKind.Item and <= ObjectKind.ItemTemplate ? Pool(kind) : null;
        var start = address & AddressPositionMask;
        return pool is null || start >= pool.Length
            ? throw new ScriptFatalException($"Inline field address 0x{address:X} lies outside its pool.")
            : pool.AsMemory(start);
    }

    /// <summary>The word at a byte offset of an object's record, whatever field lives there (a link in a record range).</summary>
    // orig: object_read_word_at exe 0xD86B matched, also sub_1846B (a missing object sets the error and reads 0; a read never clears it)
    // DIVERGENCE: the original reads anywhere after the record's start; here the word must lie inside the pool
    public int ReadWordAt(int obj, int offset)
    {
        if (obj == NoObject || obj < 0 || Entry(obj).Kind == ObjectKind.None)
        {
            LastError = -2;
            return 0;
        }
        var (kind, index) = Entry(obj);
        var pool = Pool(kind) ?? throw new ScriptUnsupportedException($"The {kind} pool is not loaded.");
        var start = index * Layout.Stride(kind) + offset;
        if (index < 0 || offset < 0 || start + 2 > pool.Length)
        {
            throw new ScriptFatalException($"Object {obj} ({kind} {index}) offset {offset} lies outside its pool.");
        }
        AccessObserver?.Invoke(kind, index, offset);
        LastField = (kind, index, offset);
        return BinaryPrimitives.ReadInt16LittleEndian(pool.AsSpan(start));
    }

    /// <summary>
    /// A field of a record read straight from the pool, as code that indexes a pool directly does: no handle, no error latch,
    /// no reference conversion.
    /// </summary>
    // DIVERGENCE: the original reads anywhere after the pool's start; here a record or field outside the pool is a fatal error
    public int RecordValue(ObjectKind kind, int index, int field)
    {
        var at = RecordAt(kind, index, field, out var type);
        return ReadValue(Pool(kind)!.AsSpan(at), type);
    }

    // the signed value of a field's type width at the start of the span: a word, a long or a signed byte
    private static int ReadValue(ReadOnlySpan<byte> at, byte type) => ObjectLayout.Width(type) switch
    {
        2 => BinaryPrimitives.ReadInt16LittleEndian(at),
        4 => BinaryPrimitives.ReadInt32LittleEndian(at),
        _ => (sbyte)at[0],
    };

    // writes the low bytes of a value at the start of the span, as many as the field's type width
    private static void WriteValue(Span<byte> at, byte type, int value)
    {
        switch (ObjectLayout.Width(type))
        {
            case 2:
                BinaryPrimitives.WriteInt16LittleEndian(at, (short)value);
                break;
            case 4:
                BinaryPrimitives.WriteInt32LittleEndian(at, value);
                break;
            default:
                at[0] = (byte)value;
                break;
        }
    }

    /// <summary>A field of a record written straight into the pool (the low bytes of the value).</summary>
    public void SetRecordValue(ObjectKind kind, int index, int field, int value)
    {
        var at = RecordAt(kind, index, field, out var type);
        WriteValue(Pool(kind)!.AsSpan(at), type, value);
    }

    private int RecordAt(ObjectKind kind, int index, int field, out byte type)
    {
        type = Layout.Type(field);
        var offset = Layout.Offset(kind, field);
        var pool = Pool(kind) ?? throw new ScriptUnsupportedException($"The {kind} pool is not loaded.");
        var at = index * Layout.Stride(kind) + offset;
        return offset >= 0 && index >= 0 && at + ObjectLayout.Width(type) <= pool.Length ? at
            : throw new ScriptFatalException($"Record {index} of {kind} has no field {field} inside its pool.");
    }

    /// <summary>The type code of a field (which decides whether a Search test carries a value).</summary>
    // orig: the type table DS:537A
    public byte FieldType(int field) => field is >= 0 and < ObjectLayout.FieldCount ? Layout.Type(field)
        : throw new ScriptUnsupportedException($"Object field {field} has no type in the table.");

    /// <summary>The Search opcode's search over objects.</summary>
    // orig: object_collect_values exe 0xD9A4 and its callers, driven by vm_search_fields exe 0xA0C8
    public int Search(ObjectSearchQuery query) => new ObjectSearch(this).Run(query);

    /// <summary>One field written with the low bytes of the value (a reference field takes its low word as is).</summary>
    // orig: object_write_field exe 0xD78A
    public void WriteField(int obj, int field, int value)
    {
        if (Locate(obj, field) is not var (pool, start, type))
        {
            return;
        }
        if (type >= ObjectLayout.Inline)
        {
            // orig: memcpy(p, (far pointer) value, type - 0x80); the value is the far address of the source bytes
            // orig: a far address here is a number InlineAddress made from a field read; any other value would point at memory this
            // model does not hold (the string buffer, the stack) and stops the script. No installed script writes an inline field: no
            // LoadCell destination or SetRecordField path ends in one (docs/verification/inline-address-scan.json), so the
            // stop is unreachable from the game's scripts
            var length = ObjectLayout.Width(type);
            var sourceKind = (ObjectKind)(value >> AddressKindShift);
            if (value <= 0 || sourceKind is < ObjectKind.Item or > ObjectKind.ItemTemplate)
            {
                throw new ScriptUnsupportedException($"Object field {field} is inline text; the value {value} is not the address of another inline field.");
            }
            var source = InlineMemory(value).Span;
            if (length > source.Length)
            {
                throw new ScriptFatalException($"Inline field copy of {length} bytes runs past the source pool.");
            }
            source[..length].CopyTo(pool.AsSpan(start, length));
            LastError = 0;
            return;
        }
        WriteValue(pool.AsSpan(start), type, value);
        LastError = 0;
    }

    /// <summary>A combatant's name: the text at +40 of its combat record, up to its terminator.</summary>
    // orig: object_name exe 0x1FB37 (null unless the handle names a combatant)
    // C: string operand 1 puts the text at 377E:0000 before the name (ScriptMachine.ReadString); this is the name alone
    // DIVERGENCE: the original appends a null name's bytes from address 0; here the name is empty when there is none.
    public byte[] NameString(int obj)
    {
        if ((uint)obj >= (uint)Count || Entry(obj) is not (ObjectKind.Combatant, var index) || Pool(ObjectKind.Combatant) is not { } pool)
        {
            return [];
        }
        var name = pool.AsSpan(index * Layout.Stride(ObjectKind.Combatant) + CombatNameOffset, CombatNameLength);
        var end = name.IndexOf((byte)0);
        return (end < 0 ? name : name[..end]).ToArray();
    }

    /// <summary>The pool and position of a field, or null with the error set.</summary>
    private (byte[] Pool, int Start, byte Type)? Locate(int obj, int field)
    {
        if (obj == NoObject || obj < 0 || Entry(obj).Kind == ObjectKind.None)
        {
            LastError = -2;
            return null;
        }
        var (kind, index) = Entry(obj);
        var type = Layout.Type(field);
        LastType = type;
        var offset = Layout.Offset(kind, field);
        if (offset == ObjectLayout.Unavailable)
        {
            LastError = -1;
            return null;
        }
        var stride = Layout.Stride(kind);
        var pool = Pool(kind) ?? throw new ScriptUnsupportedException($"The {kind} pool is not loaded.");
        // DIVERGENCE: the original reads and writes outside a pool for an index past it; here that is a fatal error
        if (index < 0 || (index + 1) * stride > pool.Length || offset + ObjectLayout.Width(type) > stride)
        {
            throw new ScriptFatalException($"Object {obj} ({kind} {index}) field {field} lies outside its pool.");
        }
        AccessObserver?.Invoke(kind, index, offset);
        LastField = (kind, index, offset);
        return (pool, index * stride + offset, type);
    }

    // checks a handle against the catalog size and returns it
    // The one known reader past the catalog, Give's check of its receiver (GPL 62:5749), tests the handle first (GameWorld.CanHold).
    // DIVERGENCE: the original reads past its catalog for a handle beyond it; here that is a fatal error
    private int Handle(int handle) => (uint)handle < (uint)Count ? handle
        : throw new ScriptFatalException($"Object handle {handle} lies outside the catalog.");
}
