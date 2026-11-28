using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The actor orders: 48 records of 19 bytes (save block 2), one per actor handle below 48, and the doubly linked list of
/// the active ones. A record is the order's target or tile X (+0) and tile Y (+2), its kind (+4), the visibility mode
/// (+6: 0 off, 1 in line of sight, 2 out of it), the script run when the actor has no orders (entry +8, chunk +12), the
/// script run by the visibility check (entry +10, chunk +14), the visibility radius with the update pass's mark in bit 7
/// (+16) and the list links (+17 previous, +18 next; FF unlinked). The first five records belong to the party.
/// </summary>
// orig: the order records 3972:08A6, the active head DS:4D78,
// the six-byte order headers DS:4C4E; order_list_prepend sub_2A793 exe 0x1FB93 and order_list_remove sub_2A7E3
// exe 0x1FBE3 matched; tests: OrderTableTests, ActorReplayTests
public sealed class OrderTable
{
    public const int Slots = 48;
    public const int RecordSize = 19;

    /// <summary>The six-byte order header the order issuer mirrors for each slot.</summary>
    // orig: DS:4C4E + slot * 6 (actor_issue_order exe 0x1F86A); only cleared here, its layout is not traced
    public const int HeaderSize = 6;

    /// <summary>The link byte of a record that is not in the list.</summary>
    public const byte Unlinked = 0xFF;

    /// <summary>The visibility bit of the radius byte the update pass sets while it processes the actor.</summary>
    public const byte ProcessingMark = 0x80;

    private const int NoHead = -1;
    private readonly byte[] _records;
    private readonly byte[] _headers;

    /// <summary>An empty table: no orders, every record unlinked.</summary>
    // UNCERTAIN: the new-game initialisation of the records is not traced; unlinked (FF) is what the list code treats as free
    public OrderTable()
        : this(NewRecords(), NoHead, new byte[Slots * HeaderSize])
    {
    }

