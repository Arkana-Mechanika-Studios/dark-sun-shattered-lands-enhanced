using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Resting;

namespace DarkSun.Core.Tests;

/// <summary>
/// The Fixed mode's corrections (<see cref="OriginalFixes"/>): each one checked in both modes, the Classic mode keeping the original's step and the Fixed mode
/// correcting it. The catalogue and the `// FIX(id)` markers are reconciled by a tool of the maintainers (not published)
/// </summary>
public sealed class OriginalFixesTests
{
    [Fact]
    public void ANewWorldIsClassicAndTheCatalogueHasOneRowPerId()
    {
        Assert.Equal(GameplayMode.Classic, default(GameplayMode));
        Assert.Equal(OriginalFixes.All.Count, OriginalFixes.All.Select(f => f.Id).Distinct().Count());
        Assert.All(OriginalFixes.All, f => Assert.False(string.IsNullOrWhiteSpace(f.Summary)));
        Assert.Same(OriginalFixes.All[0], OriginalFixes.Find(OriginalFixes.All[0].Id));
        Assert.Null(OriginalFixes.Find("no-such-bug"));
    }

    [Fact]
    public void APartySkillCheckRollsForTheFirstMemberInClassicAndForTheBestInFixed()
    {
        // members 5, 6 and 7 with chances 20, 75 and 75: the original's search keeps member 0 whatever the chances
        (int, ushort)[] scores = [(5, 20), (6, 75), (7, 75)];
        Assert.Equal(0, SkillChecks.Choose(scores, fixedMode: false));
        Assert.Equal(6, SkillChecks.Choose(scores, fixedMode: true));
        // a negative sum (a penalty larger than the chance) is the worst, not a large unsigned number
        Assert.Equal(5, SkillChecks.Choose([(5, 3), (6, unchecked((ushort)-40))], fixedMode: true));
        Assert.Equal(0, SkillChecks.Choose([], fixedMode: true));
    }

    [Fact]
    public void ThePsionicWisdomBonusFollowsTheActiveRecordInClassicAndTheMemberInFixed()
    {
        foreach (var (mode, expected) in new[] { (GameplayMode.Classic, 4), (GameplayMode.Fixed, 8) })
        {
            var rig = new ChampionRig { World = { Mode = mode } };
            var exe = new byte[0x50000];
            // the creation tables (segment 38D4 at exe 0x3E140): wisdom 17 gives 4 in the third table
            exe[0x3E140 + 0x12C + 17] = 4;
            rig.Creature(0, 100, 100);
            var combat = rig.Combat.AsSpan(0, ChampionRig.CombatStride);
            BinaryPrimitives.WriteInt16LittleEndian(combat[4..], 0);
            combat[36] = 14;
            combat[37] = 14;
            combat[38] = 17;
            var character = rig.Characters.AsSpan(0, ChampionRig.CharacterStride);
            character[24] = 1;
            character[33] = 1;
            character[36] = 1;
            var active = new byte[ChampionRig.CombatStride];
            active[38] = 15;
            // the member's wisdom of 17 passes the test; the byte added is the active record's (15: none) in Classic, the member's (4) in Fixed, with 4 for level 1
            new CharacterRules(rig.World, CreationTables.FromExecutable(exe)).RaisePsionicPoints(0, active);
            Assert.Equal(expected, BinaryPrimitives.ReadInt16LittleEndian(character[12..]));
        }
    }

    private sealed class RosterFile(Dictionary<int, short> ids) : ISavedCharacterFile
    {
        public List<string> Calls { get; } = [];

        public void Open() => Calls.Add("open");

        public void Close() => Calls.Add("close");

        public short? ReadId(int resource) => ids.TryGetValue(resource, out var id) ? id : null;

        public bool Load(int slot, int resource) => false;

        public bool Select() => true;

        public void DeleteChunk(int resource) => Calls.Add($"delete {resource}");

        public void WriteId(int resource, short value) => Calls.Add($"write {resource} {value}");
    }

    private static List<string> DeleteFromScrolledRoster(GameplayMode mode, short shownId)
    {
        var rig = new ChampionRig { World = { Mode = mode } };
        var file = new RosterFile(new() { [2] = 1, [7] = 3 });
        var roster = new Frontend.CharacterRoster(rig.World, file: file);
        // the list is scrolled by two: the first row shows the third entry
        roster.Entries[0] = new RosterEntry(1, 2, "First");
        roster.Entries[2] = new RosterEntry(shownId, 7, "Shown");
        roster.Top = 2;
        roster.Selected = 0;
        roster.DeleteSaved();
        return file.Calls;
    }

