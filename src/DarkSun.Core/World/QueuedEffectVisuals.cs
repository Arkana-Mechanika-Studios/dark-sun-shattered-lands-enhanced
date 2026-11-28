using System.Buffers.Binary;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Time;

namespace DarkSun.Core.World;

/// <summary>
/// The contact of actors with the effect objects in the world (a cloud, a wall of fire): which effect an object puts on the actors in reach, the
/// queue of effect visuals an actor shows while it stands in one, and what one visual does when it starts or ends.
/// </summary>
// orig: overlay 179: sub_7E7CD exe 0x7607D (mechanical asm), sub_7E21A exe 0x75ACA (an effect object's pass), sub_7E49E exe 0x75D4E (an actor's
// pass; both mechanical asm); the queue is QueuedEffectPool (sub_7E9DB add, sub_7EA7B find, sub_7EAE7 hold back, sub_7E709 release), the effect rows
// 3C81:0000 + 18 * kind (PowerGateTables), the actor records DS:6694 + 32 * handle (ActorTable) and the visible objects DS:6690 (VisibleObjects);
// tests: QueuedEffectVisualsTests
// DIVERGENCE: nothing in the C# world calls these yet: ITimeHost.QueuedEffectEvent / QueuedEffectVisual (World/Time) and CombatLinks.Awareness
// (World/Combat) still refuse or do nothing; QueuedEffectTimeHost is the host that routes them here
public sealed class QueuedEffectVisuals(GameWorld world)
{
    // the actor record's fields (DS:6694 + 32 * handle + n)
    private const int SizeLeft = 7;
    private const int SizeTop = 8;
    private const int SizeLift = 13;
    private const int EffectKind = 14;
    private const int HalfWidth = 18;
    private const int HalfHeight = 19;
    private const int Strength = 20;

    // the visible object record's fields
    private const int ObjectX = 0;
    private const int ObjectY = 2;
    private const int ObjectOwner = 6;

    private const int AllCreatures = 7;
    private const int KindsKept = 0xFF;
    private const int PoolRecordSize = QueuedEffectPool.RecordSize;
    private const int HeldBackOffset = 0xFE;

    /// <summary>The periodic self application a visual starts (target, power, level, allegiance): the power engine's by default.</summary>
    // a seam for hosts and tests that run a visual without the whole power engine; the default is PeriodicSelfApplication.Apply (sub_7E8C5)
    public Action<short, short, byte, byte> SelfApplication { get; set; } =
        (target, power, level, allegiance) => PeriodicSelfApplication.Apply(world, target, power, level, allegiance);

    /// <summary>What an effect visual does.</summary>
    public enum ShowMode : sbyte
    {
        /// <summary>The effect starts: the periodic self application runs.</summary>
        Start = 0,

        /// <summary>The effect is met again: it runs once more unless its class is a one-time one.</summary>
        Again = 1,

        /// <summary>The effect ends: the effects that carry its descriptor are removed.</summary>
        End = 2,
    }

    /// <summary>
    /// Does what an effect visual's row says for an actor: starts it (the periodic self application of the row's power), runs it again (the same
    /// unless the row's class makes it a one-time effect) or ends it (removes the effects that carry the power).
    /// </summary>
    /// <param name="owner">the actor</param>
    /// <param name="kind">the effect visual row</param>
    /// <param name="level">the level the power runs at</param>
    /// <param name="allegiance">the source's allegiance passed on</param>
    /// <param name="mode">what to do</param>
    /// <param name="flag">the caller's flag word</param>
    // orig: sub_7E7CD exe 0x7607D (owner, kind, level, allegiance, mode, flag): kind 0xFF and -1 do nothing; a row whose byte 2 low nibble (the class)
    // is 0 does nothing; mode 0 calls sub_7E8C5 (PeriodicSelfApplication.Apply) with the row's word 0 (the power); mode 1: class 1 does nothing, class 2
    // does nothing while the flag is set, class 3 does nothing while it is clear, otherwise sub_7E950 (the same call as sub_7E8C5); mode 2 calls
    // sub_7E96A (EffectListOperations.RemoveByParameter) with the power; any other mode does nothing
    // C: the kind is a signed word, the mode a signed byte, the level and allegiance bytes
    // DIVERGENCE: a kind below -1 indexes the row table by a wrapped 16-bit product in the original; here it does nothing
    public void Show(short owner, int kind, byte level, byte allegiance, sbyte mode, int flag)
    {
        if (kind is < 0 or >= KindsKept)
        {
            return;
        }
        var tables = world.Powers.GateTables ?? throw new ScriptUnsupportedException("The power gate tables are not loaded.");
        var cls = tables.VisualByte(kind, 2) & 0xF;
        if (cls == 0)
        {
            return;
        }
        var power = (short)(tables.VisualByte(kind, 0) | tables.VisualByte(kind, 1) << 8);
        switch ((ShowMode)mode)
        {
            case ShowMode.Start:
                SelfApplication(owner, power, level, allegiance);
                break;
            case ShowMode.Again:
                if (cls == 1 || (flag != 0 ? cls == 2 : cls == 3))
                {
                    return;
                }
                SelfApplication(owner, power, level, allegiance);
                break;
            case ShowMode.End:
                EffectListOperations.RemoveByParameter(world.Effects ?? throw NoEffects(), owner, power);
                break;
        }
    }

