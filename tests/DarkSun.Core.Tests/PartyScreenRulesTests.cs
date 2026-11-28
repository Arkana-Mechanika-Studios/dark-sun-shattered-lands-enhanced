using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;
using static DarkSun.Core.Tests.Step6ScontainerTests;

namespace DarkSun.Core.Tests;

/// <summary>
/// The party screens' rules, from the original's code (overlays 154, 191, 193, 196 and 198): the psionic power list and the out-of-play test of the
/// spell screen, the action table's clearing, the class gate of the class picker and the secondary owner's cells (numbering, pages, picking). The
/// original has no captured cases for these functions.
/// </summary>
public sealed class PartyScreenRulesTests
{
    // ---- a world of four party members (handles 0..3, character i) for the spell screen's rules

    internal static GameWorld PartyWorld(ExecutablePowerTable? table = null, ActorEffects? effects = null)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 71] = 4;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        types[71] = (byte)ObjectKind.Character;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        for (var h = 0; h < 4; h++)
        {
            catalog[h * 3] = (byte)ObjectKind.Combatant;
            catalog[h * 3 + 1] = (byte)h;
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 58, 1, 71, 1]), catalog, [null, new byte[4 * 58], null, new byte[4 * 71], null]);
        return new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { })) { PowerTable = table, Effects = effects };
    }

    // the psionic block of 3FB9: records of 8 bytes, the group byte at +3
    internal static ExecutablePowerTable Table(params (int Power, byte Group)[] groups)
    {
        var psionic = new byte[1378];
        foreach (var (power, group) in groups)
        {
            psionic[power * 8 + 3] = group;
        }
        return ExecutablePowerTable.FromRecords(new byte[196 * 32]).WithBlocks(null, psionic);
    }

    internal static void Know(GameWorld world, int member, params int[] powers)
    {
        foreach (var power in powers)
        {
            world.CombatState.PowerFlags[member * 0x22 + power] = 0x08;
        }
    }

    [Fact]
    public void AMemberListsThePowersOfALevelAndKind()
    {
        // power 0: level 1, kind 2 (neither bit); power 3: level 1 with bit 6, kind 4; power 5: level 2 with bit 7, kind 3; power 7: level 1 with both bits, kind 5
        var world = PartyWorld(Table((0, 1), (3, 0x41), (5, 0x82), (7, 0xC1)));
        Know(world, 1, 0, 3, 5, 7, 9);
        var rules = world.SpellScreens;
        var list = new ushort[0x2A];

        Assert.Equal(1, rules.ListPowers(1, 1, 2, list));
        Assert.Equal(0, list[0]);
        Assert.Equal(2, rules.ListPowers(1, 1, 4, list));
        Assert.Equal([3, 7], list[..2]);
        Assert.Equal(3, rules.ListPowers(1, 1, 6, list));
        Assert.Equal([0, 3, 7], list[..3]);
        Assert.Equal(1, rules.ListPowers(1, 2, 1, list));                          // kind 3 meets mask 1
        Assert.Equal(5, list[0]);
        Assert.Equal(0, rules.ListPowers(1, 3, 0xFF, list));                       // no power of level 3
    }

    [Fact]
    public void AnyLevelListsEveryKnownPowerAndANullListOnlyCounts()
    {
        var world = PartyWorld(Table((0, 1), (3, 0x41), (5, 0x82)));
        Know(world, 1, 0, 3, 5, 9);                                                // power 9 has a zero group byte: level 0, kind 2
        var rules = world.SpellScreens;
        var list = new ushort[0x2A];

        Assert.Equal(4, rules.ListPowers(1, SpellScreenRules.AnyLevel, 0xFF, list));
        Assert.Equal([0, 3, 5, 9], list[..4]);
        Assert.Equal(4, rules.ListPowers(1, SpellScreenRules.AnyLevel, 0xFF, null));
        Assert.Equal(0, rules.ListPowers(2, SpellScreenRules.AnyLevel, 0xFF, null));  // member 2 knows none
        Assert.Equal(1, rules.ListPowers(1, 0, 0xFF, null));                          // power 9
    }

    [Fact]
    public void AFullListReturnsItsLimitAndACountDoesNotStop()
    {
        var world = PartyWorld(Table(Enumerable.Range(0, 0x20).Select(p => (p, (byte)1)).ToArray()));
        Know(world, 2, Enumerable.Range(0, 0x20).ToArray());
        var rules = world.SpellScreens;
        var list = new ushort[0x2A];

        Assert.Equal(0x20, rules.ListPowers(2, 1, 2, null));
        Assert.Equal(SpellScreenRules.LevelLimit, rules.ListPowers(2, 1, 2, list));
        Assert.Equal(Enumerable.Range(0, SpellScreenRules.LevelLimit).Select(p => (ushort)p), list[..SpellScreenRules.LevelLimit]);
        Assert.Equal(0, list[SpellScreenRules.LevelLimit]);                           // nothing is stored past the limit
    }

    [Fact]
    public void AFullListOfExactlyTheLimitReturnsTheCount()
    {
        var world = PartyWorld(Table(Enumerable.Range(0, SpellScreenRules.LevelLimit).Select(p => (p, (byte)1)).ToArray()));
        Know(world, 0, Enumerable.Range(0, SpellScreenRules.LevelLimit).ToArray());
        Assert.Equal(SpellScreenRules.LevelLimit, world.SpellScreens.ListPowers(0, 1, 2, new ushort[0x2A]));
    }

    [Fact]
    public void ASlotIsOutOfPlayWithoutACharacterOrAStatusOfOneOrWithTheEffect()
    {
        var world = PartyWorld();
        var records = world.CombatRecords;
        var rules = world.SpellScreens;

        Assert.True(rules.IsOutOfPlay(1));                                         // no character: the word +16 is 0
        BinaryPrimitives.WriteInt16LittleEndian(records.Character(1)[16..], -4);
        Assert.True(rules.IsOutOfPlay(1));                                         // combat status 0
        records.Combatant(1)[CombatRecords.Status] = 1;
        Assert.False(rules.IsOutOfPlay(1));                                        // in play, and this world holds no effects
        records.Combatant(1)[CombatRecords.Status] = 2;
        Assert.True(rules.IsOutOfPlay(1));
    }

    [Fact]
    public void ASlotInPlayIsOutOfPlayOnlyWithEffect0x32()
    {
        var bytes = new byte[EffectTable.BlockSize];
        BinaryPrimitives.WriteInt16LittleEndian(bytes, 1);                         // one record: owner 1, kind 0x32
        bytes[6] = 0x32;
        var world = PartyWorld(effects: new ActorEffects(new EffectTable(bytes, 1), UnportedEffectServices.Instance));
        foreach (var slot in new[] { 0, 1 })
        {
            BinaryPrimitives.WriteInt16LittleEndian(world.CombatRecords.Character(slot)[16..], (short)(-4 - slot));
            world.CombatRecords.Combatant(slot)[CombatRecords.Status] = 1;
        }
        Assert.True(world.SpellScreens.IsOutOfPlay(1));
        Assert.False(world.SpellScreens.IsOutOfPlay(0));
    }

    // ---- the action table

    [Fact]
    public void ClearingASlotZeroesTheFirstWordOfItsElevenRecordsOnly()
    {
        var table = new PartyActionTable();
        for (var slot = 0; slot < PartyActionTable.Slots; slot++)
        {
            for (var record = 0; record < PartyActionTable.Records; record++)
            {
                table.SetKind(slot, record, (short)(slot * 16 + record + 1));
            }
        }
        table.Clear(2);
        for (var record = 0; record < PartyActionTable.Records; record++)
        {
            Assert.Equal(0, table.Kind(2, record));
            Assert.Equal(1 * 16 + record + 1, table.Kind(1, record));
            Assert.Equal(3 * 16 + record + 1, table.Kind(3, record));
        }
        table.Clear(9);                                                            // outside the party: nothing changes
        Assert.Equal(1, table.Kind(0, 0));
        Assert.Equal(0, new PartyActionTable().Kind(0, 0));
    }

    [Fact]
    public void TheWorldHoldsOneActionTable()
    {
        var world = PartyWorld();
        world.PartyActionTable.SetKind(0, 3, 2);
        Assert.Equal(2, world.PartyActionTable.Kind(0, 3));
        world.PartyActionTable.Clear(0);
        Assert.Equal(0, world.PartyActionTable.Kind(0, 3));
    }

    // ---- the class gate

    private const int CreationBase = 0x3E140;
    private const int GroupBase = 0x45F10;

    // class 3 (the member's) has the score code 1, every other class code 2; code 1 asks for score 0, code 2 for score 1; class 3's mask is 1, class 0 (no
    // class) has none, the others' 2
    private static (PartyClassRules Rules, GameWorld World, byte[] Exe) ClassGate()
    {
        var exe = new byte[0x46000];
        for (var cls = 0; cls < 21; cls++)
        {
            exe[CreationBase + 0xCA + 2 * cls] = (byte)(cls == 3 ? 1 : 2);
            exe[GroupBase + 0x24 + cls] = (byte)(cls == 0 ? 0 : cls == 3 ? 1 : 2);
        }
        BinaryPrimitives.WriteInt16LittleEndian(exe.AsSpan(CreationBase + 0x180 + 3), 0);
        BinaryPrimitives.WriteInt16LittleEndian(exe.AsSpan(CreationBase + 0x180 + 6), 1);
        var world = PartyWorld();
        var character = world.CombatRecords.Character(0);
        character[24] = 1;                                                          // a human
        character[26] = 5;                                                          // alignment
        character[33] = 3;                                                          // the first class
        character[36] = 3;                                                          // its level
        var combat = world.CombatRecords.Combatant(0);
        combat[34] = 15;                                                            // the score class 3 asks for
        combat[35] = 17;                                                            // the score every new class asks for
        var tables = CreationTables.FromExecutable(exe);
        return (new PartyClassRules(new CharacterRules(world, tables), tables), world, exe);
    }

    [Fact]
    public void AHumanWithTheScoresAFreeSlotAndNoOverlapMayTakeAClass()
    {
        var (rules, _, _) = ClassGate();
        Assert.True(rules.CanTake(0, 9));
    }

    [Theory]
    [InlineData(0, 14, false)]      // the current class's score below 15
    [InlineData(0, 15, true)]
    [InlineData(1, 16, false)]      // the new class's score below 17
    [InlineData(1, 17, true)]
    [InlineData(1, 0xF0, false)]    // the scores are signed bytes
    public void TheScoresAreCompared(int score, int value, bool allowed)
    {
        var (rules, world, _) = ClassGate();
        world.CombatRecords.Combatant(0)[34 + score] = (byte)value;
        Assert.Equal(allowed, rules.CanTake(0, 9));
    }

    [Fact]
    public void OnlyAHumanWithAFreeThirdSlotAndALevelOfTwoQualifies()
    {
        var (rules, world, _) = ClassGate();
        var character = world.CombatRecords.Character(0);
        character[24] = 2;
        Assert.False(rules.CanTake(0, 9));
        character[24] = 1;
        character[35] = 4;                                                          // the third class slot taken
        Assert.False(rules.CanTake(0, 9));
        character[35] = 0;
        character[36] = 1;                                                          // first level 1
        Assert.False(rules.CanTake(0, 9));
        character[36] = 2;
        Assert.True(rules.CanTake(0, 9));
    }

    [Fact]
    public void TheClassMasksMustNotOverlapExceptThroughTheSignBit()
    {
        var (rules, _, exe) = ClassGate();
        exe[GroupBase + 0x24 + 9] = 1;                                              // the new class shares class 3's mask bit
        Assert.False(rules.CanTake(0, 9));
        exe[GroupBase + 0x24 + 3] = 0x80;
        exe[GroupBase + 0x24 + 9] = 0x80;                                           // both sign extend to a negative word: not an overlap
        Assert.True(rules.CanTake(0, 9));
    }

    [Theory]
    [InlineData(13, 5, false)]
    [InlineData(13, 1, true)]
    [InlineData(14, 4, true)]
    [InlineData(16, 7, true)]
    [InlineData(16, 2, false)]
    [InlineData(5, 5, true)]
    [InlineData(5, 4, false)]
    [InlineData(8, 5, true)]
    [InlineData(9, 2, true)]        // no alignment rule outside 5..8 and 13..16
    [InlineData(12, 9, true)]
    [InlineData(17, 3, true)]
    public void SomeClassesAskForAnAlignment(int newClass, int alignment, bool allowed)
    {
        var (rules, world, _) = ClassGate();
        world.CombatRecords.Character(0)[26] = (byte)alignment;
        Assert.Equal(allowed, rules.CanTake(0, newClass));
    }

    // ---- the popup callback

    [Fact]
    public void ThePopupRestoreCallbackReturnsZero() => Assert.Equal(0, PopupCallbacks.RestoreScreen());

    // ---- the secondary owner's cells, over the chest of the container tests: the chest (item 4) holds items 5 and 6; its owner's combat record is
    // the actor's (record 1) and the cursor's owner is handle 342

    private sealed class Cells
    {
        public World_ W { get; } = new();
        public List<string> Buttons { get; } = [];

        public Cells(params int[] ids)
        {
            for (var i = 0; i < ids.Length; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(W.Item(4 + i), (short)ids[i]);
            }
            BinaryPrimitives.WriteInt16LittleEndian(W.Combat.AsSpan(58 + 6), -5);   // the owner's combat record names a template
            var state = W.World.Inventory.State;
            state.SecondaryOwner = ChestHandle;
            state.HeldOwner = Held;
            state.HeldNode = -1;
            var window = new GuiControls([new GuiControlRecord("BUTN", SecondaryOwnerCells.PageButton, 0, 0, 8, 8)]);
            window.StateChanged = (id, button) => Buttons.Add($"{id:X} {button}");
            Secondary.Window = window;
            Secondary.OwnerCombatant = 1;
        }

        public SecondaryOwnerCells Secondary => W.World.SecondaryCells;
    }

    // chain the chest's pack on: item 6 -> 7 -> ... -> last
    private static void Chain(World_ w, int last)
    {
        for (var item = 6; item < last; item++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(w.Item(item)[4..], (short)(item + 1));
        }
    }

    [Fact]
    public void TheItemsAreNumberedInGraphOrderAndTheirCellsFilled()
    {
        var c = new Cells(-50, -100, -101);
        c.Secondary.Renumber(1, ChestHandle);
        Assert.Equal([0, 1, 2, -1, -1, -1], c.Secondary.CellNodes);
        Assert.Equal([1, 2, 3], new[] { c.W.Item(4)[17], c.W.Item(5)[17], c.W.Item(6)[17] });
        Assert.Equal(["33F7 1"], c.Buttons);                                       // six items or fewer: state 1
    }

    [Fact]
    public void AnItemWithALaterItemOfItsTemplateIsMarkedAndTakesNoCell()
    {
        var c = new Cells(-50, -100, -100);
        c.Secondary.Renumber(1, ChestHandle);
        Assert.Equal(0xFF, c.W.Item(5)[17]);                                       // item 5 has item 6 of its template after it
        Assert.Equal([1, 2], new[] { c.W.Item(4)[17], c.W.Item(6)[17] });
        Assert.Equal([0, 2, -1, -1, -1, -1], c.Secondary.CellNodes);
    }

    [Fact]
    public void MoreThanSixItemsPageTheCellsAndDisableTheButtonState()
    {
        var c = new Cells(-50, -100, -101, -102, -103, -104, -105, -106);
        Chain(c.W, 11);
        c.Secondary.Renumber(1, ChestHandle);
        Assert.Equal([0, 1, 2, 3, 4, 5], c.Secondary.CellNodes);
        Assert.Equal(["33F7 0"], c.Buttons);                                       // more than six: state 0

        c.Secondary.Page = 1;
        c.Secondary.Renumber(1, ChestHandle);
        Assert.Equal([6, 7, -1, -1, -1, -1], c.Secondary.CellNodes);
        Assert.Equal(1, c.Secondary.Page);
    }

    [Fact]
    public void ANumberedPageWithNoItemsReturnsToTheFirstPage()
    {
        var c = new Cells(-50, -100, -101, -102, -103, -104, -105, -106);
        Chain(c.W, 11);
        c.Secondary.Page = 2;
        c.Secondary.Renumber(1, ChestHandle);
        Assert.Equal(0, c.Secondary.Page);
        Assert.Equal([0, 1, 2, 3, 4, 5], c.Secondary.CellNodes);
        Assert.Equal(["33F7 0"], c.Buttons);                                       // the button is set once, after the second pass
    }

    [Fact]
    public void AnOwnerWithoutATemplateIsLeftEmpty()
    {
        var c = new Cells(-50, -100, -101);
        BinaryPrimitives.WriteInt16LittleEndian(c.W.Combat.AsSpan(58 + 6), 0);
        c.Secondary.CellNodes[2] = 7;
        c.Secondary.Renumber(1, ChestHandle);
        Assert.Equal([-1, -1, -1, -1, -1, -1], c.Secondary.CellNodes);             // the cells are cleared, nothing is numbered, the button is untouched
        Assert.Empty(c.Buttons);
        Assert.Equal(0, c.W.Item(4)[17]);
        c.Secondary.Renumber(-1, ChestHandle);                                      // no record at all
        Assert.Empty(c.Buttons);
    }

    [Fact]
    public void PickingACellMovesItsItemToTheCursorAndNumbersTheRest()
    {
        var c = new Cells(-50, -100, -101);
        c.Secondary.Select(1);                                                     // the numbering first puts item 5 in cell 1
        Assert.Equal((ObjectKind.Item, 5), c.W.Store.Entry(Held));
        var state = c.W.World.Inventory.State;
        Assert.Equal(0, state.HeldNode);
        Assert.Equal([0, 1, -1, -1, -1, -1], c.Secondary.CellNodes);               // the chest and item 6 remain
        Assert.Equal([1, 2], new[] { c.W.Item(4)[17], c.W.Item(6)[17] });
        Assert.Equal(2, c.W.World.Contents.Gather(ChestHandle, new byte[800]).Count);
    }

    [Fact]
    public void AnEmptyCellOrACellOutOfRangeChangesNothing()
    {
        var c = new Cells(-50, -100, -101);
        c.Secondary.Select(4);
        Assert.Equal(-1, c.W.World.Inventory.State.HeldNode);
        Assert.Equal(ObjectKind.None, c.W.Store.Entry(Held).Kind);
        c.Secondary.Select(9);
        c.Secondary.Select(-1);
        Assert.Equal(3, c.W.World.Contents.Gather(ChestHandle, new byte[800]).Count);
        Assert.Equal([0, 1, 2, -1, -1, -1], c.Secondary.CellNodes);
    }

    private sealed class Factory(ObjectStore store) : IItemFactory
    {
        public List<(int Handle, int Template)> Made { get; } = [];

        public int Instantiate(int handle, int template)
        {
            var record = store.FreeItemRecord;
            store.FreeItemRecord = (ushort)store.RecordValue(ObjectKind.Item, record, 1);
            store.SetRecordValue(ObjectKind.Item, record, 72, template);
            store.SetRecordValue(ObjectKind.Item, record, 82, 1);
            store.SetRecordValue(ObjectKind.Item, record, 1, 9999);
            store.SetRecordValue(ObjectKind.Item, record, 79, 9999);
            store.SetRecordValue(ObjectKind.Item, record, 4, 0);
            store.SetRecordValue(ObjectKind.Item, record, 85, -1);
            store.SetEntry(handle, ObjectKind.Item, record);
            Made.Add((handle, template));
            return 0;
        }
    }

    [Fact]
    public void PickingAStackWithATwinMakesAnItemOfItsTemplateForTheOwner()
    {
        var c = new Cells(-50, -100, -100);
        BinaryPrimitives.WriteInt16LittleEndian(c.W.Item(6)[2..], 1);              // quantity 1
        var factory = new Factory(c.W.Store);
        c.W.World.ItemFactory = factory;
        c.W.World.Resolver.FreeLists.Push(100, CatalogList.Actors);
        // item 5 has item 6 of its template after it: it is marked and takes no cell, so cell 1 shows item 6, whose twin is item 5
        c.Secondary.Select(1);
        Assert.Equal([(100, 100)], factory.Made);
        Assert.Equal((ObjectKind.Item, 6), c.W.Store.Entry(Held));
        Assert.Equal(3, c.W.World.Contents.Gather(ChestHandle, new byte[800]).Count);  // the chest, item 5 and the new item
    }

    [Fact]
    public void WithoutAFactoryATwinCannotBeMade()
    {
        var c = new Cells(-50, -100, -100);
        Assert.Throws<ScriptUnsupportedException>(() => c.Secondary.Select(1));
    }
}
