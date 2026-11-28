using System.Buffers.Binary;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// Creates a visible actor: builds the record, sets its place in the world, sorts its visible record into the list and, for a
/// creature with records, marks the tiles it stands on and announces it.
/// </summary>
// orig: actor_create sub_2E48A exe 0x2388A (named symbolic assembly), the sprite origin recalculation sub_31885 exe 0x26C85
// (matched) and the sort sub_256E4 exe 0x1AAE4; the maintainers' notes (not published);
// tests: ActorCreationReplayTests
public sealed class ActorCreation(ActorBuilder builder, ActorTable actors, VisibleObjects visible, ObjectStore store,
    TileOccupancy occupancy, WorldRegisters registers, IReclaimer reclaimer, IArrivalEvents arrival)
{
    private const int Failed = -1;

    /// <summary>What the region does when a creature appears; a host that runs scripts replaces the default so the arrival's tile event fires.</summary>
    // orig: sub_2E48A's calls to the tile callbacks and the awareness list (sub_13BA1 exe 0x8FA1, sub_7E49E); see <see cref="ScriptArrivalEvents"/>
    public IArrivalEvents Arrival { get; set; } = arrival;

    private const byte OccupiedFlags = 0x48;
    private const byte ClassMask = 7;
    private const int SpriteOriginFlag = 8;
    private const int ArrivalFlag = ActorBuilder.WithRecords;

    /// <summary>The actor builder this creation uses (exe 0x24487), which a restored bank rebuilds its actors with.</summary>
    public ActorBuilder Builder => builder;

    /// <summary>
    /// Creates an actor of a template at a position. With flag 8 the position is the sprite's origin (the actor's anchors and
    /// height are added to find its place); otherwise it is the place itself (an item is moved to where items rest). Returns
    /// the actor's handle, or -1 when the visible list is full (after dropping what can be dropped) or the build fails.
    /// </summary>
    /// <param name="handle">-1 for the next free actor handle</param>
    /// <param name="placementClass">decides what may be dropped for room; its low three bits are the visible record's class</param>
    /// <param name="flags">the build flags (4: with the creature's records; 8: position is the sprite's origin)</param>
    // orig: sub_2E48A exe 0x2388A
    // DIVERGENCE: the region's tile callbacks and the awareness list behind <see cref="IArrivalEvents"/> are not ported
    public int Create(int template, int handle, int x, int y, int z, int placementClass, int flags)
    {
        if ((ushort)visible.Count >= VisibleObjects.Capacity)
        {
            reclaimer.DropVisible((byte)placementClass, 0, 1);
            if ((ushort)visible.Count >= VisibleObjects.Capacity)
            {
                return Failed;
            }
        }
        var visibleFlags = (byte)((placementClass & ClassMask) + OccupiedFlags);
        var created = (short)builder.Build(template, visible.Count, handle, visibleFlags & ClassMask, flags);
        if (created == Failed)
        {
            return Failed;
        }
        var record = actors.RecordBytes(created);
        ushort placedX;
        ushort placedY;
        if ((flags & SpriteOriginFlag) != 0)
        {
            placedX = unchecked((ushort)(x + (sbyte)record[ActorRecordLayout.AnchorX]));
            placedY = unchecked((ushort)(y + (sbyte)record[ActorRecordLayout.AnchorY] + (sbyte)z));
        }
        else
        {
            var (at, to) = store.Entry(created).Kind == ObjectKind.Item ? ItemRestPosition.Find(visible, x, y) : (x, y);
            (placedX, placedY) = (unchecked((ushort)at), unchecked((ushort)to));
        }
        var height = (sbyte)z;
        visible.Count++;
        BinaryPrimitives.WriteUInt16LittleEndian(record[ActorRecordLayout.CachedX..], placedX);
        BinaryPrimitives.WriteUInt16LittleEndian(record[ActorRecordLayout.CachedY..], placedY);
        record[ActorRecordLayout.Height] = (byte)height;
        RecalculateSpriteOrigin(record);
        var index = visible.Place(actors.VisibleIndex(created), new VisibleRecord(placedX, placedY, height, visibleFlags, created),
            visible.Count, actors);
        actors.SetVisibleIndex(created, (short)index);
        if ((flags & ArrivalFlag) != 0 && store.Entry(created).Kind == ObjectKind.Combatant)
        {
            var (tileX, tileY) = (placedX >> 4, placedY >> 4);
            occupancy.Occupy(created, tileX, tileY);
            registers.EventActor = created;
            var partyClass = created < PartyRoster.FirstNonPartyHandle ? (registers.SelectedActor == created ? 0 : 1) : 2;
            Arrival.TileEntered(created, tileX, tileY, partyClass);
            Arrival.Introduced(created);
        }
        return created;
    }

    /// <summary>The sprite's origin: the place less the anchors, and for y the height as well.</summary>
    // orig: sub_31885 exe 0x26C85 matched
    internal static void RecalculateSpriteOrigin(Span<byte> record)
    {
        var x = BinaryPrimitives.ReadUInt16LittleEndian(record[ActorRecordLayout.CachedX..]);
        var y = BinaryPrimitives.ReadUInt16LittleEndian(record[ActorRecordLayout.CachedY..]);
        BinaryPrimitives.WriteInt16LittleEndian(record[ActorRecordLayout.SpriteX..], unchecked((short)(x - (sbyte)record[ActorRecordLayout.AnchorX])));
        BinaryPrimitives.WriteInt16LittleEndian(record[ActorRecordLayout.SpriteY..],
            unchecked((short)(y - (sbyte)record[ActorRecordLayout.AnchorY] - (sbyte)record[ActorRecordLayout.Height])));
    }
}