    [Fact]
    public void DeletingFromAScrolledRosterTakesTheUnscrolledEntryInClassicAndTheShownOneInFixed()
    {
        Assert.Equal(["open", "delete 2", "write 2 0", "close"], DeleteFromScrolledRoster(GameplayMode.Classic, 3));
        Assert.Equal(["open", "delete 7", "write 7 0", "close"], DeleteFromScrolledRoster(GameplayMode.Fixed, 3));
        // an id no chunk holds: the file stays open in Classic, is closed in Fixed (the Classic case is the unscrolled entry's, which is found)
        Assert.Equal(["open", "close"], DeleteFromScrolledRoster(GameplayMode.Fixed, 1234));
    }

    [Fact]
    public void ACreationSheetLabelLosesItsLastCharacterInClassicAndKeepsItInFixed()
    {
        Assert.Equal("EXP:1500", CreationSheet.Labelled("EXP: ", 1500));
        Assert.Equal("EXP: 1500", CreationSheet.Labelled("EXP: ", 1500, fixedMode: true));
        Assert.Equal(" 7", CreationSheet.Labelled("X", 7));
        Assert.Equal("X 7", CreationSheet.Labelled("X", 7, fixedMode: true));
        Assert.Equal(" 7", CreationSheet.Labelled("", 7, fixedMode: true));
    }

    [Fact]
    public void RedrawingTheWindowChainLeavesTheLastWindowActiveInClassicAndRestoresItInFixed()
    {
        foreach (var mode in new[] { GameplayMode.Classic, GameplayMode.Fixed })
        {
            var rig = new ManagerRig();
            rig.Manager.Mode = mode;
            var top = rig.AddWindow(0, 0, 40, 40);
            var bottom = rig.AddWindow(0, 0, 40, 40);
            rig.Windows.Active = top;
            Assert.Equal(0, rig.Manager.RedrawWindows());
            Assert.Same(mode == GameplayMode.Fixed ? top : bottom, rig.Windows.Active);
        }
    }

