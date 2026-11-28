using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The actor table: one 32-byte record per object handle 0..319 (save bank 0 block 1). Fields are named as they are
/// established; the record is kept whole.
/// </summary>
// orig: the actor table DS:6694 (save block 1, "actor_state"); stored position +3/+5, cached position +9/+11
//
public sealed partial class ActorTable
{
    public const int RecordSize = 32;
    public const int Capacity = ObjectStore.ActorHandles;

    private readonly byte[] _records;

    public ActorTable(byte[] records)
    {
        ArgumentNullException.ThrowIfNull(records);
        if (records.Length != Capacity * RecordSize)
        {
            throw new ArgumentException($"The actor table is {Capacity} records of {RecordSize} bytes.", nameof(records));
        }
        _records = records;
    }

    /// <summary>Replaces the 320 records with a bank's (block 1).</summary>
    // orig: save_restore_bank exe 0x68DDE reads SAVE block 1 into the actor table DS:6694 in place
    public void Load(ReadOnlySpan<byte> records)
    {
        if (records.Length != Capacity * RecordSize)
        {
            throw new ArgumentException($"The actor table is {Capacity} records of {RecordSize} bytes.", nameof(records));
        }
        records.CopyTo(_records);
    }

    public ReadOnlySpan<byte> Records => _records;

    /// <summary>The actor's cached position in pixels (its tile is the position / 16).</summary>
    public (ushort X, ushort Y) CachedPosition(int actor) =>
        (BinaryPrimitives.ReadUInt16LittleEndian(Record(actor)[9..]), BinaryPrimitives.ReadUInt16LittleEndian(Record(actor)[11..]));

    public void SetCachedPosition(int actor, ushort x, ushort y)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(Record(actor)[9..], x);
        BinaryPrimitives.WriteUInt16LittleEndian(Record(actor)[11..], y);
    }

    /// <summary>The index of the actor's visible object record (record +1).</summary>
    public short VisibleIndex(int actor) => BinaryPrimitives.ReadInt16LittleEndian(Record(actor)[1..]);

    /// <summary>
    /// Adds a delta to the visible-object index of every actor whose index is at least <paramref name="from"/> and below
    /// <paramref name="to"/> (unsigned): the records between a sorted insertion or removal and the end of the list moved by one.
    /// </summary>
    // orig: sub_2560A exe 0x1AA0A (the label 1559:007A), called by the visible object sort exe 0x1AAE4's helpers
    public void ShiftVisibleIndices(int from, int to, int delta)
    {
        for (var actor = 0; actor < Capacity; actor++)
        {
            var at = actor * RecordSize + 1;
            var index = BinaryPrimitives.ReadUInt16LittleEndian(_records.AsSpan(at));
            if (index >= from && index < to)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(_records.AsSpan(at), (ushort)(index + delta));
            }
        }
    }

    /// <summary>Sets the index of the actor's visible object record (record +1).</summary>
    public void SetVisibleIndex(int actor, short index) => BinaryPrimitives.WriteInt16LittleEndian(Record(actor)[1..], index);

    /// <summary>Whether the actor is moving: bit 0x20 of byte 0 of its cache record.</summary>
    // the body of sub_26B9D (ds_record_has_flag_20, see CombatCommands): DS:6694 + 32 * actor, no bound test in the original
    public bool IsMoving(int actor) => (Flags(actor) & ActorFlags.Moving) != 0;

    /// <summary>The whole 32-byte record, for the creation and initialization writers.</summary>
    public Span<byte> RecordBytes(int actor) => Record(actor);

    /// <summary>Copies a whole record over another.</summary>
    // orig: the 32-byte far memcpy of actor_resolve_order_slot exe 0x21BDE
    public void CopyRecord(int from, int to) => Record(from).CopyTo(Record(to));

    /// <summary>Fills a record with FF: the mark of a released record.</summary>
    // orig: the 32-byte far memset of actor_resolve_order_slot exe 0x21BDE
    public void Fill(int actor, byte value) => Record(actor).Fill(value);

    // DIVERGENCE: the original reads past the table for an actor beyond it; here that is a fatal error
    private Span<byte> Record(int actor) => (uint)actor < Capacity ? _records.AsSpan(actor * RecordSize, RecordSize)
        : throw new ScriptFatalException($"Actor {actor} lies outside the actor table.");
}