    /// <param name="records">48 records of 19 bytes</param>
    /// <param name="head">the first record of the active list, -1 for none</param>
    /// <param name="headers">48 order headers of 6 bytes</param>
    public OrderTable(byte[] records, int head, byte[] headers)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(headers);
        if (records.Length != Slots * RecordSize || headers.Length != Slots * HeaderSize)
        {
            throw new ArgumentException($"The order table is {Slots} records of {RecordSize} bytes and {Slots} headers of {HeaderSize}.");
        }
        (_records, _headers, Head) = (records, headers, (short)head);
    }

    /// <summary>Replaces the 48 records and the active list's head with a bank's (blocks 2 and 11); the six-byte headers are not saved and stay.</summary>
    // orig: save_restore_bank exe 0x68DDE reads SAVE blocks 2 and 11 into 3972:08A6 and DS:4D78 in place
    public void Load(ReadOnlySpan<byte> records, int head)
    {
        if (records.Length != Slots * RecordSize)
        {
            throw new ArgumentException($"The order table is {Slots} records of {RecordSize} bytes.", nameof(records));
        }
        records.CopyTo(_records);
        Head = (short)head;
    }

    /// <summary>Empties the table: every record cleared and unlinked, and no active list. The headers stay.</summary>
    // orig: the start-up reset sub_742A5 exe 0x6AF15: DS:4D78 = -1, the 0x390 bytes of the records at 3972:08A6 cleared, then the link bytes
    // (+17 and +18) of the 48 records set to FF
    public void Reset()
    {
        Head = NoHead;
        Array.Clear(_records);
        for (var slot = 0; slot < Slots; slot++)
        {
            _records[slot * RecordSize + 17] = Unlinked;
            _records[slot * RecordSize + 18] = Unlinked;
        }
    }

    public ReadOnlySpan<byte> Records => _records;

    public ReadOnlySpan<byte> Headers => _headers;

    /// <summary>The first record of the active list (-1 when empty).</summary>
    // orig: DS:4D78
    public short Head { get; private set; }

    public ReadOnlySpan<byte> Record(int slot) => Bytes(slot);

    /// <summary>The target handle, or the destination tile X of a coordinate order.</summary>
    public short Target(int slot) => Word(slot, 0);

    public short Kind(int slot) => Word(slot, 4);

    /// <summary>The visibility mode: 0 off, 1 in sight, 2 out of sight.</summary>
    public short VisibilityMode(int slot) => Word(slot, 6);

    /// <summary>The no-orders script's entry (<paramref name="visibility"/> false) or the visibility script's.</summary>
    public ushort Entry(int slot, bool visibility) => (ushort)Word(slot, 8 + (visibility ? 2 : 0));

    public short Chunk(int slot, bool visibility) => Word(slot, 12 + (visibility ? 2 : 0));

    /// <summary>The visibility radius (low seven bits) and the update pass's mark (bit 7).</summary>
    public byte Flags(int slot) => Bytes(slot)[16];

    /// <summary>Sets the radius and mark byte whole.</summary>
    // orig: the byte stores of the update pass exe 0x206BD (bit 7 cleared or set)
    public void SetFlags(int slot, byte flags) => Bytes(slot)[16] = flags;

    public byte Previous(int slot) => Bytes(slot)[17];

    public byte Next(int slot) => Bytes(slot)[18];

    // orig: world_clear_los exe 0x1F97C writes the word at +6
    public void SetVisibilityMode(int slot, short mode) => SetWord(slot, 6, mode);

    /// <summary>Sets the entry and chunk of the idle (or visibility) script alone, as the load's reference decoding does.</summary>
    public void SetScript(int slot, bool visibility, short entry, short chunk)
    {
        SetWord(slot, 8 + (visibility ? 2 : 0), entry);
        SetWord(slot, 12 + (visibility ? 2 : 0), chunk);
    }

    /// <summary>Sets an order's target, second operand and kind.</summary>
    // orig: the writes of actor_issue_order exe 0x1F86A (+0, +2, +4); used here by the target rewrite and the tests
    public void SetOrder(int slot, short target, short second, short kind)
    {
        SetWord(slot, 0, target);
        SetWord(slot, 2, second);
        SetWord(slot, 4, kind);
    }

    /// <summary>Sets an order's kind alone (0 cancels it; the record stays in the active list).</summary>
    // orig: the word store at 3972:08AA + slot * 0x13 of actor_teleport exe 0x6AA8F and actor_teleport_party exe 0x6AC07
    public void SetKind(int slot, short kind) => SetWord(slot, 4, kind);

    /// <summary>Writes an order: its kind first, then its two operands.</summary>
    // orig: the three writes of actor_issue_order exe 0x1F86A (+4, +0, +2)
    public void Issue(int slot, short kind, short first, short second)
    {
        SetWord(slot, 4, kind);
        SetWord(slot, 0, first);
        SetWord(slot, 2, second);
    }

    /// <summary>Copies the order's first six bytes (target, second operand, kind) to the slot's header.</summary>
    // orig: the _memcpy_0 of actor_issue_order exe 0x1F86A, from the record to DS:4C4E + slot * 6
    public void Mirror(int slot) => Bytes(slot)[..HeaderSize].CopyTo(_headers.AsSpan(HeaderOffset(slot), HeaderSize));

    /// <summary>The kind word of a slot's saved header (the combat snapshot's copy of the order kind).</summary>
    // orig: DS:4C52 + 6 * slot (sub_74E08 exe 0x6BA78 reads it; sub_62BBA writes -1 for a dead actor)
    public short HeaderKind(int slot) => BinaryPrimitives.ReadInt16LittleEndian(_headers.AsSpan(HeaderOffset(slot) + 4));

    public void SetHeaderKind(int slot, short kind) => BinaryPrimitives.WriteInt16LittleEndian(_headers.AsSpan(HeaderOffset(slot) + 4), kind);

    /// <summary>Copies a slot's saved header back over the first six bytes of its order record.</summary>
    // orig: the _memcpy_0 of sub_74E08 exe 0x6BA78 (header to record), the reverse of <see cref="Mirror"/>
    public void Restore(int slot) => _headers.AsSpan(HeaderOffset(slot), HeaderSize).CopyTo(Bytes(slot));

    /// <summary>The low byte of an order's kind: what the ReadOrderKind opcode reports, 0 for a slot above 47.</summary>
    // orig: sub_2A44A exe 0x1F84A matched (a signed compare against 48; a negative slot indexes outside the table)
    // DIVERGENCE: a negative slot is a fatal error here
    public byte KindByte(int slot) => slot >= Slots ? (byte)0 : (byte)Kind(slot);

    /// <summary>Registers a script in a record, then (for the visibility script) the mode word and the radius.</summary>
    // orig: actor_write_order_script sub_2A5F4 exe 0x1F9F4 matched: entry at +8 + 2 * mode, chunk at +12 + 2 * mode; mode 1
    // also writes extra to +6 and keeps only bit 7 of the old flags before ORing the new ones
    public void WriteScript(int slot, OrderScriptMode mode, ushort entry, short chunk, short extra, byte flags)
    {
        var visibility = mode == OrderScriptMode.Visibility;
        SetWord(slot, 8 + (visibility ? 2 : 0), (short)entry);
        SetWord(slot, 12 + (visibility ? 2 : 0), chunk);
        if (visibility)
        {
            SetWord(slot, 6, extra);
            Bytes(slot)[16] = (byte)((Bytes(slot)[16] & ProcessingMark) | flags);
        }
    }

    /// <summary>Puts a record at the head of the active list, unless it is linked already.</summary>
    // orig: order_list_prepend sub_2A793 exe 0x1FB93 matched: only a record with no previous link that is not the head
    public void Prepend(int slot)
    {
        var record = Bytes(slot);
        if (record[17] != Unlinked || slot == Head)
        {
            return;
        }
        var oldHead = Head;
        Head = (short)slot;
        record[17] = Unlinked;
        record[18] = (byte)oldHead;
        if (oldHead != NoHead)
        {
            Bytes(oldHead)[17] = (byte)slot;
        }
    }

    /// <summary>Takes a record out of the active list and clears all of it.</summary>
    // orig: order_list_remove sub_2A7E3 exe 0x1FBE3 matched
    // C: the links are bytes read as signed chars to index the neighbours, and the head takes the next link sign-extended
    public void Remove(int slot)
    {
        var record = Bytes(slot);
        if (record[17] != Unlinked)
        {
            Bytes((sbyte)record[17])[18] = record[18];
        }
        if (record[18] != Unlinked)
        {
            Bytes((sbyte)record[18])[17] = record[17];
        }
        if (Head == slot)
        {
            Head = (sbyte)record[18];
        }
        record.Clear();
        record[18] = Unlinked;
        record[17] = Unlinked;
    }

    /// <summary>Frees a slot: out of the list, record and header cleared, links FF.</summary>
    // orig: the order-slot branch of sub_2A0A5 exe 0x1F4A5 matched
    public void Free(int slot)
    {
        Remove(slot);
        Bytes(slot).Clear();
        _headers.AsSpan(HeaderOffset(slot), HeaderSize).Clear();
        Bytes(slot)[18] = Unlinked;
        Bytes(slot)[17] = Unlinked;
    }

    /// <summary>Repoints every order aimed at an actor that moved to another handle. Coordinate orders (kind 15) keep their X.</summary>
    // orig: the loop of actor_rewrite_order_targets sub_2D275 exe 0x22675 matched
    // C: only kind 15 is exempt, though kind 17 also keeps coordinates in +0
    public void RewriteTargets(short oldHandle, short newHandle)
    {
        for (var slot = 0; slot < Slots; slot++)
        {
            if (Word(slot, 4) != CoordinateKind && Word(slot, 0) == oldHandle)
            {
                SetWord(slot, 0, newHandle);
            }
        }
    }

    /// <summary>Clears the kind of every order of slots 5 to 47 aimed at a released handle, except coordinate orders.</summary>
    // orig: sub_74E5C exe 0x6BACC (overlay 173) matched
    public void ClearOrdersAimedAt(short handle)
    {
        for (var slot = 5; slot < Slots; slot++)
        {
            if (Word(slot, 4) != CoordinateKind && Word(slot, 0) == handle)
            {
                SetWord(slot, 4, 0);
            }
        }
    }

    /// <summary>The order kind that walks to a tile.</summary>
    // orig: actor_issue_order exe 0x1F86A (GoToTile issues kind 15)
    private const short CoordinateKind = OrderKind.Coordinate;

    private static byte[] NewRecords()
    {
        var records = new byte[Slots * RecordSize];
        for (var slot = 0; slot < Slots; slot++)
        {
            records[slot * RecordSize + 17] = Unlinked;
            records[slot * RecordSize + 18] = Unlinked;
        }
        return records;
    }

    private static int HeaderOffset(int slot) => slot * HeaderSize;

    private short Word(int slot, int offset) => BinaryPrimitives.ReadInt16LittleEndian(Bytes(slot)[offset..]);

    private void SetWord(int slot, int offset, short value) => BinaryPrimitives.WriteInt16LittleEndian(Bytes(slot)[offset..], value);

    // DIVERGENCE: the original indexes past its table for a slot outside it; here that is a fatal error
    private Span<byte> Bytes(int slot) => (uint)slot < Slots ? _records.AsSpan(slot * RecordSize, RecordSize)
        : throw new ScriptFatalException($"Order slot {slot} lies outside the order table.");
}
