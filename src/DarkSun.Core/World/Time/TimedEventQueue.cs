using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Time;

/// <summary>
/// The two timed event queues: rows of 17 bytes (due i32 at +0, kind u8 at +4, a 12-byte payload at +5) in ascending due order, queue 0 of
/// 100 rows and queue 1 of 50. Insertion puts an event after the events due at the same time; removal and dispatch compact the array.
/// </summary>
// orig: the matched group the unpublished byte-exact C reconstruction (sub_3287D exe 0x27C7D insert, sub_329B8 exe 0x27DB8 all-queue
// dispatch, sub_329F2 exe 0x27DF2 one queue, sub_32AD1 exe 0x27ED1 one event) and sub_3267C exe 0x27A7C (cancel, named typed assembly);
// the buffers are SAVE blocks 26 (queue 0, 1700 bytes) and 27 (queue 1, 850), the counts block 28 (DS:2FC6, two words), the capacities DS:2FCA
// (100, 50), the enabled word DS:2FBC (1)
public sealed class TimedEventQueue
{
    /// <summary>The number of queues.</summary>
    public const int Queues = 2;

    /// <summary>The bytes of one event row (due time, kind and payload).</summary>
    public const int RowSize = 17;

    /// <summary>The bytes of an event's payload.</summary>
    public const int PayloadSize = 12;

    /// <summary>The kind argument that matches every event kind.</summary>
    public const byte AnyKind = 0xFF;

    /// <summary>The highest event kind; kinds 0 to 2, 4, 8 and 9 are not named here, the others are the <c>Kind...</c> constants.</summary>
    public const int MaxKind = 9;

    /// <summary>Event kind 3: an actor fade.</summary>
    public const byte KindFade = 3;

    /// <summary>Event kind 5: a queued-effect visual.</summary>
    public const byte KindQueuedEffect = 5;

    /// <summary>Event kind 6: removal of the effects of a kind from an actor.</summary>
    public const byte KindRemoveKind = 6;

    /// <summary>Event kind 7: removal of one effect serial from an actor.</summary>
    public const byte KindRemoveSerial = 7;

    private static readonly int[] Capacities = [100, 50];

    private readonly GameTime _time;
    private readonly byte[][] _rows;
    private readonly short[] _counts = new short[Queues];

    public TimedEventQueue(GameTime time)
    {
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _rows = [new byte[Capacities[0] * RowSize], new byte[Capacities[1] * RowSize]];
    }

    /// <summary>Whether cancelling works (DS:2FBC; it is 1 in the original's data).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The number of events in a queue.</summary>
    public int Count(int queue) => _counts[queue];

    /// <summary>The number of events a queue holds at most.</summary>
    public int Capacity(int queue) => Capacities[queue];

    /// <summary>The time an event is due.</summary>
    public int Due(int queue, int index) => BinaryPrimitives.ReadInt32LittleEndian(_rows[queue].AsSpan(index * RowSize));

    /// <summary>The kind of an event.</summary>
    public byte Kind(int queue, int index) => _rows[queue][index * RowSize + 4];

    /// <summary>The 12 payload bytes of an event; their meaning depends on the kind.</summary>
    public ReadOnlySpan<byte> Payload(int queue, int index) => _rows[queue].AsSpan(index * RowSize + 5, PayloadSize);

    /// <summary>Loads a queue as saved: its buffer (blocks 26 and 27) and its count (block 28).</summary>
    public void Load(int queue, ReadOnlySpan<byte> rows, int count)
    {
        if (rows.Length != _rows[queue].Length)
        {
            throw new InvalidDataException($"Queue {queue} holds {_rows[queue].Length} bytes, not {rows.Length}.");
        }
        if ((uint)count > (uint)Capacities[queue])
        {
            throw new InvalidDataException($"Queue {queue} counts {count} events; it takes {Capacities[queue]}.");
        }
        rows.CopyTo(_rows[queue]);
        _counts[queue] = (short)count;
    }

    /// <summary>A queue's buffer as saved.</summary>
    public byte[] Rows(int queue) => (byte[])_rows[queue].Clone();

    /// <summary>Queues an event: refused for a queue above 1, a kind above 9, or a full queue.</summary>
    // orig: sub_3287D exe 0x27C7D (queue and kind are signed bytes)
    // C: the due times compare as signed 32-bit values; the first row due later than the new one is where it goes, else it goes last;
    // (count - index) rows move up, as the original moves them
    // DIVERGENCE: a queue below 0 is outside the original's domain (it indexes before the tables); it is refused. The payload is padded with
    // zeros where the original copies 12 bytes of whatever follows the caller's payload: only the padding of saved rows differs, and no reader uses it
    public void Insert(sbyte queue, int due, sbyte kind, ReadOnlySpan<byte> payload)
    {
        if (queue >= 2 || queue < 0 || kind > MaxKind || _counts[queue] >= Capacities[queue])
        {
            return;
        }
        var rows = _rows[queue];
        var count = _counts[queue];
        var index = 0;
        for (; index < count; index++)
        {
            if (Due(queue, index) > due)
            {
                MoveRows(rows, index, index + 1, count - index);
                break;
            }
        }
        var at = rows.AsSpan(index * RowSize);
        BinaryPrimitives.WriteInt32LittleEndian(at, due);
        at[4] = (byte)kind;
        at.Slice(5, PayloadSize).Clear();
        payload[..Math.Min(payload.Length, PayloadSize)].CopyTo(at[5..]);
        _counts[queue]++;
    }

