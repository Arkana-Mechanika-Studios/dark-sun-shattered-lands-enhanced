using DarkSun.Core.Text;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The rows that describe an item (sub_7B55F, assembly), the attack lines of an actor (sub_7B39C, assembly) and the class line (sub_7B881, assembly) over
/// <see cref="PartsWorld"/> and a window that logs what is drawn.
/// </summary>
public sealed class InterfaceRowsTests
{
    private const int Sword = 5;
    private const int SwordTemplate = 2;
    private const int Held = 310;

    // item 5: a +1 "Test Blade" of template 2 (range 1, rate 3, 1D8, damage bonus 2, class 0)
    private static PartsWorld WorldWithSword()
    {
        var w = new PartsWorld();
        w.Describe(Sword, 100, SwordTemplate, 0);
        PartsWorld.Word(w.Items, Sword * 21 + 18, 1);
        w.NameEntry(1, "Test Blade");
        w.Items[Sword * 21 + 20] = 1;
        var template = w.Template(SwordTemplate);
        template[10] = 1;
        template[11] = 3;
        template[12] = 8;
        template[13] = 1;
        template[14] = 2;
        return w;
    }

    [Fact]
    public void AnItemWithNoActorShowsItsNameAndTheTemplatesOwnDamage()
    {
        var w = WorldWithSword();
        var canvas = new PartsCanvas();
        Assert.Equal(2, w.World.ItemRows.Draw(canvas, Sword, 4, 10, 0x81, 0x96, 0x270F));
        Assert.Equal(["text 4,10 129/150 '+1 Test Blade'", "text 4,17 129/150 '1.5*1D8+3'"], canvas.Log);
    }

    [Fact]
    public void APartyMemberAddsItsBlowsAndItsStrengthBonus()
    {

        var w = WorldWithSword();
        w.Characters[42] = 4;                                                        // the character record's blows
        w.Combat[34] = 17;                                                           // strength 17: a damage bonus of 1
        var canvas = new PartsCanvas();
        Assert.Equal(2, w.World.ItemRows.Draw(canvas, Sword, 4, 10, 0x81, 0x96, 0));
        Assert.Equal(["text 4,10 129/150 '+1 Test Blade'", "text 4,17 129/150 '2*1D8+4'"], canvas.Log);
    }

    [Fact]
    public void ARangedWeaponKeepsItsOwnRateAndAnUnenchantedOneItsSizeModifier()
    {
        var w = WorldWithSword();
        w.Items[Sword * 21 + 20] = 0;
        w.Template(SwordTemplate)[10] = 5;                                           // a range above 1: the template's rate and no strength
        w.Combat[34] = 17;
        var canvas = new PartsCanvas();
        Assert.Equal(2, w.World.ItemRows.Draw(canvas, Sword, 4, 10, 0x81, 0x96, 0));
        Assert.Equal("text 4,17 129/150 '1.5*1D8'", canvas.Log[1]);                  // 2 + 0 - 2 (the size modifier of class 0)
    }

    [Fact]
    public void ACreatureOfTheMapGetsTheNameOnly()
    {
        var w = WorldWithSword();
        w.Handle(4, ObjectKind.Combatant, 4);
        var canvas = new PartsCanvas();
        Assert.Equal(1, w.World.ItemRows.Draw(canvas, Sword, 4, 10, 0x81, 0x96, 4));
        Assert.Single(canvas.Log);
    }

    [Fact]
    public void AnItemWithNoNameShowsTheDamageAtTheTopAndATemplateOutOfRangeNothing()
    {
        var w = WorldWithSword();
        PartsWorld.Word(w.Items, Sword * 21 + 18, 0x270F);
        var canvas = new PartsCanvas();
        Assert.Equal(1, w.World.ItemRows.Draw(canvas, Sword, 4, 10, 0x81, 0x96, 0x270F));
        Assert.Equal(["text 4,10 129/150 '1.5*1D8+3'"], canvas.Log);
        PartsWorld.Word(w.Items, Sword * 21 + 10, 0x270F);
        canvas.Log.Clear();
        Assert.Equal(0, w.World.ItemRows.Draw(canvas, Sword, 4, 10, 0x81, 0x96, 0x270F));
        Assert.Empty(canvas.Log);
    }

