using DarkSun.Core.Text;
using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The held item's hand-over (overlay 177) over <see cref="PartsWorld"/>: the item template of a handle, dropping into the view, giving to a party member,
/// an actor taking an item from the one it greets, picking an item up from the map and the click dispatch. Expectations are worked out from the matched C of
/// sub_7C458, sub_7C530, sub_7C549, sub_7C5F0, sub_7C86D and sub_7CA20 and the assembly of sub_7C0D5 and sub_7C940.
/// </summary>
public sealed class ItemTradeTests
{
    private const int Ground = 200;
    private const int NewObject = 343;

    private sealed class Creations
    {
        public List<string> Log { get; } = [];
        public int Result { get; set; } = NewObject;
    }

    private static (PartsWorld World, Creations Creations) Trade()
    {
        var w = new PartsWorld();
        var creations = new Creations();
        w.Handle(NewObject, ObjectKind.Item, 9);
        w.World.ItemTrade.Create = (template, handle, x, y, z, placementClass, flags) =>
        {
            creations.Log.Add($"create {template} {handle} {x} {y} {z} {placementClass} {flags}");
            return creations.Result;
        };
        return (w, creations);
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

    // a pack with one item at a storage position out of the way, so that the member has a pack to put things in
    private static void GivePack(PartsWorld w, int member, int item)
    {
        w.Describe(item, 400 + item, 3, 2);
        w.Pack(member, item);
    }

    // ---- sub_7BEE0 (differential object-act-v1)

    private static List<string> RecordSteps(PartsWorld w, bool useWith, int flag)
    {
        var log = new List<string>();
        w.World.ItemTrade.Steps = new ActAtSteps(h => { log.Add($"instantiate {h}"); return 0; }, h => log.Add($"pick up {h}"), (x, y) => { log.Add($"flag {x} {y}"); return flag; },
            (x, y) => log.Add($"drop {x} {y}"), (a, o, h) => { log.Add($"use {a} {o} {h}"); return useWith; }, (x, y, h) => log.Add($"trade {x} {y} {h}"));
        return log;
    }

    [Fact]
    public void AnActionWithAnItemHeldTriesTheUseWithScriptBeforeTheTrade()
    {
        var (w, _) = Trade();
        w.Handle(Ground, ObjectKind.Combatant, 0);
        w.World.Inventory.State.HeldNode = 0;
        var log = RecordSteps(w, useWith: false, flag: 0);
        w.World.ItemTrade.ActAt(Ground, 40, 50);
        Assert.Equal([$"use {w.World.Registers.SelectedActor} {w.World.Inventory.State.HeldOwner} {Ground}", $"trade 40 50 {Ground}"], log);
        log = RecordSteps(w, useWith: true, flag: 0);
        w.World.ItemTrade.ActAt(Ground, 40, 50);
        Assert.Single(log);
    }

    [Fact]
    public void AnActionWithAnItemHeldAndNoObjectDropsItUnlessTheTileIsBlocked()
    {
        var (w, _) = Trade();
        w.World.Inventory.State.HeldNode = 0;
        var log = RecordSteps(w, useWith: false, flag: 0);
        w.World.ItemTrade.ActAt(-1, 40, 50);
        Assert.Equal(["flag 2 3", "drop 40 50"], log);
        log = RecordSteps(w, useWith: false, flag: 0x40);
        w.World.ItemTrade.ActAt(-1, 40, 50);
        Assert.Equal(["flag 2 3"], log);
    }

    // ---- sub_7CA20

    [Fact]
    public void AnItemHandleStandsForItsTemplateAndAnyOtherObjectFor9999()
    {
        var (w, _) = Trade();
        w.Describe(3, 120, 6, 0);
        w.Handle(Ground, ObjectKind.Item, 3);
        Assert.Equal(6, w.World.ItemTrade.ResolveItemTemplate(Ground));
        Assert.Equal(0x270F, w.World.ItemTrade.ResolveItemTemplate(1));
    }

    [Fact]
    public void AHandleWithNoRecordsIsInstantiatedFromItsActorTemplateAndVisibleClass()
    {
        var (w, _) = Trade();
        var calls = new List<string>();
        w.World.ItemTrade.Instantiate = (handle, resource, priority) =>
        {
            calls.Add($"{handle} {resource} {priority}");
            w.Describe(3, 120, 6, 0);
            w.Handle(handle, ObjectKind.Item, 3);
            return 0;
        };
        w.World.Actors.SetTemplate(Ground, -1130);
        w.World.Actors.SetVisibleIndex(Ground, 2);
        var visible = new byte[VisibleObjects.Capacity * VisibleObjects.RecordSize];
        visible[2 * VisibleObjects.RecordSize + 5] = 0x4B;
        w.World.Resolver.Visible.Load(visible);
        Assert.Equal(6, w.World.ItemTrade.ResolveItemTemplate(Ground));
        Assert.Equal(["200 -1130 3"], calls);
    }

    [Fact]
    public void ANeededInstantiatorThatIsNotAttachedIsReported()
    {
        var (w, _) = Trade();
        Assert.Throws<ScriptUnsupportedException>(() => w.World.ItemTrade.ResolveItemTemplate(Ground));
    }

    [Fact]
    public void TheWorldRequestHostAnswersTheTemplateFromTheItemTradeAndDelegatesTheDevices()
    {
        var (w, _) = Trade();
        w.Describe(3, 120, 6, 0);
        w.Handle(Ground, ObjectKind.Item, 3);
        var host = new WorldRequestHost(w.World);
        Assert.Equal(6, host.ResolveItemTemplate(Ground));
        Assert.Equal(0x270F, host.ResolveItemTemplate(1));
        Assert.Equal(0, host.AnimationSelector(5, 2));           // no animation cache attached: the null devices answer
        Assert.Equal(-1, host.CreateView(1, 2, 3));
    }

    // ---- sub_7C458

    [Fact]
    public void DroppingMakesAnObjectOfTheItemsExternalIdAndMovesTheHeldRecordUnderIt()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Item(4)[16] = 2;
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;
        w.World.ItemTrade.DropHeld(100, 60, true);
        Assert.Equal(["create 55 -1 100 60 0 2 11"], creations.Log);
        Assert.Equal((ObjectKind.Item, 4), w.Store.Entry(NewObject));
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
    }

