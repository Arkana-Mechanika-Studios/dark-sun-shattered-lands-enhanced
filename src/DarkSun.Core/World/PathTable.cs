using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The path records of the 48 order slots: 28 bytes each, the route the actor is walking as up to 16 direction steps
/// (FF ends the route), the cursor into them, the direction the actor is walking now (FF: none, replan), and the
/// tiles of the plan: the destination, the start, and the walked length.
/// </summary>
// orig: the table 3972:0366 (48 * 28 bytes, ends where the order records begin, 3972:08A6; the maintainers' notes (not published)); written by actor_run_order_path exe 0x1FFAF and actor_teleport exe 0x6AA8F
// UNCERTAIN: the table is save block 4 (48 records x 28 bytes, read by SavedWorld.ReadPaths); a new table starts zeroed. The ten bytes after the direction are named by how
// actor_run_order_path uses them (destination X, Y, start X, Y, walked length), not by a traced writer
public sealed class PathTable
{
    public const int Slots = OrderTable.Slots;
    public const int RecordSize = 28;
    public const int StepCapacity = 16;

    /// <summary>The direction byte of a record that has no route.</summary>
    public const byte NoDirection = 0xFF;

    private readonly byte[] _records;

    public PathTable()
        : this(new byte[Slots * RecordSize])
    {
    }

    public PathTable(byte[] records)
    {
        ArgumentNullException.ThrowIfNull(records);
        _records = records.Length == Slots * RecordSize ? records
            : throw new ArgumentException($"The path table is {Slots} records of {RecordSize} bytes.", nameof(records));
    }

    /// <summary>Replaces the 48 records with a bank's (block 4).</summary>
    // orig: save_restore_bank exe 0x68DDE reads SAVE block 4 into 3972:0366 in place
    public void Load(ReadOnlySpan<byte> records)
    {
        if (records.Length != Slots * RecordSize)
        {
            throw new ArgumentException($"The path table is {Slots} records of {RecordSize} bytes.", nameof(records));
        }
        records.CopyTo(_records);
    }

    public ReadOnlySpan<byte> Records => _records;

    public ReadOnlySpan<byte> Record(int slot) => Bytes(slot);

    /// <summary>The direction byte (+17): the way the actor walks now, FF when there is none.</summary>
    public byte Direction(int slot) => Bytes(slot)[17];

    public void SetDirection(int slot, byte direction) => Bytes(slot)[17] = direction;

    /// <summary>The cursor (+16): the next step of the route.</summary>
    public byte Cursor(int slot) => Bytes(slot)[16];

    public void SetCursor(int slot, byte cursor) => Bytes(slot)[16] = cursor;

    /// <summary>A route step (+0..+15).</summary>
    public byte Step(int slot, int index) => Bytes(slot)[index];

    public void SetStep(int slot, int index, byte step) => Bytes(slot)[index] = step;

    /// <summary>The plan's destination tile (+18, +20).</summary>
    public (short X, short Y) Destination(int slot) => (Word(slot, 18), Word(slot, 20));

    public void SetDestination(int slot, short x, short y)
    {
        SetWord(slot, 18, x);
        SetWord(slot, 20, y);
    }

    /// <summary>The tile the plan started from (+22, +24).</summary>
    public (short X, short Y) Start(int slot) => (Word(slot, 22), Word(slot, 24));

    public void SetStart(int slot, short x, short y)
    {
        SetWord(slot, 22, x);
        SetWord(slot, 24, y);
    }

    /// <summary>The length walked since the plan started (+26).</summary>
    public short Walked(int slot) => Word(slot, 26);

    public void SetWalked(int slot, short length) => SetWord(slot, 26, length);

    private short Word(int slot, int offset) => BinaryPrimitives.ReadInt16LittleEndian(Bytes(slot)[offset..]);

    private void SetWord(int slot, int offset, short value) => BinaryPrimitives.WriteInt16LittleEndian(Bytes(slot)[offset..], value);

    // DIVERGENCE: the original indexes past its table for a slot outside it; here that is a fatal error
    private Span<byte> Bytes(int slot) => (uint)slot < Slots ? _records.AsSpan(slot * RecordSize, RecordSize)
        : throw new ScriptFatalException($"Path slot {slot} lies outside the path table.");
}