    [Fact]
    public void AnItemWithoutAnEnchantmentShowsTheNameAlone()
    {
        var w = WorldWithSword();
        w.Items[Sword * 21 + 20] = 0;
        var canvas = new PartsCanvas();
        w.World.ItemRows.Draw(canvas, Sword, 4, 10, 0x81, 0x96, 0x270F);
        Assert.Equal("text 4,10 129/150 'Test Blade'", canvas.Log[0]);
    }

    // member 0 holds item 5 in the weapon hand
    private static PartsWorld Armed()
    {
        var w = WorldWithSword();
        w.Handle(Held, ObjectKind.Item, Sword);
        PartsWorld.Word(w.Combat, 10, Held);
        w.Characters[42] = 4;
        w.Combat[34] = 17;
        return w;
    }

    [Fact]
    public void AMeleeWeaponIsDrawnWithItsRowsAndTheFirstAttackSlotIsLeftOut()
    {

        var w = Armed();
        w.Characters[43] = 1;                                                        // the first attack slot would show 1D4
        w.Characters[46] = 1;
        w.Characters[49] = 4;
        var canvas = new PartsCanvas();
        Assert.Equal(2, w.World.AttackLines.Draw(canvas, 0, 4, 10, 0x81, 0x96));
        Assert.Equal(["text 4,10 129/150 '+1 Test Blade'", "text 4,17 129/150 '2*1D8+4'"], canvas.Log);
    }

    [Fact]
    public void WithoutAMeleeWeaponThePartyMembersAttackSlotsAreListed()
    {
        var w = Armed();
        PartsWorld.Word(w.Combat, 10, 9999);                                         // nothing in the hand
        w.Characters[43] = 1;
        w.Characters[46] = 1;
        w.Characters[49] = 4;
        w.Characters[44] = 5;
        w.Characters[47] = 2;
        w.Characters[50] = 6;
        w.Characters[53] = 1;
        var canvas = new PartsCanvas();
        Assert.Equal(2, w.World.AttackLines.Draw(canvas, 0, 4, 10, 0x81, 0x96));
        Assert.Equal(["text 4,10 129/150 '<1D4+1>'", "text 4,17 129/150 '<2.5*2D6+2>'"], canvas.Log);   // the strength bonus 1 is added to each
    }

    [Fact]
    public void AnActorOutsideThePartyGetsOnlyTheWeaponRows()
    {
        var w = Armed();
        w.Handle(4, ObjectKind.Combatant, 4);
        PartsWorld.Word(w.Combat, 4 * 58 + 10, Held);
        PartsWorld.Word(w.Combat, 4 * 58 + 4, 4);
        w.Characters[4 * 71 + 43] = 1;
        var canvas = new PartsCanvas();
        Assert.Equal(1, w.World.AttackLines.Draw(canvas, 4, 4, 10, 0x81, 0x96));
        Assert.Equal(["text 4,10 129/150 '+1 Test Blade'"], canvas.Log);
    }

    // a character record with its classes
    private static byte[] Classes(params int[] ids)
    {
        var record = new byte[71];
        for (var i = 0; i < ids.Length; i++)
        {
            record[33 + i] = (byte)ids[i];
        }
        return record;
    }

    private static readonly string[] ClassNames = ["Fighter", "Cleric", "Thief", "Ranger"];

    [Fact]
    public void OneClassIsAFormatWithThreeColourRemaps()
    {
        var w = WorldWithSword();
        var canvas = new PartsCanvas();
        new ClassLine(w.World.InterfaceData!).Draw(canvas, Classes(2), 7, 8, ClassNames, true);
        Assert.Equal(["format 7,8 %C%C%C%s [0,255,254,64,20,18,Cleric]"], canvas.Log);
    }

    [Fact]
    public void TwoAndThreeClassesAreJoinedBySlashesEachInItsColour()
    {
        var w = WorldWithSword();
        var canvas = new PartsCanvas();
        var line = new ClassLine(w.World.InterfaceData!);
        line.Draw(canvas, Classes(1, 4), 7, 8, ClassNames, true);
        line.Draw(canvas, Classes(1, 3, 4), 7, 8, ClassNames, true);
        Assert.Equal(
            [
                "format 7,8 %C%C%C%s%C/%C%s [0,255,254,39,20,18,Fighter,254,17,254,56,Ranger]",
                "format 7,8 %C%C%C%s%C/%C%s%C/%C%s [0,255,254,39,20,18,Fighter,254,17,254,77,Thief,254,17,254,56,Ranger]",
            ],
            canvas.Log);
    }

