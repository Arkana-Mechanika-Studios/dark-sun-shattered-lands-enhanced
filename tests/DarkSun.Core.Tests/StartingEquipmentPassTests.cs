using DarkSun.Core.Text;
using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The equipment pass of a new party member (sub_70C51, named assembly) over <see cref="PartsWorld"/>: the items cleared for a member with no status, the class
/// equipment, and the items the class cannot use moved into the pack or handed on when the pack is full. The expectations are worked out from the assembly; the
/// original has no captured case.
/// </summary>
public sealed class StartingEquipmentPassTests
{
    private const int Weapon = 6;
    private const int WeaponHandle = 330;

    private static (PartsWorld World, StartingEquipmentPass Pass, List<(int Handle, int Template, int Priority)> Made) Make()
    {
        var w = new PartsWorld();
        var made = new List<(int, int, int)>();
        // the actors' free list and two reserved handles, as the starting equipment of the creation tests has them
        w.World.Resolver.FreeLists.Push(401, CatalogList.Reserved);
        w.World.Resolver.FreeLists.Push(400, CatalogList.Reserved);
        foreach (var handle in new[] { 72, 71, 70 })
        {
            w.World.Resolver.FreeLists.Push(handle, CatalogList.Actors);
        }
        var equipment = new StartingEquipment(w.World, CreationTables.FromExecutable(new byte[320_000]), (handle, template, priority) =>
        {
            made.Add((handle, template, priority));
            return 1;
        });
        return (w, new StartingEquipmentPass(w.World, equipment), made);
    }

    // a pack that exists, with an item parked at the last storage position
    private static void GivePack(PartsWorld w, int member, int item)
    {
        w.Describe(item, 400 + item, 3, 25);
        w.Pack(member, item);
    }

    // twelve items in a member's pack, taking storage positions 14..25
    private static void Fill(PartsWorld w, int member, int first)
    {
        var items = Enumerable.Range(first, 12).ToArray();
        foreach (var item in items)
        {
            w.Describe(item, 300 + item, 3, 14 + item - first);
        }
        w.Pack(member, items);
    }

    // the item of template 3 (which no class can use: its class mask is 0) in the weapon hand of member 0
    private static void ArmWeapon(PartsWorld w)
    {
        w.Describe(Weapon, 130, 3, 3);
        w.Handle(WeaponHandle, ObjectKind.Item, Weapon);
        PartsWorld.Word(w.Combat, 10, WeaponHandle);
    }

    // an item held by the cursor: the held owner is the guest's handle 0x20B, which no free list takes
    private static void HoldItem(PartsWorld w, int item)
    {
        var state = w.World.Inventory.State;
        state.HeldOwner = 0x20B;
        w.Handle(0x20B, ObjectKind.Item, item);
        w.World.Contents.Gather(0x20B, state.HeldGraph);
        state.HeldNode = 0;
    }

    private static int Items(PartsWorld w, int member) => w.World.Contents.Gather(member).Entries.Count(e => e.Kind == ObjectKind.Item);

    [Fact]
    public void AMemberWithNoStatusLosesItsItemsAndGetsTheClassEquipment()
    {
        var (w, pass, made) = Make();
        GivePack(w, 0, 40);
        ArmWeapon(w);
        Assert.Equal(2, Items(w, 0));
        pass.Run(0, -1);
        // the class flags 0 pick the entries 0x18 and 0x19 of the table, each made on the first free handle with the priority 7
        Assert.Equal(2, made.Count);
        Assert.All(made, m => Assert.Equal(7, m.Priority));
        Assert.Equal(0, Items(w, 0));
    }

    [Fact]
    public void AnEditedCharacterWithAStatusKeepsItsItemsAndGetsNoEquipment()
    {
        var (w, pass, made) = Make();
        GivePack(w, 0, 40);
        w.Combat[28] = 1;
        pass.Run(0, 2);
        Assert.Empty(made);
        Assert.Equal(1, Items(w, 0));
    }

    [Fact]
    public void ANewCharacterGetsTheEquipmentWhateverItsStatusButKeepsItsItems()
    {
        var (w, pass, made) = Make();
        GivePack(w, 0, 40);
        w.Combat[28] = 1;
        pass.Run(0, -1);
        Assert.Equal(2, made.Count);
        Assert.Equal(1, Items(w, 0));
    }

