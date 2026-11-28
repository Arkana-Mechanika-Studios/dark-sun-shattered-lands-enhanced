using System.Buffers.Binary;
using DarkSun.Core.World;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The effect screen's two rules (overlay 187, sub_86F62 and sub_86FBD), from the original's matched C and checked against the disassembly of the second: which
/// power a list entry past the effects stands for, and what ending an entry does. The original has no captured cases for them.
/// </summary>
public sealed class EffectScreenTests
{
    private const short Member = 1;
    private const byte Known = 0x08;
    private const byte Prepared = 0x0A;                                           // known, and bit 1

    /// <summary>The services of an effect list that record what the removal asked of them.</summary>
    private sealed class Recorder : IEffectServices
    {
        public List<string> Calls { get; } = [];

        public int Clock => 0;

        public sbyte ClockDivisor => 1;

        public void ScheduleExpiry(int due, short owner, byte serial) => Calls.Add($"schedule {owner} {serial}");

        public void CancelExpiry(short owner, byte serial) => Calls.Add($"cancel {owner} {serial}");

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind) => Calls.Add($"before {actor} {kind}");

        public void Recalculate(short actor) => Calls.Add($"recalculate {actor}");

        public void RewriteTimedOwners(short oldHandle, short newHandle)
        {
        }
    }

    // a record of the effect list: owner, source, parameter, kind, serial
    private static byte[] Records(params (short Owner, short Source, short Parameter, byte Kind, byte Serial)[] records)
    {
        var bytes = new byte[EffectTable.BlockSize];
        for (var i = 0; i < records.Length; i++)
        {
            var at = i * EffectTable.RecordSize;
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at), records[i].Owner);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at + 2), records[i].Source);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at + 4), records[i].Parameter);
            bytes[at + 6] = records[i].Kind;
            bytes[at + 7] = records[i].Serial;
        }
        return bytes;
    }

    private static (GameWorld World, Recorder Services) WorldWith(params (short Owner, short Source, short Parameter, byte Kind, byte Serial)[] records)
    {
        var services = new Recorder();
        var world = PartyScreenRulesTests.PartyWorld(effects: new ActorEffects(new EffectTable(Records(records), records.Length), services));
        world.Inventory.State.SelectedActor = Member;
        return (world, services);
    }

    private static void Prepare(GameWorld world, params int[] powers)
    {
        foreach (var power in powers)
        {
            world.CombatState.PowerFlags[Member * 0x22 + power] = Prepared;
        }
    }

    // ---- sub_86F62

    [Fact]
    public void AnEntryPastTheEffectsStandsForTheNthPreparedPowerOfTheListedRange()
    {
        var (world, _) = WorldWith();
        // 0x1A and 0x1D are never listed although prepared; 0x19 is not prepared; 0x20 is prepared but not listed either
        Prepare(world, 0x18, 0x1A, 0x1B, 0x1D, 0x1E, 0x20, 0x21);
        world.EffectScreen.EffectCount = 2;

        Assert.Equal(0x18, world.EffectScreen.PreparedPower(2));
        Assert.Equal(0x1B, world.EffectScreen.PreparedPower(3));
        Assert.Equal(0x1E, world.EffectScreen.PreparedPower(4));
        Assert.Equal(0x21, world.EffectScreen.PreparedPower(5));
    }

    [Fact]
    public void AnEntryBeyondThePreparedPowersAnswersThePowerBeforeTheEnd()
    {
        var (world, _) = WorldWith();
        Prepare(world, 0x18);
        world.EffectScreen.EffectCount = 0;
        Assert.Equal(0x21, world.EffectScreen.PreparedPower(3));                  // the loop runs to 0x22
    }

    [Fact]
    public void AnEntryJustPastTheEffectsAnswersTheCountersStartAndAnEarlierOneRunsToTheEnd()
    {
        var (world, _) = WorldWith();
        Prepare(world, 0x18);
        world.EffectScreen.EffectCount = 3;
        Assert.Equal(0x17, world.EffectScreen.PreparedPower(2));                  // index + 1 - 3 = 0: nothing to count
        Assert.Equal(0x21, world.EffectScreen.PreparedPower(0));                  // -2 never reaches 0
        Assert.Equal(0x18, world.EffectScreen.PreparedPower(3));
    }

    [Fact]
    public void ABitOtherThanBitOneDoesNotMarkAPowerPrepared()
    {
        var (world, _) = WorldWith();
        world.CombatState.PowerFlags[Member * 0x22 + 0x18] = Known;               // known, not prepared
        world.CombatState.PowerFlags[Member * 0x22 + 0x1B] = 0x02;                // bit 1 alone counts
        world.EffectScreen.EffectCount = 0;
        Assert.Equal(0x1B, world.EffectScreen.PreparedPower(0));
    }

    [Fact]
    public void ThePowersAreThoseOfTheSelectedMember()
    {
        var (world, _) = WorldWith();
        world.CombatState.PowerFlags[0 * 0x22 + 0x18] = Prepared;                 // member 0's, not the screen's
        world.EffectScreen.EffectCount = 0;
        Assert.Equal(0x21, world.EffectScreen.PreparedPower(0));
        world.Inventory.State.SelectedActor = 0;
        Assert.Equal(0x18, world.EffectScreen.PreparedPower(0));
    }

    // ---- sub_86FBD

    [Fact]
    public void ModeOneClearsBitOneOfTheEntrysPowerAndKeepsTheOtherBits()
    {
        var (world, services) = WorldWith();
        Prepare(world, 0x18, 0x1B);
        world.EffectScreen.EffectCount = 1;

        world.EffectScreen.Dismiss(EffectScreen.EndPreparedPower, 2);             // the second prepared power: 0x1B
        Assert.Equal(Known, world.CombatState.PowerFlags[Member * 0x22 + 0x1B]);
        Assert.Equal(Prepared, world.CombatState.PowerFlags[Member * 0x22 + 0x18]);
        Assert.Empty(services.Calls);
    }

    [Fact]
    public void ModeZeroEndsTheMembersFirstEffectOfTheEntrysKind()
    {
        // owner 0 has a kind 7 too; the member's two kind 7 records are serials 4 and 6
        var (world, services) = WorldWith((0, 0, 0, 7, 1), (Member, Member, 0, 5, 3), (Member, Member, 0, 7, 4), (Member, Member, 0, 7, 6));
        world.EffectScreen.List[0] = 5;
        world.EffectScreen.List[3] = 7;

        world.EffectScreen.Dismiss(EffectScreen.EndEffect, 1);
        var table = world.Effects!.Table;
        Assert.Equal(3, table.Count);
        Assert.Equal([1, 3, 6], Enumerable.Range(0, 3).Select(i => (int)table.Serial(i)));          // serial 4 went
        Assert.Equal([$"before {Member} 7", $"cancel {Member} 4", $"recalculate {Member}"], services.Calls);
    }

    [Fact]
    public void ModeZeroOfAPsionicEffectTheMemberCastOnThemselvesClearsThePowersPreparedBit()
    {
        // parameter 0x8A + 0x1B: the power 0x1B
        var (world, _) = WorldWith((Member, Member, 0x8A + 0x1B, 9, 2));
        Prepare(world, 0x1B, 0x18);
        world.EffectScreen.List[0] = 9;

        world.EffectScreen.Dismiss(EffectScreen.EndEffect, 0);
        Assert.Equal(Known, world.CombatState.PowerFlags[Member * 0x22 + 0x1B]);
        Assert.Equal(Prepared, world.CombatState.PowerFlags[Member * 0x22 + 0x18]);
        Assert.Equal(0, world.Effects!.Table.Count);
    }

    [Theory]
    [InlineData(0x89, 1)]                                                        // below the range
    [InlineData(0xAC, 1)]                                                        // above it
    [InlineData(0x8A + 0x1B, 0)]                                                 // in range, cast by another
    public void ModeZeroLeavesTheFlagsAloneOutsideTheRangeOrForAnotherSource(int parameter, short source)
    {
        var (world, _) = WorldWith((Member, source, (short)parameter, 9, 2));
        Prepare(world, 0x1B, 0x18);
        world.EffectScreen.List[0] = 9;

        world.EffectScreen.Dismiss(EffectScreen.EndEffect, 0);
        Assert.Equal(Prepared, world.CombatState.PowerFlags[Member * 0x22 + 0x1B]);
        Assert.Equal(0, world.Effects!.Table.Count);                              // the effect still goes
    }

    [Fact]
    public void ModeZeroWithoutAMatchingEffectDoesNothing()
    {
        // the kind matches another owner's record only; the member's record has another kind
        var (world, services) = WorldWith((0, 0, 0x8A + 0x1B, 9, 1), (Member, Member, 0x8A + 0x1B, 5, 2));
        Prepare(world, 0x1B);
        world.EffectScreen.List[0] = 9;

        world.EffectScreen.Dismiss(EffectScreen.EndEffect, 0);
        Assert.Equal(2, world.Effects!.Table.Count);
        Assert.Equal(Prepared, world.CombatState.PowerFlags[Member * 0x22 + 0x1B]);
        Assert.Empty(services.Calls);
    }

    [Fact]
    public void TheKindComparesAsASignedByte()
    {
        // kind 0xFE is stored in the list as the byte 0xFE and in the record as 0xFE: both read as -2
        var (world, _) = WorldWith((Member, Member, 0, 0xFE, 2));
        world.EffectScreen.List[0] = 0xFE;
        world.EffectScreen.Dismiss(EffectScreen.EndEffect, 0);
        Assert.Equal(0, world.Effects!.Table.Count);
        Assert.Equal(-2, world.EffectScreen.Kind(0));
    }

    [Fact]
    public void AnUnknownModeAnIndexOutsideTheListAndAWorldWithoutEffectsDoNothing()
    {
        var (world, services) = WorldWith((Member, Member, 0, 9, 2));
        world.EffectScreen.List[0] = 9;
        Prepare(world, 0x18);
        world.EffectScreen.EffectCount = 0;

        world.EffectScreen.Dismiss(2, 0);
        world.EffectScreen.Dismiss(EffectScreen.EndEffect, EffectScreen.ListSize);
        world.EffectScreen.Dismiss(EffectScreen.EndEffect, -1);
        Assert.Equal(1, world.Effects!.Table.Count);
        Assert.Equal(Prepared, world.CombatState.PowerFlags[Member * 0x22 + 0x18]);
        Assert.Empty(services.Calls);

        var bare = PartyScreenRulesTests.PartyWorld();
        bare.Inventory.State.SelectedActor = Member;
        bare.EffectScreen.Dismiss(EffectScreen.EndEffect, 0);                     // no effect list: nothing to find
    }

    [Fact]
    public void TheWorldHoldsOneScreen()
    {
        var world = PartyScreenRulesTests.PartyWorld();
        Assert.Same(world.EffectScreen, world.EffectScreen);
    }
}
