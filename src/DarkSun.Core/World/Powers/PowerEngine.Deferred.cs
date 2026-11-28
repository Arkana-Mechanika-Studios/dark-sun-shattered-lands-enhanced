using System.Buffers.Binary;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The deferred power stack (part "pcore").
public sealed partial class PowerEngine
{
    private const int DeferredSlots = 6;
    private const int DeferredRecordSize = 14;
    private const int OverflowDescriptor = 191;
    private const int NullDescriptor = 192;
    private const int QueuedLevel = 6;

    // orig: DS:1E74 (signed byte top index, initially -1), the six 14-byte records at 3E3F:0000 and the word tags at 3E3F:0054
    private sbyte _deferredTop = -1;
    private readonly byte[] _deferredRecords = new byte[DeferredSlots * DeferredRecordSize];
    private readonly ushort[] _deferredTags = new ushort[DeferredSlots];

    /// <summary>The top index of the deferred stack (-1 when empty).</summary>
    public int DeferredTop => _deferredTop;

    /// <summary>The tag of a slot: 0 a direct cast, 1 a per-target engine call. Nothing in the original writes it; it is zero in the image.</summary>
    // C: no routine writes 3E3F:0054 and the image holds zeros, so every drained slot is a direct cast
    public ushort DeferredTag(int slot) => _deferredTags[slot];

    /// <summary>Sets a slot's tag (a test or a future writer).</summary>
    public void SetDeferredTag(int slot, ushort tag) => _deferredTags[slot] = tag;

    /// <summary>The raw record of a slot.</summary>
    public ReadOnlySpan<byte> DeferredRecord(int slot) => _deferredRecords.AsSpan(slot * DeferredRecordSize, DeferredRecordSize);

    /// <summary>Pushes a deferred direct cast (target, source, descriptor, level).</summary>
    // orig: sub_814C2 exe 0x790D2: the words +0/+2/+4 and the byte +12 only
    public void EnqueueCast(short target, short source, short descriptor, byte level)
    {
        if (!Push(source))
        {
            return;
        }
        var record = Slot(_deferredTop);
        BinaryPrimitives.WriteInt16LittleEndian(record, target);
        BinaryPrimitives.WriteInt16LittleEndian(record[2..], source);
        BinaryPrimitives.WriteInt16LittleEndian(record[4..], descriptor);
        record[12] = level;
    }

    /// <summary>Pushes a deferred per-target engine call.</summary>
    // orig: sub_8150E exe 0x7911E (record words +0 target, +2 source, +4 descriptor, +6 mask, +8 damage, +10 distance, bytes +12 level, +13
    // allegiance)
    public void EnqueueCore(short target, short source, short descriptor, ushort mask, ushort damage, short distance, byte level, byte allegiance)
    {
        if (!Push(source))
        {
            return;
        }
        var record = Slot(_deferredTop);
        BinaryPrimitives.WriteInt16LittleEndian(record, target);
        BinaryPrimitives.WriteInt16LittleEndian(record[2..], source);
        BinaryPrimitives.WriteInt16LittleEndian(record[4..], descriptor);
        BinaryPrimitives.WriteUInt16LittleEndian(record[6..], mask);
        BinaryPrimitives.WriteUInt16LittleEndian(record[8..], damage);
        BinaryPrimitives.WriteInt16LittleEndian(record[10..], distance);
        record[12] = level;
        record[13] = allegiance;
    }

    /// <summary>Queues descriptor 191 at level 6 with the actor as target and source.</summary>
    // orig: sub_8317A exe 0x7AD8A: sub_814C2(actor, actor, 191, 6)
    public void QueueSelfCast(short target) => EnqueueCast(target, target, OverflowDescriptor, QueuedLevel);

    /// <summary>Queues descriptor 192 (the core returns at once for it) at level 6.</summary>
    // orig: sub_83190 exe 0x7ADA0: sub_814C2(target, source, 192, 6)
    public void QueueNullCast(short target, short source) => EnqueueCast(target, source, NullDescriptor, QueuedLevel);

    /// <summary>Queues a cast of a descriptor when the source has the trait <paramref name="kind"/>, at the source's highest level.</summary>
    // orig: sub_82D97 exe 0x7A9A7: sub_84C50(source, kind), then sub_814C2(target, source, descriptor, sub_687BF(source))
    public void EnqueueIfTrait(short target, short source, int kind, short descriptor)
    {
        if (World.Rules.Trait(source, (byte)kind))
        {
            EnqueueCast(target, source, descriptor, (byte)CombatStats.HighestLevel(World.Objects, source));
        }
    }

    /// <summary>Runs the deferred stack (last in, first out).</summary>
    // orig: sub_813EA exe 0x78FFA: while the top is not below 0, read the top record, call by its tag (0 sub_7D86B through 428F:0084 at the
    // target's position, 1 the engine body sub_81009 on the record's damage word), then decrement the top
    public void DrainDeferred()
    {
        while (_deferredTop > -1)
        {
            var slot = _deferredTop;
            var record = Slot(slot);
            var target = BinaryPrimitives.ReadInt16LittleEndian(record);
            var source = BinaryPrimitives.ReadInt16LittleEndian(record[2..]);
            var descriptor = BinaryPrimitives.ReadInt16LittleEndian(record[4..]);
            var level = record[12];
            var (x, y) = World.Actors.CachedPosition(target);
            switch (_deferredTags[slot])
            {
                case 0:
                    // orig: 428F:0084 is sub_7D86B, the cast without its drain (this loop drains what the cast pushes)
                    DirectCastBody(source, target, descriptor, level, x, y, x, y, null, 1);
                    break;
                case 1:
                    var mask = BinaryPrimitives.ReadUInt16LittleEndian(record[6..]);
                    var damage = BinaryPrimitives.ReadUInt16LittleEndian(record[8..]);
                    var distance = BinaryPrimitives.ReadInt16LittleEndian(record[10..]);
                    var allegiance = record[13];
                    var hit = new PowerHit(target, source, descriptor, mask, (ushort)(damage << 1), 0, 0, distance, 99, level, allegiance);
                    Resolve(hit, ref damage);
                    BinaryPrimitives.WriteUInt16LittleEndian(DeferredSlot(slot)[8..], damage);
                    break;
            }
            _deferredTop--;
        }
    }

    private Span<byte> Slot(int slot) => _deferredRecords.AsSpan(slot * DeferredRecordSize, DeferredRecordSize);

    private Span<byte> DeferredSlot(int slot) => Slot(slot);

    // orig: the overflow test of sub_814C2 / sub_8150E: a full stack calls sub_8317A, which calls sub_814C2 again
    // DIVERGENCE: the two functions recurse into each other without end on a full stack (the original runs the DOS stack out); a fault here
    private bool Push(short source)
    {
        if (_deferredTop >= DeferredSlots - 1)
        {
            throw new ScriptFatalException($"The deferred power stack overflows (source {source}); the original recurses until its stack is gone.");
        }
        _deferredTop++;
        return true;
    }
}
