using System.Buffers.Binary;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The script opcode DamagePercent (sub_74A82) on a small world, worked out by hand from its assembly. The original has no captured case for it.
/// </summary>
public sealed class PercentDamageTests
{
    private static ChampionRig Rig(params (int Handle, short HitPoints)[] creatures)
    {
        var rig = new ChampionRig();
        foreach (var (handle, hitPoints) in creatures)
        {
            rig.Creature(handle, 100, 100);
            BinaryPrimitives.WriteInt16LittleEndian(rig.Combat.AsSpan(handle * ChampionRig.CombatStride), hitPoints);
        }
        return rig;
    }

    private static short HitPoints(ChampionRig rig, int handle) =>
        BinaryPrimitives.ReadInt16LittleEndian(rig.Combat.AsSpan(handle * ChampionRig.CombatStride));

    [Theory]
    [InlineData(100, 30, 70)]
    [InlineData(99, 7, 93)]
    [InlineData(50, 1, 50)]
    [InlineData(40, 50, 20)]
    public void ACreatureLosesThePercentageOfItsHitPointsTruncated(short hitPoints, short percent, short expected)
    {
        var rig = Rig((2, hitPoints));
        new PercentDamage(rig.World).Apply(2, percent);
        Assert.Equal(expected, HitPoints(rig, 2));
    }

    [Fact]
    public void ADamageOfTheWholeHitPointsLeavesTheCreatureUnconscious()
    {
        var rig = Rig((2, 30));
        new PercentDamage(rig.World).Apply(2, 100);
        // the creature fell (status 3, 0 hit points) and the death flush that ends the opcode, outside combat, lifts a fallen party member to 1 hit point
        // and up (status 1)
        Assert.Equal(1, HitPoints(rig, 2));
        Assert.Equal(1, rig.Combat[2 * ChampionRig.CombatStride + CombatRecords.Status]);
    }

    [Fact]
    public void ADamageOfMoreThanTheHitPointsByTenKillsIt()
    {
        var rig = Rig((2, 30));
        new PercentDamage(rig.World).Apply(2, 200);
        Assert.Equal(DamageApplier.Dead, rig.Combat[2 * ChampionRig.CombatStride + CombatRecords.Status]);
    }

    [Fact]
    public void ANegativePercentageHurtsNobody()
    {
        var rig = Rig((2, 60));
        new PercentDamage(rig.World).Apply(2, -50);
        Assert.Equal(60, HitPoints(rig, 2));
    }

    [Fact]
    public void OnlyTheCreatureTheSelectorNamesIsHit()
    {
        var rig = Rig((2, 80), (3, 80));
        new PercentDamage(rig.World).Apply(3, 25);
        Assert.Equal(80, HitPoints(rig, 2));
        Assert.Equal(60, HitPoints(rig, 3));
    }

    [Fact]
    public void ANamedObjectThatIsNotACreatureIsLeftAlone()
    {
        var rig = Rig((2, 80));
        rig.Catalog[5 * 3] = (byte)DarkSun.Core.Objects.ObjectKind.Item;
        new PercentDamage(rig.World).Apply(5, 50);
        Assert.Equal(80, HitPoints(rig, 2));
    }

    [Fact]
    public void AnOpenDialogIsEndedFirst()
    {
        var rig = Rig((2, 80));
        rig.World.TextWait = true;
        new PercentDamage(rig.World).Apply(2, 10);
        Assert.False(rig.World.TextWait);
    }

    [Fact]
    public void ASelectorOfNineThousandNineHundredNinetyNineNamesNothing()
    {
        var rig = Rig((2, 80));
        new PercentDamage(rig.World).Apply(ObjectStoreNoObject, 50);
        Assert.Equal(80, HitPoints(rig, 2));
    }

    private const int ObjectStoreNoObject = DarkSun.Core.Objects.ObjectStore.NoObject;
}