    [Fact]
    public void DroppingOutsideASceneUsesTheCreationFlagsWithoutThree()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.ItemTrade.DropHeld(1, 2, false);
        Assert.Equal(["create 55 -1 1 2 0 0 8"], creations.Log);
    }

    [Fact]
    public void ADropThatCannotCreateAnObjectKeepsTheHeldItem()
    {
        var (w, creations) = Trade();
        creations.Result = -1;
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;
        w.World.ItemTrade.DropHeld(1, 2, false);
        Assert.Equal(0, w.World.Inventory.State.HeldNode);
        Assert.Equal((ObjectKind.Item, 4), w.Store.Entry(PartsWorld.Held));
    }

    // ---- sub_7C530

    [Fact]
    public void OpeningTheInventoryByTradeMarksItAndOpensTheCharacterScreen()
    {
        var (w, _) = Trade();
        w.World.ItemTrade.OpenInventory(2);
        Assert.True(w.World.ItemTrade.InventoryFromTrade);
        Assert.Equal(CharacterScreen.Inventory, w.World.Screens.Open);
        Assert.Equal(2, w.World.Screens.Actor);
        Assert.Equal(InventoryState.NoSecondary, w.World.Inventory.State.SecondaryOwner);
    }

    // ---- sub_7C5F0

    [Fact]
    public void ANumberThatIsNoMemberDoesNothing()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.ItemTrade.GiveHeldToMember(4);
        w.World.ItemTrade.GiveHeldToMember(-1);
        Assert.Empty(w.Host.Log);
        Assert.Empty(creations.Log);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
    }

    [Fact]
    public void AnItemTooBigToCarryIsDroppedAtTheSelectedMembersFeetWithItsMessage()
    {

        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Template(3)[8] = 0x20;
        w.Hold(4);
        w.World.Registers.SelectedActor = 1;
        w.World.Actors.SetCachedPosition(1, 50, 60);
        w.World.Actors.SetCachedPosition(0, 10, 20);
        w.World.ItemTrade.GiveHeldToMember(0);
        Assert.Equal(["create 55 -1 50 60 0 0 8"], creations.Log);          // DS:1168 is 0: the selected member's place
        Assert.Equal(["prompt 1771 1", ("message " + OriginalText.Get(OriginalMessage.TooBigToCarry))], w.Host.Log);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
    }

    // orig: sub_758B1 exe 0x6C6F1, overlay offset 0xE38 (DROP 0x33F4): sub_7C458(x, y of the member, 0), sub_6C103(0x11771), sub_76FE8; the window is not shown again
    [Fact]
    public void TheInventorysDropPutsTheHeldItemOnTheGroundAtTheSelectedMembersPlaceAndGivesBackTheArrow()
    {
        var (w, creations) = Trade();
        w.World.Screens.OpenInventory(0);
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;                               // DS:17A0, as a pick up leaves it
        w.World.Registers.SelectedActor = 1;
        w.World.Actors.SetCachedPosition(1, 50, 60);
        w.World.Actors.SetCachedPosition(0, 10, 20);
        w.Host.Log.Clear();

        var result = w.World.Screens.Control(CharacterScreens.DropButton, CharacterScreens.LeftClick, 0);

        Assert.Equal(ScreenResult.Drawn, result);
        Assert.Equal(["create 55 -1 50 60 0 0 8"], creations.Log);          // out of the scene; DS:1168 is 0: the selected member's place
        Assert.Equal(["prompt 1771 1"], w.Host.Log);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
    }

    [Fact]
    public void WithFollowersPlacedTheMembersOwnPlaceIsUsed()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Template(3)[8] = 0x10;
        w.Hold(4);
        w.World.PlaceFollowers = true;
        w.World.Actors.SetCachedPosition(1, 50, 60);
        w.World.Actors.SetCachedPosition(0, 10, 20);
        w.World.ItemTrade.GiveHeldToMember(0);
        Assert.Equal(["create 55 -1 10 20 0 0 8"], creations.Log);
    }

    [Fact]
    public void AMemberWithRoomTakesTheItemIntoTheFirstFreeStoragePositionWithoutAMessage()
    {
        var (w, _) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Describe(5, 56, 3, 14);
        w.Pack(0, 5);
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;
        w.World.ItemTrade.GiveHeldToMember(0);
        Assert.Equal(["prompt 1771 1"], w.Host.Log);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
        Assert.Equal(15, w.Item(4)[17]);                                    // 14 is taken: the first free one
        Assert.Equal(4, w.Store.Entry(PartsWorld.PackBase).Index);          // at the head of the member's pack
    }

    [Fact]
    public void AFullMemberHandsItToTheFirstActiveMemberWithRoomAndTheMessageNamesTheReceiver()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, _) = Trade();
        Fill(w, 0, 10);
        w.Characters[71 + 16] = 0;                                          // member 1 is not active
        GivePack(w, 2, 40);
        w.Name(2, "Yarn");
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.ItemTrade.GiveHeldToMember(0);
        Assert.Equal(["prompt 1771 1", "message Yarn GETS ITEM"], w.Host.Log);
        Assert.Equal(4, w.Store.Entry(PartsWorld.PackBase + 2).Index);
        Assert.Equal(14, w.Item(4)[17]);
        Assert.Equal(40, w.Item(4)[4]);                                     // linked in front of the item the member had
    }

    [Fact]
    public void WhenNobodyHasRoomTheItemIsDroppedAndTheMessageSaysSo()
    {

        var (w, creations) = Trade();
        Fill(w, 0, 10);
        Fill(w, 1, 22);
        Fill(w, 2, 34);
        Fill(w, 3, 46);
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.SceneMode = 1;
        w.World.Registers.SelectedActor = 2;
        w.World.Actors.SetCachedPosition(2, 70, 80);
        w.World.ItemTrade.GiveHeldToMember(0);
        Assert.Equal(["create 55 -1 70 80 0 0 11"], creations.Log);          // in a scene (DS:0BC9 == 1) the flags include 3
        Assert.Equal(["prompt 1771 1", ("message " + OriginalText.Get(OriginalMessage.TooManyItems))], w.Host.Log);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
    }

    // ---- sub_7C86D

    [Fact]
    public void AnActorThatGreetsTakesTheFirstItemOfTheTargetIntoAFreePosition()
    {
        var (w, _) = Trade();
        w.Describe(5, 56, 3, 14);
        w.Pack(0, 5);
        w.Describe(20, 57, 3, 3);
        w.Pack(1, 20);
        w.World.ItemTrade.Greeted(0, 1);
        Assert.Equal(15, w.Item(20)[17]);
        Assert.Equal(20, w.Store.Entry(PartsWorld.PackBase).Index);
        Assert.Equal(9999, BinaryPrimitives.ReadInt16LittleEndian(w.Combat.AsSpan(58 + 12)));      // member 1 holds nothing now
    }

    [Fact]
    public void AnActorWithNoFreePositionTakesNothing()
    {
        var (w, _) = Trade();
        Fill(w, 0, 10);
        w.Describe(40, 57, 3, 3);
        w.Pack(1, 40);
        w.World.ItemTrade.Greeted(0, 1);
        Assert.Equal(3, w.Item(40)[17]);
        Assert.Equal(40, w.Store.Entry(PartsWorld.PackBase + 1).Index);
    }

    // ---- sub_7C0D5

    private static void PlaceOnMap(PartsWorld w, int item, int id, int template, int icon, int count = 1)
    {
        w.Describe(item, id, template, 0, count);
        w.Handle(Ground, ObjectKind.Item, item);
        BinaryPrimitives.WriteUInt16LittleEndian(w.World.Actors.RecordBytes(Ground)[24..], (ushort)icon);
    }

    [Fact]
    public void PickingUpAnItemFromTheMapHoldsItAndGivesItTheActorsBitmapAsItsIcon()
    {
        var (w, _) = Trade();
        PlaceOnMap(w, 30, 120, 3, 0x1234);
        w.World.ItemTrade.PickUp(Ground);
        Assert.Equal((ObjectKind.Item, 30), w.Store.Entry(PartsWorld.Held));
        Assert.Equal(0, w.World.Inventory.State.HeldNode);
        Assert.Equal(0x1234, BinaryPrimitives.ReadUInt16LittleEndian(w.Item(30)[12..]));
        Assert.Empty(w.Host.Log);
        Assert.Equal(0u, w.World.Inventory.State.Currency);
    }

    [Fact]
    public void MoneyIsAddedToTheCurrencyTimesItsQuantityWhenTheTemplateSaysSoAndThePickUpMessageIsPrinted()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, _) = Trade();
        PlaceOnMap(w, 30, 0x569, 3, 7, 3);
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(30)[6..], 10);
        w.Template(3)[15] = 2;
        w.World.ItemTrade.PickUp(Ground);
        Assert.Equal(30u, w.World.Inventory.State.Currency);
        Assert.Equal(["message YOU FIND 30$"], w.Host.Log);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
        Assert.Equal(ObjectKind.None, w.Store.Entry(PartsWorld.Held).Kind);          // the held object is freed
    }

    [Fact]
    public void ALooseCoinAddsItsValueOnlyAndAnythingElseIsNotMoney()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, _) = Trade();
        PlaceOnMap(w, 30, 0x577, 3, 7, 3);
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(30)[6..], 25);
        w.World.ItemTrade.PickUp(Ground);
        Assert.Equal(25u, w.World.Inventory.State.Currency);
        Assert.Equal(["message YOU FIND 25$"], w.Host.Log);
        var (v, _) = Trade();
        PlaceOnMap(v, 31, 0x56E, 3, 7);
        v.World.ItemTrade.PickUp(Ground);
        Assert.Equal(0u, v.World.Inventory.State.Currency);
        Assert.Empty(v.Host.Log);
    }

    [Fact]
    public void ANegativeValueIsSignExtendedIntoTheCurrency()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var (w, _) = Trade();
        PlaceOnMap(w, 30, 0x568, 3, 7);
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(30)[6..], -5);
        w.World.Inventory.State.Currency = 100;
        w.World.ItemTrade.PickUp(Ground);
        Assert.Equal(95u, w.World.Inventory.State.Currency);
        Assert.Equal(["message YOU FIND 65531$"], w.Host.Log);                       // printed as an unsigned word
    }

    // ---- sub_7C940

    [Fact]
    public void ClickingAnItemObjectWithAnItemInHandDropsItPicksTheOtherUpAndNotifiesTheScripts()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        PlaceOnMap(w, 30, 120, 3, 0x1234);
        w.World.SceneMode = 1;
        w.World.Registers.SelectedActor = 2;
        w.World.ItemTrade.Dispatch(100, 60, Ground);
        Assert.Equal(["create 55 -1 100 60 0 0 11"], creations.Log);
        Assert.Equal((ObjectKind.Item, 30), w.Store.Entry(PartsWorld.Held));
        Assert.Equal(["putdown 2 342"], w.Host.Log);
    }

    [Fact]
    public void ClickingAPartyMemberGivesTheHeldItemToIt()
    {
        var (w, _) = Trade();
        w.Describe(4, 55, 3, 0);
        GivePack(w, 2, 40);
        w.Hold(4);
        w.World.ItemTrade.Dispatch(0, 0, 2);
        Assert.Equal(4, w.Store.Entry(PartsWorld.PackBase + 2).Index);
    }

    [Fact]
    public void ClickingACreatureThatIsNoPartyMemberDoesNothing()
    {
        var (w, creations) = Trade();
        w.Handle(7, ObjectKind.Combatant, 5);
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.ItemTrade.Dispatch(0, 0, 7);
        Assert.Empty(creations.Log);
        Assert.Empty(w.Host.Log);
    }

    [Fact]
    public void ClickingAnyOtherObjectDropsTheItemAtThePoint()
    {
        var (w, creations) = Trade();
        w.Handle(8, ObjectKind.Character, 1);
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.ItemTrade.Dispatch(7, 9, 8);
        Assert.Equal(["create 55 -1 7 9 0 0 8"], creations.Log);
    }

    [Fact]
    public void AHandleWithNoRecordsThatCannotBeInstantiatedEndsTheClickAndOneThatCanIsClickedAgain()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.ItemTrade.Instantiate = (handle, resource, priority) => 1;
        w.World.ItemTrade.Dispatch(7, 9, Ground);
        Assert.Empty(creations.Log);
        w.World.ItemTrade.Instantiate = (handle, resource, priority) => 0;      // it works but leaves no record: any other kind
        w.World.ItemTrade.Dispatch(7, 9, Ground);
        Assert.Equal(["create 55 -1 7 9 0 0 8"], creations.Log);
    }

    // ---- sub_7BF4B

    [Fact]
    public void AModeThreeClickWithAnItemInHandRunsTheUseWithScriptFirst()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;
        PlaceOnMap(w, 30, 120, 3, 0x1234);
        w.World.Registers.SelectedActor = 1;
        w.Host.UseWithRuns = true;
        Assert.True(w.World.ItemTrade.ActAt(Ground, 100, 60));
        Assert.Equal(["usewith 1 342 200"], w.Host.Log);
        Assert.Empty(creations.Log);
    }

    [Fact]
    public void AModeThreeClickOnAnItemWithoutAUseWithScriptSwapsTheItems()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;
        PlaceOnMap(w, 30, 120, 3, 0x1234);
        w.World.SceneMode = 1;
        w.World.Registers.SelectedActor = 2;
        w.World.ItemTrade.ActAt(Ground, 100, 60);
        Assert.Equal(["create 55 -1 100 60 0 0 11"], creations.Log);
        Assert.Equal((ObjectKind.Item, 30), w.Store.Entry(PartsWorld.Held));
    }

    [Fact]
    public void AModeThreeClickOnAnItemOfClassBit20OrAnyOtherObjectIsNoTrade()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;
        PlaceOnMap(w, 30, 120, 5, 0x1234);
        w.Template(5)[8] = 0x20;
        Assert.True(w.World.ItemTrade.ActAt(Ground, 100, 60));
        w.Handle(8, ObjectKind.Character, 1);
        Assert.True(w.World.ItemTrade.ActAt(8, 100, 60));
        Assert.Empty(creations.Log);
    }

    [Fact]
    public void AModeThreeClickOnOpenGroundDropsTheItemAndOnBlockedGroundDoesNot()
    {
        var (w, creations) = Trade();
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;
        w.World.ItemTrade.ActAt(-1, 100, 60);                                   // no map: every tile has flag 0x40
        Assert.Empty(creations.Log);
        w.World.Map = new RegionGrid(new byte[RegionGrid.Width * RegionGrid.Height]);
        w.World.ItemTrade.ActAt(-1, 100, 60);
        Assert.Equal(["create 55 -1 100 60 0 0 11"], creations.Log);
    }

    [Fact]
    public void AModeThreeClickWithNothingInHandPicksTheItemUp()
    {
        var (w, _) = Trade();
        PlaceOnMap(w, 30, 120, 3, 0x1234);
        Assert.True(w.World.ItemTrade.ActAt(Ground, 100, 60));
        Assert.Equal((ObjectKind.Item, 30), w.Store.Entry(PartsWorld.Held));
    }

    // ---- 3972:000C

    // orig: sub_742A5 sets 3972:000C = 0x20A at start-up; 0x208 is the script engine's reference handle, re-pointed by every reference-field read
    [Fact]
    public void ItemScriptsPutTheItemUnderTheTemporaryHandleNotTheScriptReference()
    {
        var w = new PartsWorld();
        Assert.Equal(0x20A, w.World.ItemUse.ScratchHandle);
        Assert.NotEqual(ObjectStore.ReferenceHandle, w.World.ItemUse.ScratchHandle);
    }

    // ---- sub_758B1, a modified click on another member's portrait with an item held

    [Fact]
    public void AModifiedClickOnAnotherMembersPortraitGivesTheHeldItemToIt()
    {
        var (w, _) = Trade();
        w.World.ItemTrade.OpenInventory(2);
        w.Describe(4, 55, 3, 0);
        w.Describe(5, 56, 3, 14);
        w.Pack(0, 5);
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;
        Assert.Equal(ScreenResult.Handled, w.World.Screens.Portrait(0, 8));
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
        Assert.Equal(15, w.Item(4)[17]);
    }

    [Fact]
    public void AModifiedClickOnAFullMembersPortraitKeepsTheItemInHand()
    {
        var (w, _) = Trade();
        w.World.ItemTrade.OpenInventory(2);
        Fill(w, 0, 10);
        w.Describe(4, 55, 3, 0);
        w.Hold(4);
        w.World.Inventory.State.HeldNode = 0;
        Assert.Equal(-1, w.World.Inventory.FreeStoragePosition(0));
        Assert.Equal(ScreenResult.Handled, w.World.Screens.Portrait(0, 8));
        Assert.Equal(0, w.World.Inventory.State.HeldNode);
        Assert.Equal((ObjectKind.Item, 4), w.Store.Entry(PartsWorld.Held));
    }
}