    [Fact]
    public void AnItemTheClassCannotUseGoesToTheFirstFreeStoragePosition()
    {
        var (w, pass, _) = Make();
        GivePack(w, 0, 40);
        ArmWeapon(w);
        w.Combat[28] = 1;
        pass.Run(0, 0);
        Assert.Equal(14, w.Item(Weapon)[17]);
        Assert.Equal(9999, BinaryPrimitives.ReadInt16LittleEndian(w.Combat.AsSpan(10)));          // the weapon hand is empty
        Assert.Equal(Weapon, w.Store.Entry(PartsWorld.PackBase).Index);                          // at the head of the pack
    }

    [Fact]
    public void AnItemTheClassCanUseStaysWhereItIs()
    {
        var (w, pass, _) = Make();
        GivePack(w, 0, 40);
        ArmWeapon(w);
        w.Combat[28] = 1;
        // the template's class word has a bit the character's class flags share
        PartsWorld.Word(w.Templates, 3 * 20 + 16, 0x40);
        PartsWorld.Word(w.Characters, 18, 0x40);
        pass.Run(0, 0);
        Assert.Equal(3, w.Item(Weapon)[17]);
        Assert.Equal(WeaponHandle, BinaryPrimitives.ReadInt16LittleEndian(w.Combat.AsSpan(10)));
    }

    [Fact]
    public void AnItemOutOfTheBodySlotsIsNotLookedAt()
    {
        var (w, pass, _) = Make();
        GivePack(w, 0, 40);
        ArmWeapon(w);
        w.Combat[28] = 1;
        // the slot byte is signed: 0xFC is -4, the lowest slot that is looked at; 0xFB is -5, which is not
        w.Item(Weapon)[17] = 0xFC;
        pass.Run(0, 0);
        Assert.Equal(14, w.Item(Weapon)[17]);
        ArmWeapon(w);
        w.Item(Weapon)[17] = 0xFB;
        pass.Run(0, 0);
        Assert.Equal(0xFB, w.Item(Weapon)[17]);
    }

    [Fact]
    public void WithNoRoomTheItemGoesToTheFirstOtherMemberWhoCanCarryItWithItsMessage()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, pass, _) = Make();
        Fill(w, 0, 10);
        GivePack(w, 1, 40);
        w.Name(1, "Yarn");
        ArmWeapon(w);
        w.Combat[28] = 1;
        pass.Run(0, 0);
        Assert.Equal(["prompt 1771 1", "message Yarn GETS ITEM"], w.Host.Log);
        Assert.Equal(Weapon, w.Store.Entry(PartsWorld.PackBase + 1).Index);
        Assert.Equal(14, w.Item(Weapon)[17]);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
    }

    [Fact]
    public void AHeldItemMakesWayByBeingDroppedAtTheSelectedMembersFeetWhenASceneRuns()
    {
        var (w, pass, _) = Make();
        Fill(w, 0, 10);
        GivePack(w, 1, 40);
        w.Name(1, "Yarn");
        ArmWeapon(w);
        w.Combat[28] = 1;
        w.Describe(4, 55, 3, 0);
        HoldItem(w, 4);
        w.World.SceneMode = 1;
        w.World.Registers.SelectedActor = 2;
        w.World.Actors.SetCachedPosition(2, 70, 80);
        var creations = new List<string>();
        w.Handle(343, ObjectKind.Item, 9);
        w.World.ItemTrade.Create = (template, handle, x, y, z, placementClass, flags) =>
        {
            creations.Add($"create {template} {handle} {x} {y} {z} {placementClass} {flags}");
            return 343;
        };
        pass.Run(0, 0);
        // the drop is never in a scene's flags (8, not 11), and the weapon, now the held item, is handed on
        Assert.Equal(["create 55 -1 70 80 0 0 8"], creations);
        Assert.Equal(Weapon, w.Store.Entry(PartsWorld.PackBase + 1).Index);
    }

    [Fact]
    public void AHeldItemMakesWayByBeingReleasedWhenNoSceneRuns()
    {
        var (w, pass, _) = Make();
        Fill(w, 0, 10);
        GivePack(w, 1, 40);
        ArmWeapon(w);
        w.Combat[28] = 1;
        w.Describe(4, 55, 3, 0);
        HoldItem(w, 4);
        w.World.SceneMode = 0;
        var before = w.Store.FreeItemRecord;
        pass.Run(0, 0);
        // the held item's record went back to the pool, and the weapon went on to member 1
        Assert.NotEqual(before, w.Store.FreeItemRecord);
        Assert.Equal(Weapon, w.Store.Entry(PartsWorld.PackBase + 1).Index);
    }
}
