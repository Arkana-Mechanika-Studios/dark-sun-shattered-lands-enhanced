using DarkSun.Core.Objects;

namespace DarkSun.Core.Tests;

/// <summary>
/// The "DAM:" line of the statistics sheet (sub_6E809, named assembly) over <see cref="PartsWorld"/>: member 0 holds a "Test Blade" (template 2: range 1, 1D8,
/// damage bonus 2, enchantment 1) in the weapon hand. The expectations are worked out from the assembly; the original has no captured case.
/// </summary>
public sealed class DamageLineTests
{
    private const int Sword = 5;
    private const int Template = 2;

    private static PartsWorld Armed(int blows)
    {
        var w = new PartsWorld();
        w.Describe(Sword, 100, Template, 0);
        PartsWorld.Word(w.Items, Sword * 21 + 18, 1);
        w.NameEntry(1, "Test Blade");
        w.Items[Sword * 21 + 20] = 1;
        var template = w.Template(Template);
        template[10] = 1;
        template[12] = 8;
        template[13] = 1;
        template[14] = 2;
        w.Handle(PartsWorld.Held, ObjectKind.Item, Sword);
        PartsWorld.Word(w.Combat, 10, PartsWorld.Held);
        w.Characters[42] = (byte)blows;
        w.Combat[34] = 17;                                                             // strength 17: a damage bonus of 1
        w.World.InterfaceData = SheetExecutable.Data();
        return w;
    }

    private static string Line(PartsWorld w)
    {
        var canvas = new PartsCanvas();
        new DarkSun.Core.Frontend.DamageLine(w.World).Draw(canvas, 3, 4);
        Assert.Single(canvas.Log);
        return canvas.Log[0];
    }

    [Fact]
    public void TheMeleeWeaponGivesTheDiceAndTheBonusWithTheEnchantmentAndTheStrength()
    {
        Assert.Equal("format 3,4 %C%C%C%s [0,255,254,17,20,18,DAM: 2*1D8+4]", Line(Armed(4)));
    }

    [Fact]
    public void AnOddBlowCountAddsAHalf()
    {
        Assert.Equal("format 3,4 %C%C%C%s [0,255,254,17,20,18,DAM: 2.5*1D8+4]", Line(Armed(5)));
    }

    [Fact]
    public void ANegativeBlowCountIsHalvedTowardZeroAndKeepsItsLowBit()
    {
        Assert.Equal("format 3,4 %C%C%C%s [0,255,254,17,20,18,DAM: -1.5*1D8+4]", Line(Armed(unchecked((byte)-3))));
    }

    [Fact]
    public void WithoutAMeleeWeaponTheFirstAttackSlotIsTold()
    {
        var w = Armed(4);
        PartsWorld.Word(w.Combat, 10, 9999);
        w.Characters[43] = 1;
        w.Characters[46] = 1;
        w.Characters[49] = 4;
        Assert.Equal("format 3,4 %C%C%C%s [0,255,254,17,20,18,DAM: 0.5*1D4+1]", Line(w));
    }

    [Fact]
    public void ARangedWeaponIsNotTheMeleeOne()
    {
        var w = Armed(4);
        w.Template(Template)[10] = 5;
        w.Characters[43] = 2;
        w.Characters[46] = 2;
        w.Characters[49] = 6;
        w.Characters[52] = 3;
        Assert.Equal("format 3,4 %C%C%C%s [0,255,254,17,20,18,DAM: 1*2D6+4]", Line(w));
    }
}
