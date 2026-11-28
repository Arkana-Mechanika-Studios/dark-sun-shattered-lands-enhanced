using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The menu flag byte an object handle offers (overlay 162): the part an item record decides (sub_69761, matched C) and the part the handle and its
/// template add (sub_6983D, assembly), over <see cref="PartsWorld"/>.
/// </summary>
public sealed class ObjectMenuFlagsTests
{
    private const int Ground = 200;

    private static PartsWorld Items()
    {
        var w = new PartsWorld();
        w.Describe(3, 120, 4, 0);
        return w;
    }

    [Fact]
    public void NoItemHasNoFlags()
    {
        Assert.Equal(0, Items().World.ObjectMenu.ForItem(-1));
    }

    [Fact]
    public void APlainItemHasNoFlagsAndANamedOneGets0x80()
    {
        var w = Items();
        Assert.Equal(0, w.World.ObjectMenu.ForItem(3));
        PartsWorld.Word(w.Items, 3 * 21 + 18, 5);                                    // a name word below 0x270F
        Assert.Equal(0x80, w.World.ObjectMenu.ForItem(3));
        PartsWorld.Word(w.Items, 3 * 21 + 18, -1);                                   // negative: no name
        Assert.Equal(0, w.World.ObjectMenu.ForItem(3));
    }

    [Fact]
    public void AStackASpecialByteAndTheTemplateFlagsGive8()
    {
        var w = Items();
        PartsWorld.Word(w.Items, 3 * 21 + 6, 2);                                     // more than one: a signed compare
        Assert.Equal(8, w.World.ObjectMenu.ForItem(3));
        PartsWorld.Word(w.Items, 3 * 21 + 6, -2);
        Assert.Equal(0, w.World.ObjectMenu.ForItem(3));
        w.Item(3)[15] = 1;
        Assert.Equal(8, w.World.ObjectMenu.ForItem(3));
        w.Item(3)[15] = 0;
        w.Template(4)[0] = 0x01;                                                     // an equipment class bit of 0x13
        Assert.Equal(8, w.World.ObjectMenu.ForItem(3));
        w.Template(4)[0] = 0x04;
        Assert.Equal(0, w.World.ObjectMenu.ForItem(3));
        w.Template(4)[15] = 0x80;
        Assert.Equal(8, w.World.ObjectMenu.ForItem(3));
    }

    [Fact]
    public void ACountedItemWhoseTemplateHasTheQuantityFlagGives8AndAnItemWithNoTemplateOnlyItsOwnFields()
    {
        var w = Items();
        PartsWorld.Word(w.Items, 3 * 21 + 2, 4);
        Assert.Equal(0, w.World.ObjectMenu.ForItem(3));
        w.Template(4)[15] = 2;
        Assert.Equal(8, w.World.ObjectMenu.ForItem(3));
        PartsWorld.Word(w.Items, 3 * 21 + 10, 0x270F);                               // the template is out of range: its tests are skipped
        Assert.Equal(0, w.World.ObjectMenu.ForItem(3));
    }

    private static PartsWorld OnMap(int icon = 0)
    {
        var w = Items();
        w.Handle(Ground, ObjectKind.Item, 3);
        BinaryPrimitives.WriteUInt16LittleEndian(w.World.Actors.RecordBytes(Ground)[24..], (ushort)icon);
        return w;
    }

    [Fact]
    public void ATakeableItemIsFlaggedAndGetsItsIconFromTheActorsBitmapWhenItHasNone()
    {
        var w = OnMap(0x2222);
        Assert.Equal(ObjectMenuFlags.Takeable, w.World.ObjectMenu.For(Ground));
        Assert.Equal(0x2222, BinaryPrimitives.ReadUInt16LittleEndian(w.Item(3)[12..]));
        BinaryPrimitives.WriteUInt16LittleEndian(w.World.Actors.RecordBytes(Ground)[24..], 0x3333);
        w.World.ObjectMenu.For(Ground);
        Assert.Equal(0x2222, BinaryPrimitives.ReadUInt16LittleEndian(w.Item(3)[12..]));          // it had one
    }

    [Fact]
    public void AnItemTemplateOfClassBit0x20IsNotTakeableAndKeepsItsIconWord()
    {
        var w = OnMap(0x2222);
        w.Template(4)[8] = 0x20;
        Assert.Equal(0, w.World.ObjectMenu.For(Ground));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(w.Item(3)[12..]));
    }

    [Fact]
    public void AContainerTemplateAddsTheContainerFlag()
    {
        var w = OnMap();
        w.Template(4)[15] = 8;
        Assert.Equal(ObjectMenuFlags.Takeable | ObjectMenuFlags.Container, w.World.ObjectMenu.For(Ground));
    }

    [Fact]
    public void AUsableTemplateAddsTheUsableFlagButADoorIconKeepsOnlyIt()
    {
        var w = OnMap();
        w.Template(4)[15] = 1;
        Assert.Equal(ObjectMenuFlags.Takeable | ObjectMenuFlags.Usable, w.World.ObjectMenu.For(Ground));
        w.World.Actors.SetTemplate(Ground, 1130);                                        // the first door icon
        Assert.Equal(ObjectMenuFlags.Usable, w.World.ObjectMenu.For(Ground));
    }

    [Fact]
    public void ACreatureHandleIsFlagged8AndAnythingElseHasNoFlags()
    {
        var w = Items();
        Assert.Equal(ObjectMenuFlags.Creature, w.World.ObjectMenu.For(1));
        w.Handle(8, ObjectKind.Character, 1);
        Assert.Equal(0, w.World.ObjectMenu.For(8));
    }

    [Fact]
    public void AnItemWithNoValidTemplateOnlyGetsTheFlagsOfItsRecord()
    {
        var w = OnMap();
        PartsWorld.Word(w.Items, 3 * 21 + 10, 0x270F);
        Assert.Equal(0, w.World.ObjectMenu.For(Ground));
    }
}