    /// <summary>
    /// Takes the events of an owner out of the queues and dispatches each one taken: a kind 3 or 5 event of the owner, a kind 6 or 7 event
    /// of the owner whose serial or kind byte (payload +2) equals the given payload's, or every such event of the owner when no payload is
    /// given. With a payload, the first match is the only one (the scan ends after its dispatch).
    /// </summary>
    /// <param name="owner">the owner word the payload starts with</param>
    /// <param name="kind">the event kind, or <see cref="AnyKind"/> for every kind</param>
    /// <param name="payload">the payload whose byte +2 selects a kind 6 or 7 event</param>
    /// <param name="hasPayload">whether a payload was given (the original's far pointer is not null)</param>
    /// <param name="flag">the word passed to the dispatch</param>
    // orig: sub_3267C exe 0x27A7C (named typed assembly; the arguments are owner, kind byte, payload far pointer, flag); it returns nothing
    // C: after a dispatch that is not the single payload match the scan of that queue starts again at row 0, since the dispatch may have
    // changed it; the dispatch gets the clock divided by the queue's divisor (not the event's due time), as the original passes it
    public void Cancel(short owner, byte kind, ReadOnlySpan<byte> payload, bool hasPayload, int flag)
    {
        if (!Enabled)
        {
            return;
        }
        Span<byte> copy = stackalloc byte[PayloadSize];
        for (var queue = 0; queue < Queues; queue++)
        {
            var index = 0;
            while (index < _counts[queue])
            {
                var rowKind = Kind(queue, index);
                if (kind != AnyKind && kind != rowKind)
                {
                    index++;
                    continue;
                }
                Payload(queue, index).CopyTo(copy);
                var match = false;
                var single = false;
                switch (rowKind)
                {
                    case KindFade or KindQueuedEffect:
                        match = Word(copy) == owner;
                        break;
                    case KindRemoveKind or KindRemoveSerial:
                        if (Word(copy) == owner && (!hasPayload || payload[2] == copy[2]))
                        {
                            match = true;
                            single = hasPayload;
                        }
                        break;
                }
                if (!match)
                {
                    index++;
                    continue;
                }
                if (index < _counts[queue])
                {
                    MoveRows(_rows[queue], index + 1, index, _counts[queue] - index);
                }
                _counts[queue]--;
                DispatchEvent(_time.DividedClock(queue), rowKind, copy, flag);
                if (single)
                {
                    return;
                }
                index = 0;
            }
        }
    }

    /// <summary>Dispatches the events due in both queues, bracketed by the host's begin and end.</summary>
    // orig: sub_329B8 exe 0x27DB8 (the gateway 2267:0348): the queues' own clocks are compared undivided
    public void DispatchAll()
    {
        _time.Host.BeginDispatch();
        for (var queue = 0; queue < Queues; queue++)
        {
            DispatchDue(queue, _time.RawClock(queue));
        }
        _time.Host.EndDispatch();
    }

    /// <summary>Dispatches the events of a queue due at or before a time, each taken out of the queue first.</summary>
    // orig: sub_329F2 exe 0x27DF2; the event is copied out, the array compacted (one row past the count too), then dispatched with flag 0
    public void DispatchDue(int queue, int now)
    {
        Span<byte> payload = stackalloc byte[PayloadSize];
        while (_counts[queue] != 0 && Due(queue, 0) <= now)
        {
            var due = Due(queue, 0);
            var kind = Kind(queue, 0);
            Payload(queue, 0).CopyTo(payload);
            MoveRows(_rows[queue], 1, 0, _counts[queue]);
            _counts[queue]--;
            DispatchEvent(due, kind, payload, 0);
        }
    }

    /// <summary>Runs one event: kind 3 the fade, 5 the queued-effect visual, 6 kind removal, 7 serial removal; other kinds nothing.</summary>
    // orig: sub_32AD1 exe 0x27ED1 with sub_32B31 / sub_32B47 / sub_32B5C (exe 0x27F5C) / sub_32B74 (exe 0x27F74); the due time is not used
    public void DispatchEvent(int due, byte kind, ReadOnlySpan<byte> payload, int flag)
    {
        var owner = Word(payload);
        switch (kind)
        {
            case KindFade:
                _time.Host.ActorFade(owner, flag);
                break;
            case KindQueuedEffect:
                _time.Host.QueuedEffectEvent(owner);
                break;
            case KindRemoveKind:
                Effects().RemoveKind(owner, payload[2]);
                break;
            case KindRemoveSerial:
                Effects().RemoveSerial(owner, payload[2]);
                break;
        }
    }

    /// <summary>Gives every queue 0 event whose owner word is an old handle the new handle (any kind).</summary>
    // orig: actor_rewrite_effect_references exe 0x77336 (its last loop, over the queue 0 rows)
    public void RewriteOwners(short oldHandle, short newHandle)
    {
        for (var index = 0; index < _counts[0]; index++)
        {
            var at = _rows[0].AsSpan(index * RowSize + 5);
            if (BinaryPrimitives.ReadInt16LittleEndian(at) == oldHandle)
            {
                BinaryPrimitives.WriteInt16LittleEndian(at, newHandle);
            }
        }
    }

    private ActorEffects Effects() => _time.World.Effects ?? throw new ScriptUnsupportedException("The world holds no effects.");

    private static short Word(ReadOnlySpan<byte> payload) => BinaryPrimitives.ReadInt16LittleEndian(payload);

    // the original's memmove (sub_2576C) of whole rows; the one row past a full queue lies outside the buffer and is not copied
    private static void MoveRows(byte[] rows, int from, int to, int count)
    {
        var length = Math.Min(count * RowSize, rows.Length - Math.Max(from, to) * RowSize);
        if (length > 0)
        {
            Buffer.BlockCopy(rows, from * RowSize, rows, to * RowSize, length);
        }
    }
}
