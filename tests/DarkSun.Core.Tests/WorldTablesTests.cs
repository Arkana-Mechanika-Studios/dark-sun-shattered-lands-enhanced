using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// Small services over the tables of the world, worked out by hand from the original's code: the creature census sub_88F29 (exe 0x812E9), the
/// party's money sub_2C996 (exe 0x21D96), the prepared power marks sub_2CDEE (exe 0x221EE), the bounded append sub_2D2EB (exe 0x226EB), the passive
/// regeneration sub_2D3E5 (exe 0x227E5) and the scroll step sub_324F3 (exe 0x278F3) with its strip helper sub_31F03 (exe 0x27303).
/// </summary>
public sealed class WorldTablesTests
{
    private const int CombatSize = 58;
    private const int CharacterSize = 71;

    private static GameWorld World(out byte[] combat, out byte[] characters)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        combat = new byte[CombatState.Pool * CombatSize];
        characters = new byte[17 * CharacterSize];
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, CombatSize, 1, CharacterSize, 1]),
            new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, combat, null, characters, null]);
        return new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => { }));
    }

    // ---- the census ----

    [Fact]
    public void TheCensusCountsCombatantsFromHandle5AndFiltersByAllegianceBits()
    {
        var world = World(out var combat, out _);
        // combatants at handles 3 (party: not counted), 5, 6, 7 and 319; an item at 8
        foreach (var (handle, index, allegiance) in new[] { (3, 3, 1), (5, 0, 1), (6, 1, 2), (7, 2, 0x80), (319, 4, 0) })
        {
            world.Objects.SetEntry(handle, ObjectKind.Combatant, index);
            combat[index * CombatSize + CombatRecords.Allegiance] = (byte)allegiance;
        }
        world.Objects.SetEntry(8, ObjectKind.Item, 0);
        Assert.Equal(4, CombatantCensus.Count(world.Objects, 0));
        Assert.Equal(1, CombatantCensus.Count(world.Objects, 1));
        Assert.Equal(1, CombatantCensus.Count(world.Objects, 2));
        Assert.Equal(2, CombatantCensus.Count(world.Objects, 0x0F));
    }

    [Fact]
    public void TheAllegianceByteIsSignExtendedBeforeTheMask()
    {
        var world = World(out var combat, out _);
        world.Objects.SetEntry(5, ObjectKind.Combatant, 0);
        combat[CombatRecords.Allegiance] = 0x80;
        // the byte is a signed char: 0x80 becomes 0xFF80, so any mask bit from 7 up matches and a mask below 7 does not
        Assert.Equal(1, CombatantCensus.Count(world.Objects, 0x0100));
        Assert.Equal(1, CombatantCensus.Count(world.Objects, 0x80));
        Assert.Equal(0, CombatantCensus.Count(world.Objects, 0x7F));
        // the mask is a word: a mask of 0x10000 is the word 0, which counts every combatant
        Assert.Equal(1, CombatantCensus.Count(world.Objects, 0x10000));
    }

    // ---- the money ----

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(100, -250, -150)]
    [InlineData(int.MaxValue, 1, int.MinValue)]
    [InlineData(int.MinValue, -1, int.MaxValue)]
    public void MoneyIsAThirtyTwoBitSumThatWraps(int before, int amount, int expected)
    {
        var registers = new WorldRegisters { Money = before };
        registers.AddMoney(amount);
        Assert.Equal(expected, registers.Money);
        Assert.Equal(expected, registers.Read(0x2A));
    }

    // ---- the prepared power marks ----

    private static AiTables TablesWithUpkeep(params (int Power, byte Cost)[] costs)
    {
        var executable = new byte[300000];
        foreach (var (power, cost) in costs)
        {
            executable[282512 + 2 + 8 * power] = cost;
        }
        return AiTables.FromExecutable(executable);
    }

    [Fact]
    public void ThePrepareMarkGoesOnlyFromThePowersThatCostUpkeep()
    {
        var world = World(out _, out _);
        world.CombatAi.Tables = TablesWithUpkeep((0, 1), (5, 200), (33, 3));
        Array.Fill(world.CombatState.PowerFlags, (byte)0xFF);
        PreparedPowers.ClearSyncMarks(world, 2);
        var flags = world.CombatState.PowerFlags;
        foreach (var slot in Enumerable.Range(0, 0x22))
        {
            var expected = slot is 0 or 5 or 33 ? 0xFD : 0xFF;
            Assert.Equal(expected, flags[2 * 0x22 + slot]);
        }
        // the other members' bytes stay as they were
        Assert.All(flags[..(2 * 0x22)], b => Assert.Equal(0xFF, b));
        Assert.All(flags[(3 * 0x22)..], b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void OnlyBitOneChangesAndAWorldWithoutTablesChangesNothing()
    {
        var world = World(out _, out _);
        world.CombatState.PowerFlags[0x22 + 1] = 0x0B;
        PreparedPowers.ClearSyncMarks(world, 1);
        Assert.Equal(0x0B, world.CombatState.PowerFlags[0x22 + 1]);
        world.CombatAi.Tables = TablesWithUpkeep((1, 9));
        PreparedPowers.ClearSyncMarks(world, 1);
        Assert.Equal(0x09, world.CombatState.PowerFlags[0x22 + 1]);
    }

    // ---- the bounded append ----

    [Theory]
    [InlineData("abc", "defgh", 10, "abcdefgh")]               // fits: appended
    [InlineData("abc", "defghi", 10, "abcdefghi")]             // 3 + 6 = 9 < 10: fits
    [InlineData("abc", "defghij", 10, "abcdefghi")]            // 3 + 7 = 10 reaches the limit: cut after limit - length - 1 = 6 characters
    [InlineData("abc", "defghijklmno", 10, "abcdefghi")]
    [InlineData("abcdefghi", "x", 10, "abcdefghi")]            // nothing fits but the terminator
    [InlineData("abcdefghij", "x", 10, "abcdefghij")]          // already as long as the limit: left as it is
    [InlineData("abcdefghijkl", "x", 10, "abcdefghijkl")]      // and a longer one is not cut
    [InlineData("abc", "", 10, "abc")]
    [InlineData("", "ab", 3, "ab")]
    [InlineData("", "abc", 3, "ab")]
    [InlineData("abc", "d", 0, "abc")]
    [InlineData("abc", "d", -1, "abc")]                        // the limit is a signed word
    public void TheAppendStaysWithinTheBuffer(string destination, string source, int limit, string expected) =>
        Assert.Equal(expected, BoundedText.Append(destination, source, limit));

    // ---- the passive regeneration ----

    private static (GameWorld World, byte[] Combat, byte[] Characters) Party()
    {
        var world = World(out var combat, out var characters);
        for (var member = 0; member < 4; member++)
        {
            world.Objects.SetEntry(member, ObjectKind.Combatant, member);
            BinaryPrimitives.WriteInt16LittleEndian(characters.AsSpan(member * CharacterSize + 8), 50);      // maximum hit points
            BinaryPrimitives.WriteInt16LittleEndian(characters.AsSpan(member * CharacterSize + 12), 20);     // maximum psionic points
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(member * CombatSize), 10);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(member * CombatSize + 2), 5);
            combat[member * CombatSize + 36] = 20;
        }
        return (world, combat, characters);
    }

    private static (short HitPoints, short Psionic) Points(byte[] combat, int member) =>
        (BinaryPrimitives.ReadInt16LittleEndian(combat.AsSpan(member * CombatSize)), BinaryPrimitives.ReadInt16LittleEndian(combat.AsSpan(member * CombatSize + 2)));

    // orig: save_restore_bank sets DS:1654 to the game time after its reads, so a loaded game does not regain the points of all the time before it
    [Fact]
    public void ARestoredBankRestartsTheRegenerationClockAtTheGameTime()
    {
        var (world, combat, _) = Party();
        world.Registers.Time = 90000;
        LoadRebuild.RestoreTail(world);
        Assert.Equal(90000, world.Regeneration.LastTime);
        world.Regeneration.Tick();
        Assert.Equal((10, 5), Points(combat, 0));
    }

    [Fact]
    public void NothingHappensUntilMoreThanThreeHundredUnitsHavePassed()
    {
        var (world, combat, _) = Party();
        var regeneration = new PassiveRegeneration(world) { LastTime = 100 };
        world.Registers.Time = 400;
        regeneration.Tick();
        Assert.Equal((10, 5), Points(combat, 0));
        Assert.Equal(100, regeneration.LastTime);
        world.Registers.Time = 401;
        regeneration.Tick();
        Assert.Equal((11, 6), Points(combat, 0));
        Assert.Equal(401, regeneration.LastTime);
    }

    [Fact]
    public void TheGainIsTheElapsedTimeOverThreeHundredAndTheMaximumsCapIt()
    {
        var (world, combat, _) = Party();
        var regeneration = new PassiveRegeneration(world);
        world.Registers.Time = 950;                         // 950 / 300 = 3
        regeneration.Tick();
        Assert.Equal((13, 8), Points(combat, 3));
        world.Registers.Time = 950 + 300 * 30;              // 30 more: the psionic points stop at 20, the hit points reach 43
        regeneration.Tick();
        Assert.Equal((43, 20), Points(combat, 3));
        world.Registers.Time = 950 + 300 * 30 + 300 * 30;
        regeneration.Tick();
        Assert.Equal((50, 20), Points(combat, 3));
    }

    [Fact]
    public void OnlyAMemberOfRankTwentyOrMoreRegainsHitPointsAndOnlyCombatantsAreHealed()
    {
        var (world, combat, _) = Party();
        combat[1 * CombatSize + 36] = 19;
        combat[2 * CombatSize + 36] = 0xFF;                 // a signed char: -1
        world.Objects.SetEntry(3, ObjectKind.Item, 3);
        var regeneration = new PassiveRegeneration(world);
        world.Registers.Time = 601;
        regeneration.Tick();
        Assert.Equal((12, 7), Points(combat, 0));
        Assert.Equal((10, 7), Points(combat, 1));
        Assert.Equal((10, 7), Points(combat, 2));
        Assert.Equal((10, 5), Points(combat, 3));
    }

    // ---- the scroll step ----

    // the clip rectangle 0..320 by 0..200, the steps scaled by 8 (x) and 16 (y)
    private static readonly ScrollLimits Limits = new(0, 0, 320, 200, 8, 16);

    // the words the step reads: DS:2F6F, 2F71, 2F73, 2F75 and the step words DS:9B5C (x) and DS:9B5A (y)
    private sealed record ScrollLimits(short Left, short Top, short Right, short Bottom, short ScaleX, short ScaleY);

    // the step is CameraScroll.Step over the view's origin (DS:1178/117A)
    private static class ScrollStep
    {
        public static int Run(ref short direction, ref short x, ref short y, int newX, int newY, ScrollLimits limits)
        {
            var world = World(out _, out _);
            var camera = new CameraScroll(world)
            {
                LeftMargin = limits.Left, TopMargin = limits.Top, RightMargin = limits.Right, BottomMargin = limits.Bottom, StepX = limits.ScaleX,
                StepY = limits.ScaleY,
            };
            world.Engine.View.X = x;
            world.Engine.View.Y = y;
            int turn = direction;
            var moved = camera.Step(ref turn, newX, newY);
            direction = (short)turn;
            (x, y) = (world.Engine.View.X, world.Engine.View.Y);
            return moved ? 1 : 0;
        }
    }

    [Fact]
    public void AMoveThatNeedsNoRedrawIsLeftAlone()
    {
        short direction = 8, x = 100, y = 100;
        Assert.Equal(0, ScrollStep.Run(ref direction, ref x, ref y, 100, 100, Limits));
        Assert.Equal((8, 100, 100), (direction, x, y));
    }

    [Fact]
    public void AStepEastTakesTheStripOneScaleAhead()
    {
        short direction = 2, x = 0, y = 0;
        Assert.Equal(1, ScrollStep.Run(ref direction, ref x, ref y, 320, 0, Limits));
        Assert.Equal((2, 8, 0), (direction, x, y));
    }

    [Fact]
    public void AStripPastTheMapsEdgeLosesThatComponent()
    {
        // east near the right edge: 1900 + 8 + 319 passes 2048, so the direction becomes none and nothing moves
        short direction = 2, x = 1900, y = 100;
        Assert.Equal(0, ScrollStep.Run(ref direction, ref x, ref y, 1900 + 315, 100, Limits));
        Assert.Equal((8, 1900, 100), (direction, x, y));

        // north at the top: the strip would start above the map
        direction = 0;
        x = 0;
        y = 10;
        Assert.Equal(0, ScrollStep.Run(ref direction, ref x, ref y, 0, 10, Limits));
        Assert.Equal((8, 0, 10), (direction, x, y));
    }

    [Fact]
    public void ADiagonalAtAnEdgeBecomesTheAxisThatRemains()
    {
        short direction = 1, x = 100, y = 10;               // north-east at the top
        Assert.Equal(1, ScrollStep.Run(ref direction, ref x, ref y, 100, 10, Limits));
        Assert.Equal((2, 108, 10), (direction, x, y));      // east: the strip is worked out again for it
    }

    [Fact]
    public void TheBottomEdgeCountsFromTheStripsFarCorner()
    {
        // south from y = 1400: the strip starts at 1416 and its far edge, 1416 + 199, passes 1568
        short direction = 4, x = 100, y = 1400;
        Assert.Equal(0, ScrollStep.Run(ref direction, ref x, ref y, 100, 1400 + 190, Limits));
        Assert.Equal(8, direction);
        // from 1300 the strip ends at 1316 + 199, inside the map: the step is made
        direction = 4;
        y = 1300;
        Assert.Equal(1, ScrollStep.Run(ref direction, ref x, ref y, 100, 1300 + 190, Limits));
        Assert.Equal((4, 100, 1316), (direction, x, y));
    }

    // ---- the strip helper ----

    [Theory]
    [InlineData(false, -1, 30, 1234, 30, 1234)]       // the cache is off
    [InlineData(true, 0, 30, 1234, 30, 1234)]         // the direction byte is not negative
    [InlineData(true, -1, 30, 1234, 0, 24)]           // 30 - 64 = -34 is below -10: cut; spill = -(65502 + 10) = 24
    [InlineData(true, -1, 54, 1234, 0, 1234)]         // -10 <= -10: inside, but 54 - (64 - 10) = 0
    [InlineData(true, -1, 64, 1234, 10, 1234)]
    [InlineData(true, -1, -1, 1234, 0, 55)]
    [InlineData(true, -128, 64, 7, 10, 7)]            // any negative byte
    public void TheStripOriginMovesBackByWhatIsLeftOfTheMargin(bool enabled, int direction, int origin, int spill, int expectedOrigin, int expectedSpill)
    {
        var (o, s) = ((short)origin, (short)spill);
        ScrollStrip.Adjust(enabled, 10, (sbyte)direction, ref o, ref s);
        Assert.Equal((expectedOrigin, expectedSpill), (o, s));
    }
}
