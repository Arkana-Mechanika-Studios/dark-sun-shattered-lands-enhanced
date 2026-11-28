using System.Buffers.Binary;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The input event queue: a ring of bytes the keyboard and mouse drivers append event records to and the game's message poll reads them back from, in order. A
/// record is a word for the kind of event, a word for its own length in bytes (the four-byte header included) and the rest of the event; records of different
/// lengths share the ring and wrap around its end byte by byte.
/// </summary>
// orig: the queue cells DS:3CDA (capacity, also kept at 47C617), DS:3CDC (free bytes, 657D73), DS:3CDE (head: the next byte to read, 1B5B92), DS:3CE0 (tail: the next
// byte to write, D4AC34), DS:3CE2 (the ring, a far pointer), DS:3CEA (the record staged for sub_3FF0E), DS:3CD8 (the error word) and DS:066A4A (the queue is installed
// and the drivers run); the routines below; tests: InputQueueTests
// UNCERTAIN: the names of the cells; the size of the staging area at DS:3CEA (taken to hold one record; the largest seen is the mouse driver's 14 bytes).
// DIVERGENCE: the queue is installed by sub_3FD78 exe 0x35178 (not ported: it allocates the ring and starts the keyboard and mouse drivers); here the constructor makes the
// ring and the installed flag is a property. The ring's index arithmetic lives in two near helpers of the original (sub_40138 exe 0x35538: an index plus an offset, wrapped
// once at the capacity, and sub_400FC exe 0x354FC: the four header bytes at an index); they are not separate members here.
public sealed class InputQueue
{
    /// <summary>The error word after an operation on a queue that is not installed.</summary>
    // UNCERTAIN: the meaning of 0x0D; every routine here sets it for a queue that is not installed
    public const ushort NotInstalledError = 0x0D;

    /// <summary>The error word after an append that did not fit.</summary>
    // UNCERTAIN: the meaning of 0x0801; sub_3FE5A sets it when the free space is below the record's length
    public const ushort FullError = 0x0801;

    /// <summary>The size of the header every record starts with: the kind word and the length word.</summary>
    public const int HeaderSize = 4;

    private readonly byte[] _ring;
    private short _free;
    private short _head;
    private short _tail;

    /// <summary>An installed, empty queue with a ring of the given capacity in bytes (the GUI's is 0x400, GuiStack.InputCapacity; the movie player's 500, fifty ten-byte events).</summary>
    public InputQueue(short capacity)
    {
        _ring = new byte[capacity];
        Capacity = capacity;
        _free = capacity;
    }

    /// <summary>Whether the queue is installed (DS:066A4A is 1); the routines refuse a queue that is not.</summary>
    public bool Installed { get; set; } = true;

    /// <summary>The ring's size in bytes (DS:3CDA).</summary>
    public short Capacity { get; }

    /// <summary>The free bytes of the ring (DS:3CDC); the queue is empty when it equals the capacity.</summary>
    public short Free => _free;

    /// <summary>The error word (DS:3CD8) of the last refused operation; an accepted one leaves it alone.</summary>
    public ushort Error { get; private set; }

    /// <summary>The record <see cref="AppendStaged"/> appends (DS:3CEA); the drivers build an event here.</summary>
    public byte[] Staged { get; } = new byte[64];

    /// <summary>The ring (DS:3CE2), for the differential command's typed state.</summary>
    internal byte[] Ring => _ring;

    /// <summary>The next byte to read (DS:3CDE).</summary>
    internal short Head => _head;

    /// <summary>The next byte to write (DS:3CE0).</summary>
    internal short Tail => _tail;

    /// <summary>Sets the free space, head, tail and error word to a state the case gives (the ring is filled through <see cref="Ring"/>); nothing is checked, as the cells are plain words.</summary>
    // orig: the cells DS:3CDC, DS:3CDE, DS:3CE0 and DS:3CD8 of the generated-input differential oracle's queue profiles (gui_queue_*); tests: DifferentialGuiTests
    internal void Restore(short free, short head, short tail, ushort error)
    {
        _free = free;
        _head = head;
        _tail = tail;
        Error = error;
    }

    /// <summary>Whether no record is waiting (the free space is the whole ring).</summary>
    public bool IsEmpty => _free == Capacity;

    /// <summary>
    /// Empties the queue: the free space is the capacity again and the head and tail are at the start of the ring. Nothing is checked, an uninstalled queue too.
    /// </summary>
    // orig: sub_3FCAD exe 0x350AD asm: with interrupts off (pushf, cli) DS:3CDC from DS:3CDA, DS:3CDE and DS:3CE0 set to 0
    // Verified against generated original calls (differential gui-v1-20, 6,456 cases); ported from the symbolic assembly.
    public void Flush()
    {
        _free = Capacity;
        _head = 0;
        _tail = 0;
    }

    /// <summary>
    /// The routine the screens call after a menu, window or request closes so that keys and clicks typed meanwhile do not reach the next one: it empties the queue.
    /// </summary>
    // orig: sub_29325 exe 0x1E725 matched: calls sub_3FCAD and returns
    // DIVERGENCE: the game's screens do not call this yet; the callers noted "the input flush sub_29325 is not done" (Automap, ActionWindow, ContainerWindow, the
    // party screens) leave the host's own event queue as it is
    public void FlushInput() => Flush();