    /// <summary>
    /// An actor's pass over the effect objects in reach: the effects it was showing are held back, each effect object in reach either starts its
    /// visual (when the actor shows none of that kind) or takes its held-back one up again, and the effects still held back are released.
    /// </summary>
    /// <param name="actor">the actor</param>
    /// <param name="flag">the caller's flag word (the timed event passes 0)</param>
    // orig: sub_7E49E exe 0x75D4E (actor, flag): sub_7EAE7 (HoldBack); the actor's box (position +9 / +11 by half sizes +18 / +19) goes to the view
    // service 1DF3:0443 (VisibleObjects.InView), which leaves its range in DS:57CA (start) and DS:57C8 (end); for each visible record of the range
    // whose owner is not below 0 and whose actor record byte +14 (the effect kind) is not 0, the distance sub_2CE86 from the actor to the object's
    // centre is compared with the smaller of the object's half sizes over 2 (asm: cmp hw, hh; jge picks hh, else hw: a minimum) plus the actor's half width over 2; in reach, sub_7EA7B finds the kind in
    // the pool: not there, sub_7E7CD (actor, kind - 1, strength & 0x1F, strength >> 5 & 7, mode 0, flag) and sub_7E9DB add it; held back (a negative
    // kind byte), the byte becomes 0xFE - byte and sub_7E7CD runs with mode 1; at the end sub_7E709 (QueuedEffectPool.Release) with the flag
    // C: the sizes and offsets are signed bytes, the divisions by 2 truncate toward zero, the sums are 16-bit
    // the range's start DS:57CA is VisibleObjects.ScanStart (set by InView), its end DS:57C8 is VisibleObjects.ScanCursor
    public void Contact(short actor, int flag)
    {
        Pool.HoldBack(actor);
        var self = world.Actors.RecordBytes(actor);
        var (x, y) = world.Actors.CachedPosition(actor);
        int halfWidth = (sbyte)self[HalfWidth], halfHeight = (sbyte)self[HalfHeight];
        var visible = world.Resolver.Visible;
        var (start, end, _, _) = visible.InView((short)(x - halfWidth), (short)(y - halfHeight), (short)(x + halfWidth), (short)(y + halfHeight));
        visible.ScanCursor = (short)end;
        for (var index = start; index < end; index++)
        {
            var owner = visible.Owner(index);
            if (owner < 0)
            {
                continue;
            }
            var effect = world.Actors.RecordBytes(owner);
            var kind = (sbyte)effect[EffectKind] - 1;
            if (kind == -1)
            {
                continue;
            }
            var record = visible.Records.Slice(index * VisibleObjects.RecordSize, VisibleObjects.RecordSize);
            var reach = Math.Min((sbyte)effect[HalfWidth], (sbyte)effect[HalfHeight]) / 2;
            if (!InReach(self, x, y, effect, record, reach))
            {
                continue;
            }
            var found = Pool.Find(actor, (byte)kind);
            if (found == -1)
            {
                Show(actor, kind, Level(effect), Allegiance(effect), (sbyte)ShowMode.Start, flag);
                Pool.Add(actor, (byte)kind);
            }
            else if (Pool.Kind(found) < 0)
            {
                Unhold(found);
                Show(actor, kind, Level(effect), Allegiance(effect), (sbyte)ShowMode.Again, flag);
            }
        }
        Pool.Release(actor, flag, new QueuedEffectTimeHost(this, NullTimeHost.Instance));
    }

