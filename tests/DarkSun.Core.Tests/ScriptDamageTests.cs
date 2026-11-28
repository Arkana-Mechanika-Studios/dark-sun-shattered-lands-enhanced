using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The script opcode DamageObject (sub_749EA) on a small world, worked out by hand from its code. The original has no captured case for it.
/// </summary>
public sealed class ScriptDamageTests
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
    [InlineData(100, 1, 99)]
    [InlineData(40, 39, 1)]
    public void ACreatureLosesTheDamage(short hitPoints, ushort damage, short expected)
    {
        var rig = Rig((2, hitPoints));
        new ScriptDamage(rig.World).Apply(2, damage);
        Assert.Equal(expected, HitPoints(rig, 2));
    }

    [Fact]
    public void ADamageOfZeroChangesNothing()
    {
        var rig = Rig((2, 60));
        new ScriptDamage(rig.World).Apply(2, 0);
        Assert.Equal(60, HitPoints(rig, 2));
    }

    [Fact]
    public void OnlyTheCreatureTheSelectorNamesIsHit()
    {
        var rig = Rig((2, 80), (3, 80));
        new ScriptDamage(rig.World).Apply(3, 25);
        Assert.Equal(80, HitPoints(rig, 2));
        Assert.Equal(55, HitPoints(rig, 3));
    }

    [Fact]
    public void ADamageOfTheWholeHitPointsOutsideCombatLeavesTheMemberStanding()
    {
        // the creature fell (status 3, 0 hit points); the flush and the block after it, outside combat, lift a fallen party member to 1 hit point and status 1
        var rig = Rig((2, 30));
        new ScriptDamage(rig.World).Apply(2, 30);
        Assert.Equal(1, HitPoints(rig, 2));
        Assert.Equal(1, rig.Combat[2 * ChampionRig.CombatStride + CombatRecords.Status]);
    }

    [Fact]
    public void InCombatTheFallenStayDown()
    {
        var rig = Rig((2, 30));
        rig.World.Registers.Mode = 1;
        new ScriptDamage(rig.World).Apply(2, 30);
        Assert.Equal(0, HitPoints(rig, 2));
        Assert.NotEqual(1, rig.Combat[2 * ChampionRig.CombatStride + CombatRecords.Status]);
    }

    [Fact]
    public void AnOpenDialogIsEndedFirst()
    {
        var rig = Rig((2, 80));
        rig.World.TextWait = true;
        new ScriptDamage(rig.World).Apply(2, 10);
        Assert.False(rig.World.TextWait);
    }

    [Fact]
    public void ASelectorOfNineThousandNineHundredNinetyNineNamesNothing()
    {
        var rig = Rig((2, 80));
        new ScriptDamage(rig.World).Apply(ObjectStore.NoObject, 50);
        Assert.Equal(80, HitPoints(rig, 2));
    }
}
