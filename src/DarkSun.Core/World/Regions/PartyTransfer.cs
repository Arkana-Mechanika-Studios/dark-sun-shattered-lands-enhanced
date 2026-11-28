using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Regions;

/// <summary>
/// How actors cross from one region into the next: the party is written into the working archive before the old region is saved (the actor's
/// record and its graph of records), removed from the world, and read back after the new region is built; a single actor sent to another region
/// waits in the destination's list until the party arrives there.
/// </summary>
// orig: outgoing party sub_7287E exe 0x6930E, incoming sub_72D40 exe 0x697D0 (load_teleport), single actor sub_72C33 exe 0x696C3, the graph writer (GraphBlob),
// the record chunk writer sub_72138 exe 0x68BC8 and reader sub_72198 exe 0x68C28, the class of an object by its
// contents sub_2C76C exe 0x21B6C; tests: TravelRtransTests
// orig: sub_71C55 exe 0x686E5 (mapped by the gap audit: this reproduces it)
// orig: sub_72138 exe 0x68BC8 (mapped by the gap audit: this reproduces it)
// orig: sub_72198 exe 0x68C28 (mapped by the gap audit: this reproduces it)
public sealed class PartyTransfer(GameWorld world, TransferArchive archive)
{
    private const int FirstTransferChunk = 5;
    private const byte Occupied = 0x40;
    private const int MaxVisible = 0x4E2;
    private const int ReferenceField = 5;
    private const int LargestClass = 7;

    private ObjectGraphs? _graphs;
    private RecordPools? _pools;
    private RdffInstantiator? _instantiator;
    private readonly StashResources _stash = new(archive);

    private RecordPools Pools => _pools ??= new RecordPools(world.Objects);

    private ObjectGraphs Graphs => _graphs ??= new ObjectGraphs(world.Objects, world.Resolver.FreeLists, Pools);

    private RdffInstantiator Instantiator => _instantiator ??= new RdffInstantiator(world.Objects, world.Resolver.FreeLists, Pools, Graphs,
        new ItemSlots(Pools, Graphs), _stash, NoReclaimer.Instance, world.Paths);

    /// <summary>Reads the graph chunks of a region as RDFF resources.</summary>
    private sealed class StashResources(TransferArchive archive) : IResourceSource
    {
        public int Region { get; set; }

        public byte[]? Read(ResourceKind kind, int resource) => kind == ResourceKind.Records ? archive.Get(TransferArchive.Graph, Region, resource) : null;
    }