    /// <summary>
    /// The pass of one effect object over the creatures in reach: for each creature whose distance from the object's centre is within reach, either
    /// a timed event is queued (the creature's pass runs on the next tick) or, when the creature shows no effect of the kind yet, the visual starts
    /// and is queued. Returns whether any visual was started.
    /// </summary>
    /// <param name="index">the effect object's visible record</param>
    /// <param name="timed">queue an event instead of starting the visual</param>
    // orig: sub_7E21A exe 0x75ACA (index, flag): the record's owner below 0, or an actor record byte +14 of 0, gives 0; the object's box (the position
    // by its half sizes +18 / +19) goes to the collector 41BE:00D4 (AreaCollectors.Rectangle, sub_63F89) with the allegiance mask 7 and no sight test;
    // each creature found whose distance (sub_2CE86) from the object's centre is below the object's reach plus its own half width over 2 gets, with
    // the flag, the event sub_3287D (queue 1, due the tick clock over its divisor + 1, kind 5, payload the creature) or, without it, when sub_7EA7B
    // finds no record of the kind, sub_7E7CD (creature, kind - 1, strength & 0x1F, strength >> 5 & 7, mode 0, flag 0) and sub_7E9DB, and the result is 1
    // C: the sizes and offsets are signed bytes, the divisions by 2 truncate toward zero, the sums are 16-bit
    public bool ContactPass(int index, bool timed)
    {
        var visible = world.Resolver.Visible;
        var record = visible.Records.Slice(index * VisibleObjects.RecordSize, VisibleObjects.RecordSize);
        var owner = BinaryPrimitives.ReadInt16LittleEndian(record[ObjectOwner..]);
        if (owner < 0)
        {
            return false;
        }
        var effect = world.Actors.RecordBytes(owner);
        var kind = (sbyte)effect[EffectKind] - 1;
        if (kind == -1)
        {
            return false;
        }
        int halfWidth = (sbyte)effect[HalfWidth], halfHeight = (sbyte)effect[HalfHeight];
        int x = BinaryPrimitives.ReadInt16LittleEndian(record), y = BinaryPrimitives.ReadInt16LittleEndian(record[ObjectY..]);
        var left = (short)(x - halfWidth);
        var top = (short)(y - halfHeight);
        var reach = Math.Min(halfWidth, halfHeight) / 2;
        var found = world.Areas.Rectangle(left, top, (short)(left + halfWidth * 2), (short)(top + halfHeight * 2), sight: false, AllCreatures);
        var started = false;
        foreach (var (handle, _) in found)
        {
            var creature = world.Actors.RecordBytes(handle);
            var (cx, cy) = world.Actors.CachedPosition(handle);
            var (centreX, centreY) = Centre(effect, record);
            if (world.Areas.PixelDistance(cx, cy, centreX, centreY) >= reach + (sbyte)creature[HalfWidth] / 2)
            {
                continue;
            }
            if (timed)
            {
                world.Time.Queue.Insert(1, world.Time.DividedClock(1) + 1, (sbyte)TimedEventQueue.KindQueuedEffect,
                    [(byte)handle, (byte)(handle >> 8)]);
            }
            else if (Pool.Find((short)handle, (byte)kind) == -1)
            {
                Show((short)handle, kind, Level(effect), Allegiance(effect), (sbyte)ShowMode.Start, 0);
                Pool.Add((short)handle, (byte)kind);
                started = true;
            }
        }
        return started;
    }

    // the effect object's centre: its position less the record's offsets (+7, +8, +13) plus half its sizes
    private static (short X, short Y) Centre(ReadOnlySpan<byte> effect, ReadOnlySpan<byte> record)
    {
        int x = BinaryPrimitives.ReadInt16LittleEndian(record[ObjectX..]), y = BinaryPrimitives.ReadInt16LittleEndian(record[ObjectY..]);
        return ((short)(x - (sbyte)effect[SizeLeft] + (sbyte)effect[HalfWidth] / 2),
            (short)(y - (sbyte)effect[SizeTop] - (sbyte)effect[SizeLift] + (sbyte)effect[HalfHeight] / 2));
    }

    // whether the object's centre is within the effect's reach of the actor
    private bool InReach(ReadOnlySpan<byte> self, ushort x, ushort y, ReadOnlySpan<byte> effect, ReadOnlySpan<byte> record, int reach)
    {
        var (centreX, centreY) = Centre(effect, record);
        return world.Areas.PixelDistance(x, y, centreX, centreY) < reach + (sbyte)self[HalfWidth] / 2;
    }

    // the queue of effect visuals; read each time, as Unhold replaces it
    private QueuedEffectPool Pool => world.Time.Pool;

    private static byte Level(ReadOnlySpan<byte> effect) => (byte)(effect[Strength] & 0x1F);

    private static byte Allegiance(ReadOnlySpan<byte> effect) => (byte)(effect[Strength] >> 5 & 7);

    // the held-back kind byte (-(kind + 2)) takes its kind back: neg al; add al, 0xFE
    // DIVERGENCE: QueuedEffectPool has no way to write one record's kind, so the pool is replaced by a copy with the byte changed
    private void Unhold(int index)
    {
        var pool = world.Time.Pool;
        var block = pool.ToBlock();
        block[index * PoolRecordSize + 2] = (byte)(HeldBackOffset - block[index * PoolRecordSize + 2]);
        world.Time.Pool = new QueuedEffectPool(block, pool.Count);
    }

    private static ScriptUnsupportedException NoEffects() => new("The world holds no effect list.");
}