    [Fact]
    public void AMenuWithNoEnabledItemIsAskedForeverInClassicAndPassedInFixed()
    {
        byte[] menu = [0x48, 0x92, 0x05, .. ScriptMachineTests.Pack("Go?\u0003"),
                       0x92, 0x05, .. ScriptMachineTests.Pack("B\u0003"), 0x00, 210, 0x00, 0,   // "B" -> 210, disabled
                       0x4A,
                       0x16, 0x00, 5, 0x87, 1];                                              // word 1 = 5
        var chunk = menu.Concat(Enumerable.Repeat(ScriptCode.ExitScript, 230 - menu.Length)).ToArray();
        // Classic: every answer is refused, until the (test's) answers run out
        var text = new ScriptMachineTests.TextWindow();
        text.Choices.Enqueue(1);
        text.Choices.Enqueue(0);
        Assert.Throws<InvalidOperationException>(() => ScriptMachineTests.Run(new ScriptMachineTests.Library(chunk), null, text: text));
        // Fixed: nothing is asked and the script goes on
        text = new ScriptMachineTests.TextWindow();
        var machine = ScriptMachineTests.Run(new ScriptMachineTests.Library(chunk), null, text: text, world: new ScriptMachineTests.World { Fixed = true });
        Assert.Equal(5, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void TheByteTextDecoderShiftsInClassicAndRotatesInFixed()
    {
        Assert.Equal(0x0C, ScriptText.Transform(0xC3));
        Assert.Equal(0x0F, ScriptText.Transform(0xC3, fixedMode: true));
        // 0xC0 is the end marker 3 only when rotated
        Assert.Equal(0x00, ScriptText.Transform(0xC0));
        Assert.Equal(ScriptText.End, ScriptText.Transform(0xC0, fixedMode: true));
    }

    private sealed class EffectServicesStub(bool fixedMode) : IEffectServices
    {
        public int Clock => 0;

        public sbyte ClockDivisor => 1;

        public bool Fixed => fixedMode;

        public void ScheduleExpiry(int due, short owner, byte serial)
        {
        }

        public void CancelExpiry(short owner, byte serial)
        {
        }

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind)
        {
        }

        public void Recalculate(short actor)
        {
        }

        public void RewriteTimedOwners(short oldHandle, short newHandle)
        {
        }
    }

    [Fact]
    public void RewritingEffectReferencesRenamesHigherOwnersInClassicAndOnlyTheOldHandleInFixed()
    {
        foreach (var (fixedMode, expected) in new[] { (false, new short[] { 2, 4, 4 }), (true, [2, 4, 90]) })
        {
            var effects = new ActorEffects(new EffectTable(), new EffectServicesStub(fixedMode));
            effects.Insert(2, 0, 0, 1, -1, 0);
            effects.Insert(60, 0, 0, 2, -1, 0);
            effects.Insert(90, 0, 0, 3, -1, 0);
            effects.Rewrite(60, 4);
            Assert.Equal(expected, Enumerable.Range(0, effects.Table.Count).Select(effects.Table.Owner));
        }
        // a rewrite to the same handle ends in Fixed
        var same = new ActorEffects(new EffectTable(), new EffectServicesStub(true));
        same.Insert(60, 0, 0, 2, -1, 0);
        same.Rewrite(60, 60);
        Assert.Equal(60, same.Table.Owner(0));
    }

    [Fact]
    public void AnOrderOnATargetMeasuresToTheTile_YY_InClassicAndToTheTargetsTileInFixed()
    {
        // the target's cached position (0x123, 0x456): tile (0x12, 0x45)
        Assert.Equal(((short)0x45, (short)0x45), ActorUpdatePass.TargetTile((0x123, 0x456), fixedMode: false));
        Assert.Equal(((short)0x12, (short)0x45), ActorUpdatePass.TargetTile((0x123, 0x456), fixedMode: true));
    }

    [Fact]
    public void TheUseWithSecondKeyIsComparedForTheListHeadInClassicAndEveryUseWithNodeInFixed()
    {
        // the use-with list's head is node 3; node 5 is a later use-with node
        Assert.True(ItemScripts.ComparesSecondKey(TriggerList.UseWith, 3, 3, fixedMode: false));
        Assert.False(ItemScripts.ComparesSecondKey(TriggerList.UseWith, 5, 3, fixedMode: false));
        Assert.True(ItemScripts.ComparesSecondKey(TriggerList.UseWith, 5, 3, fixedMode: true));
        Assert.False(ItemScripts.ComparesSecondKey(TriggerList.Talk, 5, 3, fixedMode: true));
    }

    [Fact]
    public void AFreeAttackAsksTheActionsOfTheRecordIndicesInClassicAndOfTheHandlesInFixed()
    {
        // the enemy is handle 9 with combat record 4, the mover handle 2 with record 1
        Assert.Equal((4, 1), OrderPath.ReactionActors(9, 4, 2, 1, fixedMode: false));
        Assert.Equal((9, 2), OrderPath.ReactionActors(9, 4, 2, 1, fixedMode: true));
    }

    [Fact]
    public void TheQuickSpellPanelAsksThePsionicPermissionOfTheIconNumberInClassicAndOfThePowerInFixed()
    {
        // the entry 0x8D is the psionic power 3: its icon is 0xBBB
        Assert.Equal(0xB2E + 3, QuickSpellPanel.PermissionIndex(0x8D, fixedMode: false));
        Assert.Equal(3, QuickSpellPanel.PermissionIndex(0x8D, fixedMode: true));
    }

    [Fact]
    public void AnEffectTrailStopsAtEveryBlockedCellInClassicAndPassesOccupiedOnesInFixed()
    {
        // the occupied flag reads 0 or 0x20
        Assert.False(EffectTrail.OccupiedPasses(0x20, fixedMode: false));
        Assert.True(EffectTrail.OccupiedPasses(0x20, fixedMode: true));
        Assert.False(EffectTrail.OccupiedPasses(0, fixedMode: true));
    }

    [Fact]
    public void TheEnemiesNearAnActorAreCountedAroundXXInClassicAndItsPositionInFixed()
    {
        Assert.Equal(((short)300, (short)300), PowerEngine.RingCentre((300, 120), fixedMode: false));
        Assert.Equal(((short)300, (short)120), PowerEngine.RingCentre((300, 120), fixedMode: true));
    }

    [Fact]
    public void TheSkillBonusEquipmentTestTakesTheWordsSwappedInClassicAndInOrderInFixed()
    {
        Assert.Equal((SkillTables.ScratchId, SkillTables.ScratchSlot), SkillChecks.EquipmentLists(fixedMode: false));
        Assert.Equal((SkillTables.ScratchSlot, SkillTables.ScratchId), SkillChecks.EquipmentLists(fixedMode: true));
    }

    private static TriggerRegistration Talk(short key, ushort entry) => new(entry, 1, key, 0, 0, 0, 0, false);

    private static List<(short Key, ushort Entry)> TalkList(TriggerTable table)
    {
        var nodes = new List<(short, ushort)>();
        for (int node = table.Head(TriggerList.Talk); node != TriggerTable.End; node = table.Next(node))
        {
            nodes.Add((BinaryPrimitives.ReadInt16LittleEndian(table.Node(node)[4..]), table.Script(node).Entry));
        }
        return nodes;
    }

    [Fact]
    public void ATriggerRegisteredInAFullPoolOverwritesAnotherInClassicAndIsDroppedInFixed()
    {
        foreach (var (fixedMode, expected) in new[] { (false, new List<(short, ushort)> { (10, 1), (20, 3) }), (true, [(10, 1), (30, 2)]) })
        {
            var table = new TriggerTable(2);
            table.Insert(TriggerList.Talk, Talk(10, 1), fixedMode);
            table.Insert(TriggerList.Talk, Talk(30, 2), fixedMode);
            // the pool is full: the key 20 has no node of its own
            table.Insert(TriggerList.Talk, Talk(20, 3), fixedMode);
            Assert.Equal(expected, TalkList(table));
        }
    }

    [Fact]
    public void AcidReadsTheArmoursPowerByteInClassicAndItsEnchantmentInFixed()
    {
        // +2 armour without a power: Classic destroys it without a roll; Fixed lets a roll of 8 or more (not below 10 - 2) save it
        var rolls = 0;
        Assert.True(PowerEngine.ArmorCorrodes(0, 2, () => { rolls++; return 15; }, fixedMode: false));
        Assert.Equal(0, rolls);
        Assert.False(PowerEngine.ArmorCorrodes(0, 2, () => 8, fixedMode: true));
        Assert.True(PowerEngine.ArmorCorrodes(0, 2, () => 7, fixedMode: true));
        // armour with a power byte of 12: Classic never destroys it (no roll is below -2); Fixed goes by its plus
        Assert.False(PowerEngine.ArmorCorrodes(12, 0, () => 1, fixedMode: false));
        Assert.True(PowerEngine.ArmorCorrodes(12, 0, () => 1, fixedMode: true));
    }

    [Fact]
    public void ACannotSaveAdjustmentWrapsToASaveInClassicAndFailsInFixed()
    {
        // a roll of 12 with the adjustment -100 against a save byte of 14
        Assert.True(PowerEngine.SavePasses(12, -100, 0, 14, fixedMode: false));
        Assert.False(PowerEngine.SavePasses(12, -100, 0, 14, fixedMode: true));
        // an ordinary adjustment gives the same answer in both modes
        Assert.True(PowerEngine.SavePasses(12, 2, 0, 14, fixedMode: false));
        Assert.True(PowerEngine.SavePasses(12, 2, 0, 14, fixedMode: true));
        Assert.False(PowerEngine.SavePasses(12, 1, -2, 14, fixedMode: true));
    }

    [Fact]
    public void MirrorImagesStopOnlyPowersOfAnySideInClassicAndBlowsAndEnemyPowersInFixed()
    {
        // a weapon blow
        Assert.False(PowerEngine.MirrorImagesMayStop(spellInReach: false, weaponBlow: true, friendlySource: false, fixedMode: false));
        Assert.True(PowerEngine.MirrorImagesMayStop(spellInReach: false, weaponBlow: true, friendlySource: false, fixedMode: true));
        // a single-target power cast by the target's own side
        Assert.True(PowerEngine.MirrorImagesMayStop(spellInReach: true, weaponBlow: false, friendlySource: true, fixedMode: false));
        Assert.False(PowerEngine.MirrorImagesMayStop(spellInReach: true, weaponBlow: false, friendlySource: true, fixedMode: true));
        // a single-target power of an enemy, and a power out of the images' reach
        Assert.True(PowerEngine.MirrorImagesMayStop(spellInReach: true, weaponBlow: false, friendlySource: false, fixedMode: true));
        Assert.False(PowerEngine.MirrorImagesMayStop(spellInReach: false, weaponBlow: false, friendlySource: false, fixedMode: true));
    }

    [Fact]
    public void TheArmorSpellIsCountedDownAtTheGateInClassicAndOnlyByDamageInFixed()
    {
        Assert.True(PowerEngine.GateCountsArmorDown(fixedMode: false));
        Assert.False(PowerEngine.GateCountsArmorDown(fixedMode: true));
    }

    [Fact]
    public void EnergyContainmentStopsAPowerWithNoDamageKindInClassicAndLetsItThroughInFixed()
    {
        Assert.True(PowerEngine.EnergyContainmentStops(0, fixedMode: false));
        Assert.False(PowerEngine.EnergyContainmentStops(0, fixedMode: true));
        // fire is held back in both modes, a physical blow (0x100) in neither
        Assert.True(PowerEngine.EnergyContainmentStops(2, fixedMode: false));
        Assert.True(PowerEngine.EnergyContainmentStops(2, fixedMode: true));
        Assert.False(PowerEngine.EnergyContainmentStops(0x100, fixedMode: true));
    }

    [Fact]
    public void AForgottenPowersEffectIsLookedForAmongTheCastersInClassicAndTheCarriersInFixed()
    {
        // member 1 maintains a power whose effect is carried by actor 3
        Assert.Equal(1, CombatEnd.ForgottenEffectOwner(1, 3, fixedMode: false));
        Assert.Equal(3, CombatEnd.ForgottenEffectOwner(1, 3, fixedMode: true));
    }

    [Fact]
    public void ARandomEncountersCountReadsTheNextPairsWeightInClassicAndThePickedOnesInFixed()
    {
        // the region's row at 84 holds the picked monster in its pair 2, so the scan index ends at 3
        Assert.Equal(84 + 4 + 3 * 4, MonsterEncounters.CountWeightAt(84, 3, 84, 2, fixedMode: false));
        Assert.Equal(84 + 4 + 2 * 4, MonsterEncounters.CountWeightAt(84, 3, 84, 2, fixedMode: true));
        // a later row of the same region, after an earlier row held the monster: its first pair in Classic, still the picked one in Fixed
        Assert.Equal(126 + 4, MonsterEncounters.CountWeightAt(126, 0, 84, 2, fixedMode: false));
        Assert.Equal(84 + 4 + 2 * 4, MonsterEncounters.CountWeightAt(126, 0, 84, 2, fixedMode: true));
    }

    [Fact]
    public void AFightsMusicIsReadTwoBytesApartInClassicAndAtTheCreaturesOwnPlaceInFixed()
    {
        var table = new CombatMusicTable();
        // ids 100, 200, 300; their tracks 7, 8, 9 in the bytes from 0x14; the default 5 at 0x28
        foreach (var (id, at) in new[] { (100, 0), (200, 1), (300, 2) })
        {
            BinaryPrimitives.WriteInt16LittleEndian(table.Cells.AsSpan(2 * at), (short)id);
            table.Cells[0x14 + at] = (byte)(7 + at);
        }
        table.Cells[0x28] = 5;
        Assert.Equal(7, table.TrackFor(100));
        Assert.Equal(9, table.TrackFor(200));
        Assert.Equal(0, table.TrackFor(300));
        Assert.Equal(7, table.TrackFor(100, fixedMode: true));
        Assert.Equal(8, table.TrackFor(200, fixedMode: true));
        Assert.Equal(9, table.TrackFor(300, fixedMode: true));
        Assert.Equal(5, table.TrackFor(999, fixedMode: true));
    }

    [Fact]
    public void ARestKillsAMemberCuredOfPoisonInClassicAndSparesItInFixed()
    {
        var poisoned = new byte[ActorConditions.Size];
        poisoned[(int)EffectKind.Poisoned / 8] |= (byte)(1 << ((int)EffectKind.Poisoned & 7));
        var before = ActorConditions.FromBytes(poisoned);
        var after = ActorConditions.FromBytes(new byte[ActorConditions.Size]);
        Assert.True(Rest.PoisonKills(before, after, fixedMode: false));
        Assert.False(Rest.PoisonKills(before, after, fixedMode: true));
        Assert.True(Rest.PoisonKills(before, before, fixedMode: true));
    }

    [Fact]
    public void AnAbilityItemCountsFromThePackInClassicAndOnlyWornInFixed()
    {
        // position 2 is a worn cell, 14 the backpack's first, 0xFF an item with no cell
        Assert.True(AttributeRecalculation.ItemCounts(14, fixedMode: false));
        Assert.False(AttributeRecalculation.ItemCounts(14, fixedMode: true));
        Assert.False(AttributeRecalculation.ItemCounts(0xFF, fixedMode: true));
        Assert.True(AttributeRecalculation.ItemCounts(2, fixedMode: true));
        Assert.True(AttributeRecalculation.ItemCounts(13, fixedMode: true));
    }

    [Fact]
    public void AnArchersPointerRefusesAfterTheFirstShotInClassicAndAllowsTheShotsLeftInFixed()
    {
        Assert.True(AttackReach.ShotsLeft(0, fixedMode: false));
        Assert.False(AttackReach.ShotsLeft(1, fixedMode: false));
        Assert.True(AttackReach.ShotsLeft(1, fixedMode: true));
        // the attack code marks a combatant that has made all its attacks with 99
        Assert.False(AttackReach.ShotsLeft(0x63, fixedMode: true));
    }

    [Fact]
    public void AStacksSaleOffersOneItemsValueInClassicAndWhatItPaysInFixed()
    {
        // 24 arrows of value 6
        Assert.Equal(144u, SecondaryOwnerCells.SalePrice(6, 24, counted: true));
        Assert.Equal(6u, SecondaryOwnerCells.OfferShown(6, 24, counted: true, fixedMode: false));
        Assert.Equal(144u, SecondaryOwnerCells.OfferShown(6, 24, counted: true, fixedMode: true));
        // an item that is not counted is offered and paid at its value
        Assert.Equal(40u, SecondaryOwnerCells.OfferShown(40, 1, counted: false, fixedMode: true));
    }

    [Fact]
    public void APsionicBonusPastItsTableReadsTheNextTableInClassicAndContinuesTheTableInFixed()
    {
        foreach (var (mode, expected) in new[] { (GameplayMode.Classic, 4 + 20), (GameplayMode.Fixed, 4 + 8) })
        {
            var rig = new ChampionRig { World = { Mode = mode } };
            var exe = new byte[0x50000];
            // the creation tables (segment 38D4 at exe 0x3E140): intelligence 23 reads the wisdom table's byte for 15, here 20
            exe[0x3E140 + CharacterRules.WisdomBonuses + 15] = 20;
            rig.Creature(0, 100, 100);
            var combat = rig.Combat.AsSpan(0, ChampionRig.CombatStride);
            BinaryPrimitives.WriteInt16LittleEndian(combat[4..], 0);
            combat[36] = 14;
            combat[37] = 23;
            combat[38] = 14;
            var character = rig.Characters.AsSpan(0, ChampionRig.CharacterStride);
            character[24] = 1;
            character[33] = 1;
            character[36] = 1;
            new CharacterRules(rig.World, CreationTables.FromExecutable(exe)).RaisePsionicPoints(0, combat);
            Assert.Equal(expected, BinaryPrimitives.ReadInt16LittleEndian(character[12..]));
        }
        // a score the tables hold is read from them in both modes
        Assert.Null(CharacterRules.PsionicBonusPastTable(CharacterRules.IntelligenceBonuses, 21));
        Assert.Equal(7, CharacterRules.PsionicBonusPastTable(CharacterRules.IntelligenceBonuses, 22));
        Assert.Equal(40, CharacterRules.PsionicBonusPastTable(CharacterRules.WisdomBonuses, 25));
        Assert.Equal(9, CharacterRules.PsionicBonusPastTable(CharacterRules.WisdomLevelBonuses, 24));
    }

    private sealed class AnyBitmap : IBitmapSizes
    {
        public int? FrameCount(int bitmap) => 1;

        public (int Width, int Height)? FrameSize(int bitmap, int frame) => (12, 34);
    }

    [Fact]
    public void AFullPictureCacheRefusesANewPictureInClassicAndReusesAnUnheldSlotInFixed()
    {
        foreach (var (mode, expected) in new[] { (GameplayMode.Classic, -1), (GameplayMode.Fixed, 5) })
        {
            var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
            var bitmaps = new ActorBitmaps(actors, () => new AnyBitmap(), () => 0u) { ModeSource = () => mode };
            for (var actor = 0; actor <= 300; actor++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(actors.RecordBytes(actor)[24..], (ushort)(actor + 1));
                if (actor == 300)
                {
                    // actor 5 is gone: its slot holds a picture no actor uses
                    actors.SetBitmapSlot(5, -1);
                }
                bitmaps.Prepare(actor, false, 0);
            }
            Assert.Equal(299, actors.BitmapSlot(299));
            Assert.Equal(expected, actors.BitmapSlot(300));
            Assert.Equal(mode == GameplayMode.Fixed ? 301 : 6, bitmaps.BitmapOf(5));
        }
    }

    [Fact]
    public void ScaresSaveIsNeverMadeInClassicAndMadeWithItsRaceRuleInFixed()
    {
        // the record's save byte with bit 0 clear (category 5)
        Assert.Equal(0xA0, PowerEngine.ScareSaveFlags(0x15, 0xA0, fixedMode: false));
        Assert.Equal(0xA1, PowerEngine.ScareSaveFlags(0x15, 0xA0, fixedMode: true));
        Assert.Equal(0xA0, PowerEngine.ScareSaveFlags(0x2B, 0xA0, fixedMode: true));
        // an elf (race 3) of level 3 in the classes the rule names: no save in Classic, the ordinary save in Fixed
        Assert.True(PowerEngine.ScareDeniesSave(3, 3, fixedMode: false));
        Assert.False(PowerEngine.ScareDeniesSave(3, 3, fixedMode: true));
        Assert.False(PowerEngine.ScareDeniesSave(3, 4, fixedMode: true));
        // a human, or an elf of none of those classes, has no save in both modes
        Assert.True(PowerEngine.ScareDeniesSave(3, 1, fixedMode: true));
        Assert.True(PowerEngine.ScareDeniesSave(0, 3, fixedMode: true));
    }

    [Fact]
    public void TheNegativePlaneProtectionsSaveAlwaysFailsInClassicAndIsMadeInFixed()
    {
        // descriptor 0x27's save byte has bit 0 clear
        Assert.Equal(0xA0, PowerEngine.AskedSaveFlags(0xA0, fixedAsked: false));
        Assert.Equal(0xA1, PowerEngine.AskedSaveFlags(0xA0, fixedAsked: true));
    }

    [Fact]
    public void AFearPowerLacksTheFearBitInClassicAndCarriesItInFixed()
    {
        // a power giving condition 0x11 (afraid) with the flags 0x4018 of its record
        Assert.Equal(0x4018, PowerEngine.FearFlags(0x4018, 0x11, fixedMode: false));
        Assert.Equal(0x4118, PowerEngine.FearFlags(0x4018, 0x11, fixedMode: true));
        // a power giving another condition is unchanged
        Assert.Equal(0x4000, PowerEngine.FearFlags(0x4000, 0x01, fixedMode: true));
    }

    [Fact]
    public void AbsorbDiseaseAddsStrengthInClassicAndOnlyTakesTheDiseaseInFixed()
    {
        Assert.True(PowerEngine.AbsorbDiseaseAddsStrength(fixedMode: false));
        Assert.False(PowerEngine.AbsorbDiseaseAddsStrength(fixedMode: true));
    }

    [Fact]
    public void ThePreserversDispelGivesNoSpellUseInClassicAndNoConditionInFixed()
    {
        Assert.Equal(50, PowerEngine.PowerCondition(26, 50, fixedMode: false));
        Assert.Equal(0, PowerEngine.PowerCondition(26, 50, fixedMode: true));
        // another power keeps its condition
        Assert.Equal(0x11, PowerEngine.PowerCondition(43, 0x11, fixedMode: true));
    }

    [Fact]
    public void CancellingAfterAShotKeepsTheSpellInClassicAndSpendsItInFixed()
    {
        // one shot of several made
        Assert.False(Targeting.RightCancelCommits(1, fixedMode: false));
        Assert.True(Targeting.RightCancelCommits(1, fixedMode: true));
        // no shot made: the use is kept in both modes
        Assert.False(Targeting.RightCancelCommits(0, fixedMode: true));
    }

    [Fact]
    public void TheEndOfBerserkLeavesTheRolledSideInClassicAndGivesTheSideBackInFixed()
    {
        var none = ActorConditions.FromBytes(new byte[10]);
        Assert.False(EffectServices.SideRestoredOnEnd((int)EffectKind.Berserk, none, fixedMode: false));
        Assert.True(EffectServices.SideRestoredOnEnd((int)EffectKind.Berserk, none, fixedMode: true));
        Assert.True(EffectServices.SideRestoredOnEnd((int)EffectKind.Confused, none, fixedMode: true));
        // the end of a charm gives the side back in both modes
        Assert.True(EffectServices.SideRestoredOnEnd((int)EffectKind.Charmed, none, fixedMode: false));
        // a confusion that still holds keeps the side the turn rolled
        var confused = new byte[10];
        confused[(int)EffectKind.Confused / 8] |= (byte)(1 << ((int)EffectKind.Confused & 7));
        Assert.False(EffectServices.SideRestoredOnEnd((int)EffectKind.Berserk, ActorConditions.FromBytes(confused), fixedMode: true));
    }

    [Fact]
    public void AnArchersShotsAreCutToTheArrowsLeftInClassicAndCountTheShotsMadeInFixed()
    {
        // two shots a round, one made, one arrow left
        Assert.Equal(1, AttackResolver.AmmunitionLimit(1, 1, fixedMode: false));
        Assert.Equal(2, AttackResolver.AmmunitionLimit(1, 1, fixedMode: true));
        // before the first shot the limit is the arrows in both modes
        Assert.Equal(1, AttackResolver.AmmunitionLimit(0, 1, fixedMode: true));
    }

    [Fact]
    public void TheDamLinesIgnoreHasteAndSlowInClassicAndFollowThemInFixed()
    {
        Assert.Equal(3, DiceText.ShownBlows(3, CombatStats.Hasted, fixedMode: false));
        Assert.Equal(6, DiceText.ShownBlows(3, CombatStats.Hasted, fixedMode: true));
        Assert.Equal(1, DiceText.ShownBlows(2, CombatStats.Slowed, fixedMode: true));
        Assert.Equal(2, DiceText.ShownBlows(2, CombatStats.Normal, fixedMode: true));
        // a single half blow reads as a plain attack in Classic and is told in Fixed
        Assert.False(DiceText.ShowsBlowCount(1, fixedMode: false));
        Assert.True(DiceText.ShowsBlowCount(1, fixedMode: true));
        Assert.False(DiceText.ShowsBlowCount(2, fixedMode: true));
        Assert.True(DiceText.ShowsBlowCount(3, fixedMode: false));
    }

    [Fact]
    public void TheSheetsDamLineLeavesOutTheMaterialInClassicAndAddsItInFixed()
    {
        Assert.Equal(0, DamageLine.MaterialPenalty(-2, fixedMode: false));
        Assert.Equal(-2, DamageLine.MaterialPenalty(-2, fixedMode: true));
    }

    [Fact]
    public void AStacksPurchaseIsCutTo16BitsInClassicAndChargedWholeInFixed()
    {
        // 50 items worth 2000 each: 100000
        Assert.Equal(100000u - 65536u, SecondaryOwnerCells.PurchaseCost(2000, 50, fixedMode: false));
        Assert.Equal(100000u, SecondaryOwnerCells.PurchaseCost(2000, 50, fixedMode: true));
        // a price that fits is the same in both modes
        Assert.Equal(600u, SecondaryOwnerCells.PurchaseCost(200, 3, fixedMode: false));
        Assert.Equal(600u, SecondaryOwnerCells.PurchaseCost(200, 3, fixedMode: true));
    }

    [Fact]
    public void ANewMembersThiefSkillsAreZeroInClassicAndCountedInFixed()
    {
        Assert.False(SkillChecks.CanUseSkills((byte)CombatStatus.New, fixedMode: false));
        Assert.True(SkillChecks.CanUseSkills((byte)CombatStatus.New, fixedMode: true));
        Assert.True(SkillChecks.CanUseSkills((byte)CombatStatus.Okay, fixedMode: false));
        Assert.False(SkillChecks.CanUseSkills((byte)CombatStatus.OutCold, fixedMode: true));
    }

    [Fact]
    public void ARectangleGivenRightToLeftIsAColumnInClassicAndTheSameRectangleInFixed()
    {
        // corners (50, 10) and (20, 40): the original keeps the column x = 50 and takes x2 (20) as its top edge
        Assert.Equal((50, 20, 50, 40), AreaCollectors.OrderCorners(50, 10, 20, 40, fixedMode: false));
        Assert.Equal((20, 10, 50, 40), AreaCollectors.OrderCorners(50, 10, 20, 40, fixedMode: true));
        // corners given in order, or only the y edges reversed, are the same in both modes
        Assert.Equal((20, 10, 50, 40), AreaCollectors.OrderCorners(20, 10, 50, 40, fixedMode: false));
        Assert.Equal((20, 10, 50, 40), AreaCollectors.OrderCorners(20, 40, 50, 10, fixedMode: false));
        Assert.Equal((20, 10, 50, 40), AreaCollectors.OrderCorners(20, 40, 50, 10, fixedMode: true));
    }

    [Fact]
    public void TheGamesCreaturesEquipOnTheirFirstTurnInClassicAndBeforeTheFirstRoundInFixed()
    {
        var creature = PartyRoster.FirstOtherHandle;
        Assert.False(TurnOrder.EquipsBeforeFirstRound(creature, firstRound: true, fixedMode: false));
        Assert.True(TurnOrder.EquipsBeforeFirstRound(creature, firstRound: true, fixedMode: true));
        // only once, and never for the party members and the extra member, whose equipment is the player's
        Assert.False(TurnOrder.EquipsBeforeFirstRound(creature, firstRound: false, fixedMode: true));
        Assert.False(TurnOrder.EquipsBeforeFirstRound(0, firstRound: true, fixedMode: true));
        Assert.False(TurnOrder.EquipsBeforeFirstRound(PartyRoster.FirstOtherHandle - 1, firstRound: true, fixedMode: true));
    }
}