    [Fact]
    public void WithoutTheColourWindowEveryNameTakesTheTextColour()
    {
        var w = WorldWithSword();
        var canvas = new PartsCanvas();
        new ClassLine(w.World.InterfaceData!).Draw(canvas, Classes(1, 2), 7, 8, ClassNames, false);
        Assert.Equal(["format 7,8 %C%C%C%s%C/%C%s [0,255,254,17,20,18,Fighter,254,17,254,17,Cleric]"], canvas.Log);
    }

    [Fact]
    public void ACharacterWithoutAFirstClassDrawsNothing()
    {
        var w = WorldWithSword();
        var canvas = new PartsCanvas();
        new ClassLine(w.World.InterfaceData!).Draw(canvas, Classes(0, 2), 7, 8, ClassNames, true);
        Assert.Empty(canvas.Log);
    }

    // item 3 in member 0's pack, template 4 (class nibble 0 = wooden), named "Club"
    private static PartsWorld WithClub()
    {
        var w = new PartsWorld();
        w.Describe(3, 120, 4, 14);
        PartsWorld.Word(w.Items, 3 * 21 + 18, 2);
        w.NameEntry(2, "Club");
        return w;
    }

    [Fact]
    public void TheHeldItemIsNamedWithItsMaterial()
    {
        var w = WithClub();
        w.Hold(3);
        w.World.Contents.Gather(PartsWorld.Held, w.World.Inventory.State.HeldGraph);
        w.World.Inventory.State.HeldNode = 0;
        Assert.Equal("Wooden Club", w.World.ItemHover.Describe(ItemHover.HeldCell));
        Assert.Equal(["inventory message Wooden Club"], w.Host.Log);
    }

    [Fact]
    public void AMaterialClassOf6OrMoreAndABitOf0x40GiveNoMaterial()
    {
        var w = WithClub();
        w.Hold(3);
        w.World.Contents.Gather(PartsWorld.Held, w.World.Inventory.State.HeldGraph);
        w.World.Inventory.State.HeldNode = 0;
        w.Template(4)[8] = 6;
        Assert.Equal("Club", w.World.ItemHover.Describe(0));
        w.Template(4)[8] = 0x40;
        Assert.Equal("Club", w.World.ItemHover.Describe(0));
        w.Template(4)[8] = 0x45;
        Assert.Equal("Club", w.World.ItemHover.Describe(0));
        w.Template(4)[8] = 4;
        Assert.Equal("Metal Club", w.World.ItemHover.Describe(0));
        PartsWorld.Word(w.Items, 3 * 21 + 10, 0x270F);
        Assert.Equal("Club", w.World.ItemHover.Describe(0));
        PartsWorld.Word(w.Items, 3 * 21 + 10, 4);
        PartsWorld.Word(w.Items, 3 * 21 + 18, 0x270F);
        Assert.Equal("Metal ", w.World.ItemHover.Describe(0));
        PartsWorld.Word(w.Items, 3 * 21 + 18, -1);
        Assert.Equal("Metal ", w.World.ItemHover.Describe(0));
    }

    [Fact]
    public void ACellOfTheCharactersMapAndOneOfTheSecondaryOwnerAreLookedUpInTheirGraphs()
    {
        var w = WithClub();
        w.Pack(0, 3);
        var state = w.World.Inventory.State;
        var list = w.World.Contents.Gather(0, state.CharacterGraphs[0]);
        var node = Enumerable.Range(0, list.Count).First(i => list[i].Kind == ObjectKind.Item);
        state.SelectedActor = 0;
        state.CellMap[9] = (short)node;
        Assert.Equal("Wooden Club", w.World.ItemHover.Describe(9));
        var secondary = new byte[InventoryState.GraphBytes];
        w.World.Contents.Gather(0, secondary);
        w.World.ItemHover.SecondaryGraph = secondary;
        w.World.ItemHover.SecondaryNodes[2] = (short)node;
        Assert.Equal("Wooden Club", w.World.ItemHover.Describe(32));
    }
}
