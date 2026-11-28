using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Regions;

namespace DarkSun.Core.Tests;

/// <summary>The region master's list cleanup and the transfer archive.</summary>
public sealed class TravelRtransTests
{
    private static TriggerRegistration Key(short key, bool persistent) => new(1, 2, key, (short)0, (byte)0, (byte)0, (byte)0, persistent);

    private static List<int> Keys(TriggerTable table, TriggerList list)
    {
        var keys = new List<int>();
        for (int node = table.Head(list); node != TriggerTable.End; node = table.Next(node))
        {
            keys.Add(System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(table.Node(node)[4..]));
        }
        return keys;
    }

    [Fact]
    public void TheMasterEmptiesTheSpatialListsAndKeepsPersistentRegistrations()
    {
        var table = new TriggerTable(GameWorld.TriggerCapacity);
        table.InsertTile(TriggerList.MoveTile, new TriggerRegistration(1, 3, 4, 5, (byte)0, (byte)0, (byte)0, false));
        table.InsertBox(TriggerList.MoveBox, new TriggerRegistration(1, 3, 6, 7, (byte)2, (byte)2, (byte)0, false));
        table.Insert(TriggerList.Talk, Key(10, persistent: false));
        table.Insert(TriggerList.Talk, Key(20, persistent: true));
        table.Insert(TriggerList.Talk, Key(30, persistent: false));
        table.InsertTwoKey(TriggerList.UseWith, new TriggerRegistration(1, 3, 1, 2, (byte)0, (byte)0, (byte)0, true));
        table.InsertTwoKey(TriggerList.UseWith, new TriggerRegistration(1, 3, 3, 4, (byte)0, (byte)0, (byte)0, false));
        var free = table.FreeHead;
        table.Empty(TriggerList.MoveTile);
        table.Empty(TriggerList.MoveBox);
        table.FlushNonPersistent(TriggerList.Talk);
        table.FlushNonPersistentTwoKey(TriggerList.UseWith);
        Assert.Equal(TriggerTable.End, table.Head(TriggerList.MoveTile));
        Assert.Equal(TriggerTable.End, table.Head(TriggerList.MoveBox));
        Assert.Equal([20], Keys(table, TriggerList.Talk));
        Assert.Equal([1], Keys(table, TriggerList.UseWith));
        // the freed nodes are back on the free list, the last freed first
        Assert.NotEqual(free, table.FreeHead);
        var count = 0;
        for (int node = table.FreeHead; node != TriggerTable.End; node = table.Next(node))
        {
            count++;
        }
        Assert.Equal(GameWorld.TriggerCapacity - 2, count);
    }

    [Fact]
    public void TheArchiveKeepsTheActorChunkGlobalAndTheGraphPerRegion()
    {
        var archive = new TransferArchive();
        archive.Put(TransferArchive.Actor, 7, 1, [1]);
        archive.Put(TransferArchive.Graph, 7, 1, [2]);
        archive.Put(TransferArchive.Graph, 8, 1, [3]);
        Assert.Equal([1], archive.Get(TransferArchive.Actor, 99, 1));
        Assert.Equal([2], archive.Get(TransferArchive.Graph, 7, 1));
        Assert.Equal([3], archive.Get(TransferArchive.Graph, 8, 1));
        archive.Delete(TransferArchive.Graph, 7, 1);
        Assert.Null(archive.Get(TransferArchive.Graph, 7, 1));
    }
}
