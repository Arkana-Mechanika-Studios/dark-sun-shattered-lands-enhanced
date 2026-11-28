using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

public sealed class GameWorldTests
{
    [Theory]
    [InlineData(3, 4, 5)]          // 4 x 5 = 20 < 25 <= 5 x 6
    [InlineData(10, 0, 10)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 0, 255)]
    [InlineData(180, 180, 255)]    // 64,800 still fits a word
    [InlineData(256, 0, 999)]      // an axis over 255
    [InlineData(200, 200, 999)]    // 80,000 does not fit a word
    public void DistanceIsTheOriginalsIntegerRoot(int dx, int dy, int expected)
    {
        Assert.Equal(expected, GameWorld.Distance(100, 100, 100 + dx, 100 + dy));
        Assert.Equal(expected, GameWorld.Distance(100 + dx, 100 + dy, 100, 100));
    }

    /// <summary>Four combatants at tiles (0,0), (3,4), (6,0) and (3,4) again, external ids -10, -20, -20, -20 (at +6 of
    /// 8-byte combat records, where the party scan reads them).</summary>
    internal static (GameWorld World, WorldRegisters Names) World()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[4 * 8];
        short[] ids = [-10, -20, -20, -20];
        for (var h = 0; h < 4; h++)
        {
            catalog[h * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(h * 3 + 1), (short)h);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(h * 8 + 6), ids[h]);
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 8, 1, 1, 1]), catalog, [new byte[1], combat, null, null, null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        (int X, int Y)[] tiles = [(0, 0), (3, 4), (6, 0), (3, 4)];
        for (var h = 0; h < 4; h++)
        {
            actors.SetCachedPosition(h, (ushort)(tiles[h].X * 16 + 7), (ushort)(tiles[h].Y * 16 + 15));
        }
        var names = new WorldRegisters();
        return (new GameWorld(store, actors, names, new TriggerTable(0), new LoggedScriptWorld(_ => { })), names);
    }

    [Fact]
    public void GetRangeFindsTheNearestSelectedObjectAndNamesIt()
    {
        var (world, names) = World();
        Assert.Equal(5, world.GetRange(0, -20));                        // handles 1 and 3 tie at 5: the first stays
        Assert.Equal(1, names.Read(0x28));
        Assert.Equal(6, world.GetRange(0, 2));                          // a handle selects itself
        Assert.Equal(2, names.Read(0x28));
    }

    [Fact]
    public void NothingSelectedIsOutOfRangeAndNamesNothing()
    {
        var (world, names) = World();
        names.Write(0x28, 77);
        Assert.Equal(GameWorld.OutOfRange, world.GetRange(0, -99));     // no such external id
        Assert.Equal(GameWorld.OutOfRange, world.GetRange(1, 1));       // the source itself
        Assert.Equal(GameWorld.OutOfRange, world.GetRange(ObjectStore.NoObject, 1));
        Assert.Equal(77, names.Read(0x28));
    }

    [Fact]
    public void RequestsCountCombatantsByAllegianceAndEndTheGame()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 74] = 0;
        var types = new byte[ObjectLayout.FieldCount];
        types[74] = 0x10;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        byte[] allegiances = [1, 1, 1, 1, 1, 2, 4, 6];               // handles 0..7; 0..4 are not counted
        for (var h = 0; h < allegiances.Length; h++)
        {
            catalog[h * 3] = (byte)ObjectKind.Combatant;
            catalog[h * 3 + 1] = (byte)h;
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 1, 1, 1, 1]), catalog, [null, allegiances, null, null, null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
            new TriggerTable(0), new LoggedScriptWorld(_ => { }));
        Assert.Equal(3, world.Request(20, 0, 0, 0));                    // all of handles 5..7
        Assert.Equal(2, world.Request(20, 0, 2, 0));                    // allegiance sharing bit 2
        Assert.Equal(0, world.Request(20, 0, 1, 0));                    // bit 1 is only on handles 0..4, which are not counted
        Assert.False(world.GameOver);
        Assert.Equal(0, world.Request(19, 0, 0, 0));
        Assert.True(world.GameOver);
        // orig: Request 3 is the skill check (a negative actor never succeeds, without the tables); kind 0 and kinds above 20 return 0
        Assert.Equal(0, world.Request(3, -1, 0, 0));
        Assert.Throws<ScriptUnsupportedException>(() => world.Request(3, 0, 0, 0));   // the skill tables are not loaded
        Assert.Equal(0, world.Request(0, 5, 6, 7));
        Assert.Equal(0, world.Request(21, 5, 6, 7));
        Assert.Equal(0, world.Request(0xFFFF, 5, 6, 7));
    }

    [Fact]
    public void MapRequestsSetAndClearTheLiveMapsFlags()
    {
        var (world, _) = World();
        Assert.Equal(0, world.Request(10, 0, 3, 4));                     // no map loaded: nothing happens
        world.Map = new RegionGrid(new byte[RegionGrid.Cells]);
        world.Request(10, 0, 3, 4);
        world.Request(12, 0, 3, 4);
        Assert.Equal(RegionGrid.Flag40 | RegionGrid.Flag80, world.Map[3, 4]);
        world.Request(11, 0, 3, 4);
        Assert.Equal(RegionGrid.Flag80, world.Map[3, 4]);
        world.Request(13, 0, 3, 4);
        Assert.Equal(0, world.Map[3, 4]);
        world.Request(10, 0, 128, 0);                                   // outside the map: nothing
        world.Request(10, 0, -1, 0);                                    // unsigned: outside too
        Assert.All(world.Map.Bytes.ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void PartyMembersAreTheNegativeIdsAmongTheFirstFourThenTheExtraMember()
    {
        var (world, _) = World();                                       // handles 0..3 have ids -10, -20, -20, -20
        Assert.Equal([0, 1, 2, 3], Enumerable.Range(0, 4).Select(i => world.NextPartyMember(i == 0 ? 9999 : i - 1)));
        Assert.Equal(9999, world.NextPartyMember(3));
        world.Objects.Party.GuestJoined = true;
        world.Objects.Party.GuestHandle = 2;                                       // in the catalog
        Assert.Equal(2, world.NextPartyMember(3));                      // offered after the fourth only
        Assert.Equal(9999, world.NextPartyMember(4));
    }

    [Fact]
    public void TheEventTileFollowsTheSelectedObjects()
    {
        var (world, names) = World();
        world.BindEventTile(-20);                                      // handles 1..3: the last one stays
        Assert.Equal((3, 4, 0), (names.EventX, names.EventY, names.EventZ));
        world.BindEventTile(-99);                                      // nothing selected: unchanged
        Assert.Equal((3, 4, 0), (names.EventX, names.EventY, names.EventZ));
    }
}
