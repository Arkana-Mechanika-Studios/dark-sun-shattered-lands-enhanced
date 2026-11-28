using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The world's rolls, RollAbility's ability roll sub_73DBD exe 0x6AA2D and RollSkill's sub_73D7C exe 0x6A9EC, worked out by hand from the
/// original's code: the draw rand * 20 / 0x8000, an automatic failure on 19, the ability byte of the combat record numbered by the
/// actor itself plus the difficulty's modifier against the draw.
/// </summary>
public sealed class GameWorldRollTests
{
    private const int Actor = 2;

    // the table the executable holds at 3971:0000
    private static readonly byte[] Table = [20, 0, 0xF6, 0xEC, 5, 0, 0xFB, 0xF6];

    private static GameWorld Game(int strength = 10, int dexterity = -3)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var combat = new byte[5 * 58];
        combat[Actor * 58 + 34] = (byte)strength;
        combat[Actor * 58 + 35] = (byte)dexterity;
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]),
            new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, combat, null, new byte[71], null]);
        return new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
            new TriggerTable(0), new LoggedScriptWorld(_ => { })) { RollTable = new RollModifiers(Table) };
    }

    /// <summary>A seed whose first draw is the given number.</summary>
    private static uint SeedFor(int draw)
    {
        for (uint seed = 1; ; seed++)
        {
            if (new BorlandRandom { State = seed }.Next() * 20 / 0x8000 == draw)
            {
                return seed;
            }
        }
    }

    // strength 10 (ability 0) and dexterity -3 (ability 1); the modifiers by difficulty 0 to 3 are 5, 0, -5, -10
    [Theory]
    [InlineData(5, 0, 0, 1)]        // 10 + 5 = 15 against 5
    [InlineData(14, 0, 0, 1)]       // 15 is above 14
    [InlineData(15, 0, 0, 0)]       // but not above 15
    [InlineData(4, 1, 0, 1)]        // modifier 0: 10 against 4
    [InlineData(10, 1, 0, 0)]       // 10 is not above 10
    [InlineData(5, 2, 0, 0)]        // modifier -5: 5 is not above 5
    [InlineData(4, 2, 0, 1)]
    [InlineData(0, 3, 0, 0)]        // modifier -10: 0 is not above 0
    [InlineData(0, 0, 1, 1)]        // dexterity -3 + 5 = 2 against 0
    [InlineData(2, 0, 1, 0)]        // and 2 is not above 2
    public void TheScoreAndTheModifierAreComparedWithTheDraw(int draw, int difficulty, int ability, int expected)
    {
        var world = Game();
        world.Random = new BorlandRandom { State = SeedFor(draw) };
        Assert.Equal(expected, world.StatRoll(Actor, difficulty, ability));
    }

    [Fact]
    public void ADrawOfNineteenAlwaysFails()
    {
        var world = Game(strength: 100);
        world.Random = new BorlandRandom { State = SeedFor(19) };
        Assert.Equal(0, world.StatRoll(Actor, 0, 0));
    }

    [Fact]
    public void ARollMakesExactlyOneDraw()
    {
        var world = Game();
        world.Random = new BorlandRandom { State = 77 };
        var twin = new BorlandRandom { State = 77 };
        twin.Next();
        world.StatRoll(Actor, 0, 0);
        Assert.Equal(twin.State, world.Random.State);
    }

    [Fact]
    public void TheCombatRecordIsNumberedByTheActorItselfNotThroughTheCatalog()
    {
        var world = Game();
        world.Random = new BorlandRandom { State = SeedFor(3) };
        // actor 3 has an empty record: ability 0 + 5 against 3 succeeds; actor 4: the same; actor 2's strength 10 would too, so use the modifier
        Assert.Equal(1, world.StatRoll(3, 0, 0));
        world.Random = new BorlandRandom { State = SeedFor(8) };
        Assert.Equal(0, world.StatRoll(3, 0, 0));         // 0 + 5 is not above 8
        world.Random = new BorlandRandom { State = SeedFor(8) };
        Assert.Equal(1, world.StatRoll(Actor, 0, 0));     // 10 + 5 is
    }

    [Fact]
    public void ARecordPastThePoolHasAScoreOfZero()
    {
        var world = Game();
        world.Random = new BorlandRandom { State = SeedFor(4) };
        Assert.Equal(1, world.StatRoll(400, 0, 0));       // 0 + 5 against 4
        world.Random = new BorlandRandom { State = SeedFor(5) };
        Assert.Equal(0, world.StatRoll(400, 0, 0));
    }

    [Fact]
    public void TheModifierIsReadAtTheDifficultyPlusFourAsAWord()
    {
        var world = Game(strength: 0);
        world.Random = new BorlandRandom { State = SeedFor(0) };
        // difficulty -4 reads offset 0 (the skill table's first byte, 20); a difficulty past the slice reads 0
        Assert.Equal(1, world.StatRoll(Actor, -4, 0));
        world.Random = new BorlandRandom { State = SeedFor(0) };
        Assert.Equal(0, world.StatRoll(Actor, 1000, 0));
    }

    [Fact]
    public void TheTablesAreNeededForTheRolls()
    {
        var world = Game();
        world.RollTable = null;
        Assert.Throws<ScriptUnsupportedException>(() => world.StatRoll(Actor, 0, 0));
        Assert.Throws<ScriptUnsupportedException>(() => world.SkillRoll(Actor, 0, 0));
    }

    [Fact]
    public void TheModifiersAreEightSignedBytesOfTheExecutable()
    {
        var exe = new byte[256784 + 64];
        Table.CopyTo(exe, 256784);
        var table = RollModifiers.FromExecutable(exe);
        Assert.Equal([20, 0, -10, -20, 5, 0, -5, -10], Enumerable.Range(0, 8).Select(table.Signed));
        Assert.Equal(0, table.Signed(-1));
        Assert.Throws<InvalidDataException>(() => RollModifiers.FromExecutable(new byte[1000]));
    }
}
