using System.Buffers.Binary;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

public sealed class TriggerTableTests
{
    private static TriggerRegistration Key(short key, ushort entry = 1, short chunk = 2) => new(entry, chunk, key, 0, 0, 0, 0, false);

    private static List<int> Walk(TriggerTable table, TriggerList list)
    {
        var nodes = new List<int>();
        for (int node = table.Head(list); node != TriggerTable.End; node = table.Next(node))
        {
            nodes.Add(node);
        }
        return nodes;
    }

    private static short KeyOf(TriggerTable table, int node) => BinaryPrimitives.ReadInt16LittleEndian(table.Node(node)[4..]);

    [Fact]
    public void OneKeyTriggersKeepAscendingOrderAndAnEqualKeyIsReplacedInPlace()
    {
        var table = new TriggerTable(8);
        table.Insert(TriggerList.Attack, Key(5));
        table.Insert(TriggerList.Attack, Key(-3));
        table.Insert(TriggerList.Attack, Key(9));
        Assert.Equal([-3, 5, 9], Walk(table, TriggerList.Attack).Select(n => (int)KeyOf(table, n)));
        var five = table.MatchKey(TriggerList.Attack, 5);
        table.Insert(TriggerList.Attack, Key(5, entry: 77, chunk: 8));
        Assert.Equal(five, table.MatchKey(TriggerList.Attack, 5));         // the same node, rewritten
        Assert.Equal(((short)8, (ushort)77), table.Script(five));
        Assert.Equal(3, Walk(table, TriggerList.Attack).Count);
        Assert.Equal(TriggerTable.End, table.MatchKey(TriggerList.Talk, 5)); // lists are separate
    }

    [Fact]
    public void NodesComeFromTheFreeListAndAFullPoolLinksNothing()
    {
        var table = new TriggerTable(2);
        table.Insert(TriggerList.Look, Key(1));
        table.Insert(TriggerList.Look, Key(2));
        Assert.Equal(TriggerTable.End, table.FreeHead);
        table.Insert(TriggerList.Look, Key(0));                         // nothing to link: the new trigger overwrites
        Assert.Equal([0, 2], Walk(table, TriggerList.Look).Select(n => (int)KeyOf(table, n)));   // the node it stopped at
        table.Insert(TriggerList.Talk, Key(4));                         // an empty list stays empty
        Assert.Equal(TriggerTable.End, table.Head(TriggerList.Talk));
    }

    [Fact]
    public void PersistenceIsTheByteAfterTheKey()
    {
        var table = new TriggerTable(2);
        table.Insert(TriggerList.Use, Key(7) with { Persistent = true });
        Assert.Equal(1, table.Node(table.Head(TriggerList.Use))[6]);
    }

    [Fact]
    public void UseWithTriggersAlwaysLinkAndMatchEitherOrder()
    {
        var table = new TriggerTable(4);
        var pair = new TriggerRegistration(1, 2, 10, 20, 0, 0, 0, true);
        table.InsertTwoKey(TriggerList.UseWith, pair);
        table.InsertTwoKey(TriggerList.UseWith, pair);                  // no replacing: a second node
        Assert.Equal(2, Walk(table, TriggerList.UseWith).Count);
        Assert.Equal(1, table.Node(table.Head(TriggerList.UseWith))[8]);   // persistence after both keys
        Assert.NotEqual(TriggerTable.End, table.MatchPair(TriggerList.UseWith, 20, 10));
        Assert.Equal(TriggerTable.End, table.MatchPair(TriggerList.UseWith, 10, 10));
    }

    [Fact]
    public void BoxesAndTilesMatchByPositionAndPriority()
    {
        var table = new TriggerTable(4);
        table.InsertBox(TriggerList.MoveBox, new TriggerRegistration(1, 2, 10, 20, 3, 2, 1, false));
        Assert.NotEqual(TriggerTable.End, table.MatchBox(TriggerList.MoveBox, 12, 21, 1));    // inside, priority 1 >= 1
        Assert.Equal(TriggerTable.End, table.MatchBox(TriggerList.MoveBox, 13, 21, 0));       // one past the width
        Assert.Equal(TriggerTable.End, table.MatchBox(TriggerList.MoveBox, 10, 20, 2));       // priority too high
        table.InsertTile(TriggerList.MoveTile, new TriggerRegistration(1, 2, 5, 6, 0, 0, 9, false));
        var tile = table.Head(TriggerList.MoveTile);
        Assert.Equal(9, table.Node(tile)[8]);                                                 // the priority lands at +8
        Assert.Equal(0, table.Node(tile)[10]);                                                // and +10 keeps the node's byte
        Assert.NotEqual(TriggerTable.End, table.MatchTile(TriggerList.MoveTile, 5, 6, 0));
        Assert.Equal(TriggerTable.End, table.MatchTile(TriggerList.MoveTile, 5, 6, 1));
    }
}
