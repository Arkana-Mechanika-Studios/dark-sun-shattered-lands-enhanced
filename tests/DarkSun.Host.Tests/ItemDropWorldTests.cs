using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// Dropping items (Drop's far routine sub_73AB0 exe 0x6A720 with the stack split sub_73C24 exe 0x6A894) and the rolls over the lockstep
/// party save (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise NOT REPLAYABLE): the party's items go to the ground at
/// the selected party actor's feet, a stack whole or in part, and the world is consistent afterwards (the catalog, the pack chains, the
/// visible list).
/// </summary>
public sealed class ItemDropWorldTests(ITestOutputHelper output)
{
    private static (GameWorld World, string Game)? Load()
    {
        var game = GameDirectory.Locate();
        var save = CombatWorld.SavePath();
        if (game is null || save is null || !File.Exists(Path.Combine(game, "RGN02.GFF")))
        {
            return null;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))).Banks[0];
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF")));
        var region = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RGN02.GFF")));
        var segobj = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RESOURCE.GFF")));
        var world = SavedWorld.Restore(bank, gpl, region, new WorldRegisters(), new LoggedScriptWorld(_ => { }), new GameResources(segobj, resource));
        world.BitmapSizes = new BitmapSizes(resource, segobj, gpl, region);
        return (world, game);
    }

    private static List<(int Id, int Quantity)> Carried(GameWorld world, int member)
    {
        var list = world.Contents.Gather(member);
        var items = new List<(int, int)>();
        for (var entry = 1; entry < list.Count; entry++)
        {
            if (list[entry].Kind == ObjectKind.Item)
            {
                items.Add(((short)world.Objects.RecordValue(ObjectKind.Item, list[entry].Index, 72),
                    (short)world.Objects.RecordValue(ObjectKind.Item, list[entry].Index, 82)));
            }
        }
        return items;
    }

    /// <summary>The item actors on the ground at a pixel: their template and quantity.</summary>
    private static List<(int Actor, int Template, int Quantity)> OnTheGround(GameWorld world, (ushort X, ushort Y) at)
    {
        var found = new List<(int, int, int)>();
        var visible = world.Resolver.Visible;
        for (var index = 0; index < visible.Count; index++)
        {
            var record = visible.Get(index);
            if (record.Owner >= 4 && record.X == at.X && record.Y == at.Y && world.Objects.Entry(record.Owner).Kind == ObjectKind.Item)
            {
                found.Add((record.Owner, world.Actors.Template(record.Owner),
                    (short)world.Objects.RecordValue(ObjectKind.Item, world.Objects.Entry(record.Owner).Index, 82)));
            }
        }
        return found;
    }

    private static string Show(IEnumerable<(int Id, int Quantity)> items) => string.Join(", ", items.Select(i => $"{i.Id}x{i.Quantity}"));

    [Fact]
    public void ThePartysFirstItemGoesToTheGroundWhole()
    {
        if (Load() is not var (world, _))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var at = world.Actors.CachedPosition(0);
        var visibleBefore = world.Resolver.Visible.Count;
        Assert.Equal("-1020x0, -1026x0, -1023x0, -1022x0, -1012x0", Show(Carried(world, 0)));
        Assert.Equal(1, world.Drop(1, 0x7FFF, 0));
        Assert.Equal("-1026x0, -1023x0, -1022x0, -1012x0", Show(Carried(world, 0)));
        Assert.Equal(visibleBefore + 1, world.Resolver.Visible.Count);
        // the item the member held is now an actor of its own, on the member's pixel
        var ground = Assert.Single(OnTheGround(world, at));
        Assert.Equal(1020, ground.Template);
        Assert.Equal(4, world.Objects.Entry(ground.Actor).Index);
        // the other members keep their kits
        Assert.Equal("-1020x0, -1026x0, -1023x0, -1022x0, -1012x0", Show(Carried(world, 1)));
    }

    [Fact]
    public void AnItemIsFoundByItsIdAndTheCountIsMet()
    {
        if (Load() is not var (world, _))
        {
            return;
        }
        Assert.Equal(1, world.Drop(1, -1023, 0));
        Assert.Equal("-1020x0, -1026x0, -1022x0, -1012x0", Show(Carried(world, 0)));
        // an id the member does not carry: nothing is dropped and the answer is 0
        Assert.Equal(0, world.Drop(1, -5, 0));
        Assert.Equal("-1020x0, -1026x0, -1022x0, -1012x0", Show(Carried(world, 0)));
        // three more of any kind: the walk starts again after each one
        Assert.Equal(1, world.Drop(3, 0x7FFF, 0));
        Assert.Equal("-1012x0", Show(Carried(world, 0)));
        // asking for more than is left drops what there is and answers 0
        Assert.Equal(0, world.Drop(5, 0x7FFF, 0));
        Assert.Empty(Carried(world, 0));
        // a count of 0x7FFF is always met
        Assert.Equal(1, world.Drop(0x7FFF, 0x7FFF, 0));
    }

    [Fact]
    public void ACountOfAllEmptiesTheKit()
    {
        if (Load() is not var (world, _))
        {
            return;
        }
        Assert.Equal(1, world.Drop(0x7FFF, 0x7FFF, 2));
        Assert.Empty(Carried(world, 2));
        Assert.Equal(5, OnTheGround(world, world.Actors.CachedPosition(0)).Count);
    }

    [Fact]
    public void AMemberDropsAtTheSelectedPartyActorsFeet()
    {
        if (Load() is not var (world, _))
        {
            return;
        }
        world.Registers.SelectedActor = 2;
        world.Actors.SetCachedPosition(2, 100, 120);
        var at = world.Actors.CachedPosition(2);
        Assert.NotEqual(at, world.Actors.CachedPosition(1));
        Assert.Equal(1, world.Drop(1, 0x7FFF, 1));
        Assert.Single(OnTheGround(world, at));
        Assert.Equal(4, Carried(world, 1).Count);
    }

    [Fact]
    public void AStackIsSplitWhenTheCountDoesNotCoverIt()
    {
        if (Load() is not var (world, _))
        {
            return;
        }
        var at = world.Actors.CachedPosition(0);
        world.Objects.SetRecordValue(ObjectKind.Item, 4, 82, 5);
        Assert.Equal(1, world.Drop(2, -1020, 0));
        Assert.Equal("-1020x3, -1026x0, -1023x0, -1022x0, -1012x0", Show(Carried(world, 0)));
        var ground = Assert.Single(OnTheGround(world, at));
        Assert.Equal((1020, 2), (ground.Template, ground.Quantity));
        // the rest, and more than is left: the whole stack goes and the answer says the count was not met
        Assert.Equal(0, world.Drop(7, -1020, 0));
        Assert.Equal("-1026x0, -1023x0, -1022x0, -1012x0", Show(Carried(world, 0)));
        Assert.Equal([2, 3], OnTheGround(world, at).Select(g => g.Quantity).Order());
    }

    [Fact]
    public void ASelectorThatIsNotACreatureDropsNothing()
    {
        if (Load() is not var (world, _))
        {
            return;
        }
        var visibleBefore = world.Resolver.Visible.Count;
        Assert.Equal(0, world.Drop(1, 0x7FFF, 300));
        Assert.Equal(visibleBefore, world.Resolver.Visible.Count);
        Assert.Equal("-1020x0, -1026x0, -1023x0, -1022x0, -1012x0", Show(Carried(world, 0)));
    }

    [Fact]
    public void ASkillRollIsThePartySkillRollWithTheDifficultysBonus()
    {
        if (Load() is not var (world, game))
        {
            return;
        }
        world.LoadExecutableTables(File.ReadAllBytes(Path.Combine(game, "DSUN.EXE")));
        int[] bonus = [20, 0, -10, -20];
        var successes = new int[4];
        for (var difficulty = 0; difficulty < 4; difficulty++)
        {
            for (uint seed = 1; seed <= 300; seed++)
            {
                world.Random = new DarkSun.Core.BorlandRandom { State = seed };
                var rolled = world.SkillRoll(0, difficulty, 2);
                var state = world.Random.State;
                world.Random = new DarkSun.Core.BorlandRandom { State = seed };
                var expected = world.Traps.Skills.Roll(0, 2, bonus[difficulty]) != 0 ? 1 : 0;
                Assert.Equal((expected, world.Random.State), (rolled, state));
                successes[difficulty] += rolled;
            }
        }
        output.WriteLine($"successes in 300 rolls by difficulty: {string.Join(", ", successes)}");
        // the member has no skill of his own, so only the easy difficulty's bonus of 20 gives a chance (about one roll in five)
        Assert.InRange(successes[0], 30, 90);
        Assert.Equal([0, 0, 0], successes[1..]);
    }

    [Fact]
    public void TheObjectUnderAPointFollowsTheSpritesSilhouette()
    {
        if (Load() is not var (world, game))
        {
            return;
        }
        var data = new BitmapSizes(GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RESOURCE.GFF"))),
            GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF"))), GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF"))),
            GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RGN02.GFF"))));
        var finder = new ObjectAtPoint(world, data);
        // party member 0 is the one actor on the map (the others wait away): a 25 x 27 sprite at (476, 142)
        world.Bitmaps.Prepare(0, false, 0);
        var (ox, oy) = world.Actors.SpriteOrigin(0);
        var (width, height) = world.Actors.BitmapSize(0);
        Assert.Equal((476, 142, 25, 27), (ox, oy, (int)width, (int)height));
        const int viewX = 400, viewY = 100;
        int At(int dx, int dy) => finder.Find(viewX, viewY, ox - viewX + dx, oy - viewY + dy);
        var hits = 0;
        for (var dy = -2; dy < height + 3; dy++)
        {
            for (var dx = -2; dx < width + 3; dx++)
            {
                var hit = At(dx, dy);
                Assert.True(hit is -1 or 0, $"({dx},{dy}) -> {hit}");
                hits += hit == 0 ? 1 : 0;
            }
        }
        // the silhouette: its middle is solid, the corners of its box and everything outside it are not
        Assert.Equal(0, At(12, 10));
        Assert.Equal(0, At(8, 20));
        Assert.Equal([-1, -1, -1, -1], [At(0, 0), At(width, 0), At(0, height), At(width, height)]);
        Assert.Equal([-1, -1, -1, -1], [At(-1, 10), At(width + 1, 10), At(10, -1), At(10, height + 1)]);
        Assert.InRange(hits, 200, 500);
        output.WriteLine($"{hits} opaque points in the {width} x {height} box");
        // the far side of the screen has nothing; a mirrored record is tested at the mirrored point
        Assert.Equal(-1, finder.Find(viewX, viewY, 5, 5));
        var visible = world.Resolver.Visible;
        var record = visible.Get(world.Actors.VisibleIndex(0));
        visible.Set(world.Actors.VisibleIndex(0), record with { Flags = (byte)(record.Flags | 0x80) });
        var half = width / 2;
        for (var dy = 0; dy <= height; dy++)
        {
            for (var dx = 0; dx <= width; dx++)
            {
                var mirrored = 2 * half - dx - 1;
                if (mirrored is >= 0 and <= 0 + 24)
                {
                    visible.Set(world.Actors.VisibleIndex(0), record);
                    var plain = At(mirrored, dy);
                    visible.Set(world.Actors.VisibleIndex(0), record with { Flags = (byte)(record.Flags | 0x80) });
                    Assert.Equal(plain, At(dx, dy));
                }
            }
        }
    }

    [Fact]
    public void ALoadedGameStartsWithNoRecordedPartyTiles()
    {
        if (Load() is not var (world, _))
        {
            return;
        }
        // orig: save_restore_bank exe 0x68DDE calls sub_24638 (exe 0x19A38) for each of the first four slots
        Assert.All(world.Placer.PartyTiles, tile => Assert.Equal(ActorPlacer.PartyAway, tile));
    }
}