    /// <summary>
    /// Appends a record to the tail of the ring, wrapping at the capacity. The length is the word at +2 of the record (its bytes from the start of the record are
    /// copied, header included).
    /// </summary>
    /// <param name="record">the record, at least as long as its length word says</param>
    /// <returns>0, or -1 after setting the error word when the queue is not installed (0x0D) or the free space is below the record's length (0x0801)</returns>
    // orig: sub_3FE5A exe 0x3525A asm (far pointer to the record, normalised by sub_412BA exe 0x366BA): with interrupts off; the installed flag must be 1; the
    // free space (signed) must not be below the length; the first chunk runs from the tail to the end of the ring unless the head lies beyond the tail (then the
    // whole record fits in one piece), and the rest, if any, goes to the start of the ring; the tail moves on by each chunk and the free space shrinks by it; a tail
    // at the capacity is set back to 0
    // Verified against generated original calls (differential gui-v1-20: 7,528 for Append, 6,414 for AppendStaged, ring-end splits included); ported from the symbolic assembly.
    // C: the free space, the head, the tail and the lengths are signed words
    // DIVERGENCE: a length below zero or beyond the record's bytes would copy whatever follows the record in memory; here it throws
    public short Append(ReadOnlySpan<byte> record)
    {
        if (!Installed)
        {
            Error = NotInstalledError;
            return -1;
        }
        var length = BinaryPrimitives.ReadInt16LittleEndian(record[2..]);
        if (_free < length)
        {
            Error = FullError;
            return -1;
        }
        if (length < 0 || length > record.Length)
        {
            throw new ArgumentException("The record is shorter than its length word says.", nameof(record));
        }
        var remaining = (int)length;
        var chunk = remaining;
        if (!(_head > _tail))
        {
            var room = Capacity - _tail;
            chunk = chunk < room ? chunk : room;
        }
        var from = 0;
        while (true)
        {
            record.Slice(from, chunk).CopyTo(_ring.AsSpan(_tail));
            from += chunk;
            _tail = (short)(_tail + chunk);
            _free = (short)(_free - chunk);
            remaining -= chunk;
            if (remaining == 0)
            {
                break;
            }
            _tail = 0;
            chunk = remaining;
        }
        if (_tail == Capacity)
        {
            _tail = 0;
        }
        return 0;
    }

    /// <summary>Appends the record staged at <see cref="Staged"/>.</summary>
    /// <returns>what <see cref="Append"/> answers</returns>
    // orig: sub_3FF0E exe 0x3530E asm: a near call of sub_3FE5A (Append) with the far pointer DS:3CEA; tests: InputQueueTests
    public short AppendStaged() => Append(Staged);

    /// <summary>
    /// Takes the oldest record off the queue into a buffer: the four header bytes, then the rest of the record up to the length the header gives.
    /// </summary>
    /// <param name="destination">where the record goes, at least as long as the record</param>
    /// <returns>the record's first word (its kind of event), 0 when the queue is empty, or -1 after setting the error word to 0x0D when it is not installed</returns>
    // orig: sub_3FFAC exe 0x353AC asm: with interrupts off; the installed flag must be 1; an empty queue answers 0; otherwise the header is read at the head, the free
    // space grows by the length and the head moves on by it (wrapped once at the capacity), then the bytes from the fifth to the last are copied one by one, each
    // index wrapped once at the capacity; the answer is the first word saved before the copy
    // Verified against generated original calls (differential gui-v1-20, 7,546 cases, the header wrapped across the ring's end included); ported from the symbolic assembly.
    // C: the answer is the word in ax, so a kind of 0xFFFF reads as -1; the copy loop runs at least once (a record whose length is 4 or less still copies the byte
    // after the header)
    // DIVERGENCE: a record whose length is below the header or beyond the buffer would overrun the caller's buffer; here the buffer must be as long as the record
    public short Dequeue(Span<byte> destination)
    {
        if (!Installed)
        {
            Error = NotInstalledError;
            return -1;
        }
        if (IsEmpty)
        {
            return 0;
        }
        // orig: sub_400FC exe 0x354FC asm: the four header bytes from the head, each index through sub_40138 (Wrap)
        var head = (int)_head;
        for (var k = 0; k < HeaderSize; k++)
        {
            destination[k] = _ring[Wrap(head + k)];
        }
        var length = BinaryPrimitives.ReadInt16LittleEndian(destination[2..]);
        _free = (short)(_free + length);
        var next = (short)(_head + length);
        _head = next < Capacity ? next : (short)(next - Capacity);
        var kind = BinaryPrimitives.ReadInt16LittleEndian(destination);
        var at = HeaderSize;
        do
        {
            destination[at] = _ring[Wrap(head + at)];
            at++;
        }
        while (at < length);
        return kind;
    }

    // an index in the ring: wrapped once when it reaches the capacity
    // orig: sub_40138 exe 0x35538 asm: the index plus an offset, minus the capacity when the sum is not below it (signed compare); tests: InputQueueTests
    private int Wrap(int index) => index < Capacity ? index : index - Capacity;
}