    /// <summary>
    /// Writes the party out before the old region is saved: each member that has a visible object gets the destination's tile as its place (the
    /// selected member, or every member when followers are placed), loses its animation slot, is written into the archive and is removed from the world.
    /// </summary>
    // orig: sub_7287E exe 0x6930E (region, tileX, tileY); DS:2FBC is cleared during the writes and set again at the end (what reads it is not traced)
    public bool Outgoing(int region, int tileX, int tileY)
    {
        var actors = world.Actors;
        var visible = world.Resolver.Visible;
        var saved = new (ushort X, ushort Y)[PartyRoster.Size];
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (actors.VisibleIndex(member) == -1)
            {
                continue;
            }
            saved[member] = actors.CachedPosition(member);
            if (world.Registers.SelectedActor == member || world.PlaceFollowers)
            {
                actors.SetCachedPosition(member, (ushort)((tileX << 4) + 8), (ushort)((tileY << 4) + 8));
            }
            if (actors.Animation(member) >= 0 && world.Engine.Animations.Cache is { } cache)
            {
                actors.SetAnimation(member, (short)-cache.Resource(actors.Animation(member)));
                var at = actors.VisibleIndex(member);
                var record = visible.Get(at);
                visible.Set(at, record with { Flags = (byte)(record.Flags & ~Occupied) });
            }
            WriteGraph(member, region, member + 1);
            archive.Put(TransferArchive.Actor, 0, member + 1, actors.RecordBytes(member).ToArray());
        }
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (actors.VisibleIndex(member) == -1)
            {
                continue;
            }
            actors.SetCachedPosition(member, saved[member].X, saved[member].Y);
            world.Removal.Remove(actors.VisibleIndex(member), 0, 0);
        }
        return true;
    }

    /// <summary>
    /// Brings the party and the actors waiting in the region into the world: each record is read back, given a visible object at its place and its
    /// graph built again. True when a party member came.
    /// </summary>
    // orig: sub_72D40 exe 0x697D0 (load_teleport): a waiting actor's handle is sub_2A137; when none is free, sub_2EEAC(5, 1, 0) (VisibleDropper: the visible
    // objects of class 5 or less, at any distance) and sub_2A137 again
    // DIVERGENCE: the messages the original ends the program with are fatal errors
    public bool Incoming(int region)
    {
        const int CrowdedClass = 5;
        var actors = world.Actors;
        var visible = world.Resolver.Visible;
        var waiting = Waiting(region);
        var partyLoaded = false;
        _stash.Region = region;
        for (var chunk = 0; chunk < waiting + PartyRoster.Size; chunk++)
        {
            var handle = chunk;
            if (chunk >= PartyRoster.Size)
            {
                handle = world.Resolver.FreeLists.Pop(CatalogList.Actors);
                if (handle == ObjectStore.NoObject)
                {
                    new VisibleDropper(world).DropVisible(CrowdedClass, 1, 0);
                    handle = world.Resolver.FreeLists.Pop(CatalogList.Actors);
                }
                if (handle == ObjectStore.NoObject)
                {
                    return false;
                }
            }
            var placed = false;
            if (archive.Get(TransferArchive.Actor, 0, chunk + 1) is { } bytes)
            {
                bytes.CopyTo(actors.RecordBytes(handle));
                if (actors.VisibleIndex(handle) != -1)
                {
                    var record = actors.RecordBytes(handle);
                    BinaryPrimitives.WriteInt16LittleEndian(record[ActorRecordLayout.BitmapIndex..], -1);
                    var index = Add(handle);
                    if (index < 0)
                    {
                        if (chunk < PartyRoster.Size)
                        {
                            throw new ScriptFatalException("The party cannot be given a visible object in the new region.");
                        }
                    }
                    else
                    {
                        if (Instantiator.Instantiate(handle, chunk + 1, -1) == RdffInstantiator.Unreadable)
                        {
                            throw new ScriptFatalException("The graph of a transferred actor is missing from the working archive.");
                        }
                        var shown = visible.Get(index);
                        visible.Set(index, shown with { Flags = (byte)(ClassOf(handle) + VisibleObjects.InUse) });
                        if (handle < PartyRoster.Size)
                        {
                            world.Paths.SetDirection(chunk, PathTable.NoDirection);
                            world.Orders.Prepend(chunk);
                            partyLoaded = true;
                        }
                        placed = true;
                    }
                }
            }
            if (!placed && handle >= PartyRoster.Size)
            {
                world.Resolver.Release(handle);
            }
        }
        archive.Delete(TransferArchive.Waiting, region, 0);
        return partyLoaded;
    }

    /// <summary>
    /// Sends one actor to another region: its place there is recorded, it is written into the archive after the actors already waiting and
    /// removed from the world.
    /// </summary>
    // orig: sub_72C33 exe 0x696C3 (actor, region, pixelX, pixelY)
    public bool Send(int actor, int region, int pixelX, int pixelY)
    {
        var waiting = Waiting(region);
        world.Actors.SetCachedPosition(actor, (ushort)pixelX, (ushort)pixelY);
        WriteGraph(actor, region, waiting + FirstTransferChunk);
        archive.Put(TransferArchive.Actor, 0, waiting + FirstTransferChunk, world.Actors.RecordBytes(actor).ToArray());
        var count = new byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(count, (short)(waiting + 1));
        archive.Put(TransferArchive.Waiting, region, 0, count);
        world.Removal.Remove(world.Actors.VisibleIndex(actor), 1, 0);
        return true;
    }

    private int Waiting(int region) => archive.Get(TransferArchive.Waiting, region, 0) is { Length: >= 2 } count ? BinaryPrimitives.ReadInt16LittleEndian(count) : 0;

    // orig: sub_2E40B exe 0x2380B (actor, x, y, height, flags 0): the visible record of an existing actor at its cached place
    private int Add(int actor)
    {
        var visible = world.Resolver.Visible;
        if ((ushort)visible.Count >= MaxVisible)
        {
            return -1;
        }
        var record = world.Actors.RecordBytes(actor);
        var (x, y) = world.Actors.CachedPosition(actor);
        ActorCreation.RecalculateSpriteOrigin(record);
        var index = visible.Add(new VisibleRecord(x, y, (sbyte)record[ActorRecordLayout.Height], VisibleObjects.InUse, (short)actor), world.Actors);
        world.Actors.SetVisibleIndex(actor, (short)index);
        return index;
    }

    // orig: sub_71C55 exe 0x686E5 with the graph blob (GraphBlob) as the chunk: the graph of the actor into the archive
    private void WriteGraph(int actor, int region, int id) => archive.Put(TransferArchive.Graph, region, id, GraphBlob.Build(world, Graphs, actor));

    /// <summary>The visible class an actor's contents give it: the largest of the field 5 of its graph's records, at most 7.</summary>
    // orig: sub_2C76C exe 0x21B6C
    public int ClassOf(int actor)
    {
        var entries = new byte[ObjectGraphs.BufferSize];
        var count = Graphs.Collect(actor, entries);
        var largest = 0;
        for (var i = 0; i < count; i++)
        {
            var header = entries.AsSpan(i * RdffHeader.Size, RdffHeader.Size);
            world.Objects.SetEntry(ObjectStore.ReferenceHandle, (ObjectKind)header[2], BinaryPrimitives.ReadInt16LittleEndian(header[4..]));
            largest = Math.Max(largest, world.Objects.ReadField(ObjectStore.ReferenceHandle, ReferenceField));
        }
        return Math.Min(largest, LargestClass);
    }
}
