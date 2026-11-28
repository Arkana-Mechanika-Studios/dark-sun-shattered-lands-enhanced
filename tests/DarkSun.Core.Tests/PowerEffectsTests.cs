using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Tests;

/// <summary>
/// The effect rules (effect_accept, the removal hook, the attribute recalculation) and the heal, worked out by hand from the
/// original's code (sub_80920, sub_80BCF, sub_83B48, sub_8400D with sub_845BD): every branch of each, over a small world of
/// combatants 0 to 7 (combat record and character record index = handle) with the real field layout.
/// </summary>
public sealed class PowerEffectsTests
{
    private const int CombatStride = 58, CharacterStride = 71, ItemStride = 21;
    private const int ExternalId = 72, Quantity = 82, NextItem = 1, Pack = 79, Template = 4, Slot = 85, Name = 2, CharacterRef = 71, Flags = 16;
    private const int PackOfOne = 330, PackOfFive = 331;
    private const short Temporary7 = unchecked((short)0x8AB7), Temporary6 = unchecked((short)0x8AB6), Temporary8 = unchecked((short)0x8AB8);

    private static readonly int[] Links = [77, 78, 79, 80, 81];

    /// <summary>The effect services of a world with the clock stubbed: the real rules, a recorded queue.</summary>
    private sealed class Rules(EffectServices real) : IEffectServices
    {
        public List<string> Queue { get; } = [];

        public int Clock => 1000;

        public sbyte ClockDivisor => 10;

        public void ScheduleExpiry(int due, short owner, byte serial) => Queue.Add($"schedule {due} {owner} {serial}");

        public void CancelExpiry(short owner, byte serial) => Queue.Add($"cancel {owner} {serial}");

        public bool Accepts(short actor, short source, sbyte kind) => real.Accepts(actor, source, kind);

        public void BeforeRemove(short actor, short kind) => real.BeforeRemove(actor, kind);

        public void Recalculate(short actor) => real.Recalculate(actor);

        public void RewriteTimedOwners(short oldHandle, short newHandle)
        {
        }
    }

    private sealed class Host : ICombatHost
    {
        public List<string> Messages { get; } = [];

        public void Pump()
        {
        }

        public void Redraw()
        {
        }

        public void CenterOn(int actor)
        {
        }

        public int Menu(string title, IReadOnlyList<string> options) => 0;

        public void Message(string text) => Messages.Add(text);

        public void Sound(int id)
        {
        }

        public void Music(int id)
        {
        }
    }

    private sealed class Fixture
    {
        public byte[] Combat { get; } = new byte[42 * CombatStride];
        public byte[] Characters { get; } = new byte[17 * CharacterStride];
        public byte[] Items { get; } = new byte[8 * ItemStride];
        public GameWorld World { get; }
        public Rules Rules { get; }
        public Host Host { get; } = new();
        public ActorEffects Effects => World.Effects!;
        public EffectTable Table => Effects.Table;

        public Fixture()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            void At(ObjectKind kind, int field, int offset) => offsets[((int)kind - 1) * ObjectLayout.FieldCount + field] = (short)offset;
            At(ObjectKind.Item, ExternalId, 0);
            At(ObjectKind.Item, Quantity, 2);
            At(ObjectKind.Item, NextItem, 4);
            At(ObjectKind.Item, Pack, 8);
            At(ObjectKind.Item, Template, 10);
            At(ObjectKind.Item, Slot, 17);
            At(ObjectKind.Item, Name, 18);
            At(ObjectKind.Combatant, CharacterRef, 4);
            At(ObjectKind.Combatant, ExternalId, 6);
            At(ObjectKind.Combatant, 77, 8);
            At(ObjectKind.Combatant, 78, 10);
            At(ObjectKind.Combatant, 79, 12);
            At(ObjectKind.Combatant, 80, 14);
            At(ObjectKind.Combatant, 81, 16);
            At(ObjectKind.Character, ExternalId, 16);
            At(ObjectKind.ItemTemplate, Flags, 15);
            var types = new byte[ObjectLayout.FieldCount];
            types[NextItem] = 0x16;
            types[Name] = (byte)ObjectKind.Name;
            types[Template] = (byte)ObjectKind.ItemTemplate;
            types[CharacterRef] = (byte)ObjectKind.Character;
            types[ExternalId] = 0x12;
            types[Quantity] = 0x13;
            types[Slot] = types[Flags] = 0x10;
            foreach (var link in Links)
            {
                types[link] = 0x15;
            }
            var edges = new short[ObjectLayout.Kinds * ObjectLayout.EdgeWords];
            short[] item = [Name, NextItem, Pack];
            item.CopyTo(edges, 0);
            edges[16] = 2;
            short[] combatant = [CharacterRef, 0, 77, 78, 79, 80, 81];
            combatant.CopyTo(edges, ObjectLayout.EdgeWords);
            edges[ObjectLayout.EdgeWords + 16] = 6;
            var layout = new ObjectLayout(offsets, types, [ItemStride, CombatStride, 25, CharacterStride, 20], edges);
            var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
            void Handle(int handle, ObjectKind kind, int index)
            {
                catalog[handle * 3] = (byte)kind;
                BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)index);
            }
            for (var h = 0; h < 8; h++)
            {
                Handle(h, ObjectKind.Combatant, h);
                BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(h * CombatStride + 4), (short)h);
                foreach (var at in new[] { 8, 10, 12, 14, 16 })
                {
                    BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(h * CombatStride + at), 9999);
                }
                Combat[h * CombatStride + 28] = 1;
            }
            Handle(PackOfOne, ObjectKind.Item, 0);
            Handle(PackOfFive, ObjectKind.Item, 2);
            for (var i = 0; i < 8; i++)
            {
                var record = Items.AsSpan(i * ItemStride);
                BinaryPrimitives.WriteInt16LittleEndian(record[4..], 9999);
                BinaryPrimitives.WriteInt16LittleEndian(record[8..], 9999);
            }
            // actor 1 holds items 0 and 1, actor 5 holds items 2 and 3
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(1 * CombatStride + 12), PackOfOne);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(5 * CombatStride + 12), PackOfFive);
            BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(0 * ItemStride + 4), 1);
            BinaryPrimitives.WriteInt16LittleEndian(Items.AsSpan(2 * ItemStride + 4), 3);
            var store = new ObjectStore(layout, catalog, [Items, Combat, new byte[25], Characters, new byte[2 * 20]]) { FreeItemRecord = 4 };
            World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
                new TriggerTable(0), new LoggedScriptWorld(_ => { })) { Effects = new ActorEffects(new EffectTable(), UnportedEffectServices.Instance) };
            Rules = new Rules(World.EffectServices);
            World.Effects!.Services = Rules;
            World.CombatHost = Host;
        }

        public Span<byte> Record(int handle) => Combat.AsSpan(handle * CombatStride, CombatStride);

        public Span<byte> Character(int handle) => Characters.AsSpan(handle * CharacterStride, CharacterStride);

        public Span<byte> Item(int index) => Items.AsSpan(index * ItemStride, ItemStride);

        /// <summary>Gives an actor effects directly (the list is sorted by owner; the expiry is not queued).</summary>
        public void Has(int actor, params int[] kinds)
        {
            foreach (var kind in kinds)
            {
                Effects.Insert((short)actor, 0, 0, (sbyte)kind, -1, 0);
            }
        }

        public int Count(int actor, int kind) =>
            Enumerable.Range(0, Table.Count).Count(i => Table.Owner(i) == actor && Table.Kind(i) == kind);

        public byte Flags60(int handle) => (byte)(Record(handle)[CombatRecords.Flags] & 0x60);

        public bool Accepts(int actor, int source, int kind) => World.EffectServices.Accepts((short)actor, (short)source, (sbyte)kind);
    }

    // sub_80920: the opposed kinds, the toggles and the refusals ------------------------------------------------------

    [Theory]
    [InlineData(7, 12)]
    [InlineData(12, 7)]
    [InlineData(22, 47)]
    [InlineData(47, 22)]
    public void AnOpposedKindIsRemovedAndTheNewOneRefused(int effect, int opposed)
    {
        var f = new Fixture();
        f.Has(3, opposed);
        Assert.False(f.Accepts(3, 2, effect));
        Assert.Equal(0, f.Count(3, opposed));
        Assert.Equal(0, f.Count(3, effect));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(12)]
    [InlineData(22)]
    [InlineData(47)]
    [InlineData(5)]
    public void WithoutTheOpposedKindTheEffectIsTaken(int effect)
    {
        var f = new Fixture();
        f.Has(3, 20);
        Assert.True(f.Accepts(3, 2, effect));
        Assert.Equal(1, f.Count(3, 20));
    }

    [Fact]
    public void KindSeventeenToggles()
    {
        var f = new Fixture();
        f.Has(3, 17);
        Assert.False(f.Accepts(3, 2, 17));
        Assert.Equal(0, f.Count(3, 17));
        Assert.True(f.Accepts(3, 2, 17));
        Assert.Equal(0x60, f.Flags60(3));
    }

    [Fact]
    public void KindNineIsRefusedForRaceNineAndTogglesOtherwise()
    {
        var f = new Fixture();
        f.Character(3)[CombatRecords.Race] = 9;
        f.Has(3, 9);
        Assert.False(f.Accepts(3, 2, 9));
        Assert.Equal(1, f.Count(3, 9));                  // refused outright: the old one stays
        f.Character(3)[CombatRecords.Race] = 4;
        Assert.False(f.Accepts(3, 2, 9));
        Assert.Equal(0, f.Count(3, 9));                  // the toggle removes it
        Assert.True(f.Accepts(3, 2, 9));
    }

    [Fact]
    public void KindFiftyOneIsRefusedByConditionTwentyOneOrTraitNine()
    {
        var f = new Fixture();
        Assert.True(f.Accepts(3, 2, 51));
        f.Has(3, 21);
        Assert.False(f.Accepts(3, 2, 51));
        var g = new Fixture();
        BinaryPrimitives.WriteInt16LittleEndian(g.Record(3)[22..], 13);   // trait mask 0x628 has bit 9
        Assert.False(g.Accepts(3, 2, 51));
        BinaryPrimitives.WriteInt16LittleEndian(g.Record(3)[22..], 1);    // mask 0x200A0 has not
        Assert.True(g.Accepts(3, 2, 51));
    }

    [Fact]
    public void KindsFiftyOneAndThirtyFourClearTheActionWordsLowestBit()
    {
        var f = new Fixture();
        f.World.CombatState.ActionWords[3] = 0xFF;
        Assert.True(f.Accepts(3, 2, 51));
        Assert.Equal(0xFE, f.World.CombatState.ActionWords[3]);
        f.World.CombatState.ActionWords[3] = 0xFF;
        Assert.True(f.Accepts(3, 2, 34));
        Assert.Equal(0, f.World.CombatState.ActionWords[3]);          // kind 34 cleared the whole word first
    }

    [Fact]
    public void KindThirtyThreeClearsBitOneAndTheWaitFlagKindThirtyFourClearsBoth()
    {
        var f = new Fixture();
        f.World.CombatState.ActionWords[3] = 0x13;
        f.World.CombatState.Waiting[3] = 1;
        Assert.True(f.Accepts(3, 2, 33));
        Assert.Equal(0x11, f.World.CombatState.ActionWords[3]);
        Assert.Equal(0, f.World.CombatState.Waiting[3]);
        f.World.CombatState.ActionWords[4] = 0x13;
        f.World.CombatState.Waiting[4] = 1;
        Assert.True(f.Accepts(4, 2, 34));
        Assert.Equal(0, f.World.CombatState.ActionWords[4]);
        Assert.Equal(0, f.World.CombatState.Waiting[4]);
    }

    [Fact]
    public void KindsThirtyThreeAndThirtyFourLeaveActorsWithoutACharacterAlone()
    {
        var f = new Fixture();
        BinaryPrimitives.WriteInt16LittleEndian(f.Record(3)[4..], 40);    // no character (40 is not below 17)
        f.World.CombatState.ActionWords[3] = 0x13;
        f.World.CombatState.Waiting[3] = 1;
        Assert.True(f.Accepts(3, 2, 33));
        Assert.Equal(0x13, f.World.CombatState.ActionWords[3]);
        Assert.Equal(1, f.World.CombatState.Waiting[3]);
        Assert.True(f.Accepts(3, 2, 34));
        Assert.Equal(0x12, f.World.CombatState.ActionWords[3]);           // only the last clear, which has no combatant test
        Assert.Equal(1, f.World.CombatState.Waiting[3]);
    }

    [Theory]
    [InlineData(34, new[] { 29 }, false)]
    [InlineData(34, new[] { 21 }, false)]
    [InlineData(34, new[] { 29, 35 }, true)]         // condition 35 (byte 4 bit 8) skips the test for kind 34
    [InlineData(34, new[] { 35 }, true)]
    [InlineData(34, new[] { 4 }, true)]
    [InlineData(47, new[] { 29 }, false)]
    [InlineData(47, new[] { 21 }, false)]
    [InlineData(47, new[] { 29, 35 }, false)]        // kind 47 tests whatever else is held
    [InlineData(47, new[] { 35 }, true)]
    public void KindsThirtyFourAndFortySevenAreRefusedByConditionsTwentyNineAndTwentyOne(int effect, int[] held, bool taken)
    {
        var f = new Fixture();
        f.Has(3, held);
        Assert.Equal(taken, f.Accepts(3, 2, effect));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(17)]
    public void KindsThreeTenElevenAndSeventeenSetTheFlagBits(int kind)
    {
        var f = new Fixture();
        f.Record(2)[CombatRecords.Flags] = 0x81;
        Assert.True(f.Accepts(2, -1, kind));
        Assert.Equal(0xE1, f.Record(2)[CombatRecords.Flags]);
    }

    [Fact]
    public void OtherKindsLeaveTheFlagBitsAlone()
    {
        var f = new Fixture();
        f.Record(2)[CombatRecords.Flags] = 0x81;
        Assert.True(f.Accepts(2, -1, 5));
        Assert.Equal(0x81, f.Record(2)[CombatRecords.Flags]);
    }

    [Fact]
    public void AnInstanceOfTheKindAlreadyThereIsRemovedWhenTheNewOneIsTaken()
    {
        var f = new Fixture();
        f.Has(3, 5, 5, 6);
        Assert.True(f.Accepts(3, 2, 5));
        Assert.Equal(0, f.Count(3, 5));
        Assert.Equal(1, f.Count(3, 6));
        Assert.Contains("cancel 3 0", f.Rules.Queue);
    }

    [Fact]
    public void CheckedApplicationInsertsTheAcceptedEffect()
    {
        var f = new Fixture();
        f.Has(3, 5);
        f.Effects.ApplyChecked(3, 2, 77, 5, 30, 0);
        Assert.Equal(1, f.Count(3, 5));                    // the old one went, the new one came
        Assert.Contains("schedule 130 3 0", f.Rules.Queue);
        f.Has(3, 12);
        f.Effects.ApplyChecked(3, 2, 77, 7, 30, 0);        // opposed to 12: refused, 12 removed
        Assert.Equal(0, f.Count(3, 7));
        Assert.Equal(0, f.Count(3, 12));
    }

    // charm (kind 10) ---------------------------------------------------------------------------------------------------

    [Fact]
    public void CharmGivesTheSourcesAllegianceAndForgetsThePlannedTarget()
    {
        var f = new Fixture();
        f.Record(6)[CombatRecords.Allegiance] = 7;
        f.Record(5)[CombatRecords.Allegiance] = 2;
        f.World.CombatState.PlannedTarget[5] = 4;
        Assert.True(f.Accepts(5, 6, 10));
        Assert.Equal(7, f.Record(5)[CombatRecords.Allegiance]);
        Assert.Equal(-1, f.World.CombatState.PlannedTarget[5]);
        Assert.Equal(0x60, f.Flags60(5));
        Assert.Empty(f.Host.Messages);                     // only a party member announces it
    }

    [Fact]
    public void CharmWithNoSourceMakesAllegianceOne()
    {
        var f = new Fixture();
        f.Record(5)[CombatRecords.Allegiance] = 2;
        Assert.True(f.Accepts(5, -1, 10));
        Assert.Equal(1, f.Record(5)[CombatRecords.Allegiance]);
    }

    [Fact]
    public void CharmOfAPartyMemberIsAnnouncedWithItsName()
    {
        var f = new Fixture();
        "Tithian"u8.CopyTo(f.Record(2)[40..]);
        Assert.True(f.Accepts(2, 6, 10));
        Assert.Equal(["Tithian is charmed"], f.Host.Messages);
    }

    [Fact]
    public void CharmRemovesTheCharmAlreadyThereBeforeTheNewOneGoesIn()
    {
        var f = new Fixture();
        f.Has(5, 10);
        f.Record(6)[CombatRecords.Allegiance] = 7;
        f.Character(5)[60] = 3;
        Assert.True(f.Accepts(5, 6, 10));
        Assert.Equal(0, f.Count(5, 10));
        // the removal's hook ran first (the character's own allegiance), then the source's allegiance replaced it
        Assert.Equal(7, f.Record(5)[CombatRecords.Allegiance]);
    }

    // sub_80BCF: what a removal undoes ------------------------------------------------------------------------------------

    [Fact]
    public void RemovingACharmRestoresTheCharactersAllegiance()
    {
        var f = new Fixture();
        f.Has(5, 10);
        f.Record(5)[CombatRecords.Allegiance] = 7;
        f.Character(5)[60] = 3;
        f.Effects.RemoveKind(5, 10);
        Assert.Equal(3, f.Record(5)[CombatRecords.Allegiance]);
    }

    [Fact]
    public void TheHookDoesNothingForAKindTheActorDoesNotHold()
    {
        var f = new Fixture();
        f.Record(5)[CombatRecords.Allegiance] = 7;
        f.Character(5)[60] = 3;
        f.World.EffectServices.BeforeRemove(5, 10);
        Assert.Equal(7, f.Record(5)[CombatRecords.Allegiance]);
        f.World.EffectServices.BeforeRemove(5, 200);        // out of the conditions
        f.World.EffectServices.BeforeRemove(5, -3);
    }

    [Fact]
    public void KindSixtyFiveRemovesTheFirstKindSixtyFourEffectItIsTheSourceOf()
    {
        var f = new Fixture();
        f.Effects.Insert(2, 4, 0, 64, -1, 0);               // owner 2, source 4: the first in the list
        f.Effects.Insert(3, 5, 0, 64, -1, 0);
        f.Effects.Insert(3, 4, 0, 64, -1, 0);
        f.Effects.Insert(4, 4, 0, 65, -1, 0);
        f.Effects.RemoveKind(4, 65);
        Assert.Equal(0, f.Count(2, 64));                    // removed by its own owner and serial
        Assert.Equal(2, f.Count(3, 64));
        Assert.Equal(0, f.Count(4, 65));
    }

    [Fact]
    public void KindSixtyFiveWithNoKindSixtyFourSourceRemovesNothing()
    {
        var f = new Fixture();
        f.Effects.Insert(3, 5, 0, 64, -1, 0);
        f.Effects.Insert(4, 4, 0, 65, -1, 0);
        f.Effects.RemoveKind(4, 65);
        Assert.Equal(1, f.Count(3, 64));
        Assert.Equal(0, f.Count(4, 65));
    }

    [Theory]
    [InlineData(70, Temporary7)]
    [InlineData(71, Temporary6)]
    [InlineData(72, Temporary8)]
    public void KindsSeventyToSeventyTwoDestroyTheirTemporaryItems(int kind, short item)
    {
        var f = new Fixture();
        BinaryPrimitives.WriteInt16LittleEndian(f.Item(0), item);
        BinaryPrimitives.WriteInt16LittleEndian(f.Item(0)[2..], 2);          // a stack of two
        BinaryPrimitives.WriteInt16LittleEndian(f.Item(1), 4000);            // another item stays
        BinaryPrimitives.WriteInt16LittleEndian(f.Item(1)[2..], 1);
        f.Has(1, kind);
        f.Effects.RemoveKind(1, (byte)kind);
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(f.Item(0)));
        var pack = f.World.Contents.Gather(1);
        var left = Enumerable.Range(0, pack.Count).Where(i => pack[i].Kind == ObjectKind.Item).Select(i => pack[i].Index).ToArray();
        Assert.Equal([1], left);
    }

    [Fact]
    public void AnActorAboveThePartyDestroysItsTemporaryItemsToo()
    {
        var f = new Fixture();
        BinaryPrimitives.WriteInt16LittleEndian(f.Item(2), Temporary8);
        BinaryPrimitives.WriteInt16LittleEndian(f.Item(2)[2..], 1);
        f.Has(5, 72);
        f.Effects.RemoveKind(5, 72);
        Assert.Equal(0, BinaryPrimitives.ReadInt16LittleEndian(f.Item(2)));
    }

    [Fact]
    public void KindSixtyNineIsGivenAgainFromTheRecordAtPositionSixtyNineUntilItsChargesRunOut()
    {
        var f = new Fixture();
        f.Has(1, 69);
        f.Table.Write(69, 7, 3, 55, 0, 0, 0, 2);            // the record at position 69: source 3, parameter 55, auxiliary 2
        f.Effects.RemoveKind(1, 69);
        // each removal of the kind finds the record at position 69 one charge poorer and gives the effect again (duration 600 after the
        // clock's 100): two renewals, then none
        Assert.Equal(0, f.Table.Auxiliary(69));
        Assert.Equal(["schedule 700 1 0", "schedule 700 1 0"], f.Rules.Queue.Where(q => q.StartsWith("schedule")).ToArray());
        // BUG (kept): after the hook returns, remove_kind removes the record at the position it found before, which by then holds the
        // effect the hook inserted, so nothing is left
        Assert.Equal(0, f.Count(1, 69));
    }

    [Fact]
    public void KindSixtyNineWithNoChargesIsRemovedPlainly()
    {
        var f = new Fixture();
        f.Has(1, 69);
        f.Table.Write(69, 7, 3, 55, 0, 0, 0, 0);
        f.Effects.RemoveKind(1, 69);
        Assert.Equal(0, f.Count(1, 69));
        Assert.DoesNotContain(f.Rules.Queue, q => q.StartsWith("schedule"));
        f.Has(1, 69);
        f.Table.Write(69, 7, 3, 55, 0, 0, 0, 0xFF);         // the byte is signed: -1 is no charge
        f.Effects.RemoveKind(1, 69);
        Assert.Equal(0, f.Count(1, 69));
    }

    [Fact]
    public void AMemberKeepsItsFlagBitsWhileAnotherOfTheFourConditionsHolds()
    {
        var f = new Fixture();
        f.Has(2, 17, 10);
        f.Record(2)[CombatRecords.Flags] = 0xE1;
        f.Effects.RemoveKind(2, 17);
        Assert.Equal(0x60, f.Flags60(2));                   // the charm still holds
        f.Effects.RemoveKind(2, 10);
        Assert.Equal(0x00, f.Flags60(2));
        Assert.Equal(0x81, f.Record(2)[CombatRecords.Flags]);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(17)]
    public void TheLastOfTheFourConditionsToGoClearsTheFlagBits(int kind)
    {
        var f = new Fixture();
        f.Has(2, kind);
        f.Record(2)[CombatRecords.Flags] = 0xE1;
        f.Effects.RemoveKind(2, (byte)kind);
        Assert.Equal(0x81, f.Record(2)[CombatRecords.Flags]);
    }

    [Theory]
    [InlineData(3, 11)]
    [InlineData(11, 3)]
    [InlineData(10, 3)]
    [InlineData(17, 11)]
    public void EachOfTheFourKeepsTheBitsForTheOthers(int removed, int other)
    {
        var f = new Fixture();
        f.Has(2, removed, other);
        f.Record(2)[CombatRecords.Flags] = 0x01;
        f.Effects.RemoveKind(2, (byte)removed);
        Assert.Equal(0x60, f.Flags60(2));
    }

    [Fact]
    public void TheFlagBitsAreLeftAloneForAnActorAboveThePartyAndForOtherKinds()
    {
        var f = new Fixture();
        f.Has(5, 17);
        f.Record(5)[CombatRecords.Flags] = 0xE1;
        f.Effects.RemoveKind(5, 17);
        Assert.Equal(0xE1, f.Record(5)[CombatRecords.Flags]);
        f.Has(2, 6);
        f.Record(2)[CombatRecords.Flags] = 0xE1;
        f.Effects.RemoveKind(2, 6);
        Assert.Equal(0xE1, f.Record(2)[CombatRecords.Flags]);
    }

    [Fact]
    public void ARemovedEffectsHookRunsWhileItStillCountsAndTheRecalculationAfter()
    {
        var f = new Fixture();
        f.Has(2, 17);
        f.Record(2)[CombatRecords.Flags] = 0xE1;
        f.Effects.RemoveSerial(2, 0);
        Assert.Equal(0, f.Count(2, 17));
        Assert.Equal(0x81, f.Record(2)[CombatRecords.Flags]);
    }

    // sub_83B48: the attributes ---------------------------------------------------------------------------------------------

    private static void Bases(Fixture f, int handle, params int[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            f.Character(handle)[0x1B + i] = (byte)values[i];
        }
    }

    private static int[] Attributes(Fixture f, int handle) => [.. Enumerable.Range(0, 6).Select(i => (int)(sbyte)f.Record(handle)[CombatRecords.Abilities + i])];

    [Fact]
    public void WithNoEffectsOrItemsTheAttributesAreTheCharactersBases()
    {
        var f = new Fixture();
        Bases(f, 3, 10, 11, 12, 13, 14, 15);
        f.World.EffectServices.Recalculate(3);
        Assert.Equal([10, 11, 12, 13, 14, 15], Attributes(f, 3));
    }

    [Fact]
    public void TheBasesAreSignedBytesAndAValueAboveTwentyFiveBecomesTwentyFive()
    {
        var f = new Fixture();
        Bases(f, 3, 0xFE, 26, 25, 0x7F, 3, 0);
        f.World.EffectServices.Recalculate(3);
        Assert.Equal([-2, 25, 25, 25, 3, 0], Attributes(f, 3));
    }

    [Fact]
    public void KindSixtyThreeRaisesTheFirstAttributeToTwentyFour()
    {
        var f = new Fixture();
        Bases(f, 3, 10, 11, 12, 13, 14, 15);
        f.Has(3, 63);
        f.World.EffectServices.Recalculate(3);
        Assert.Equal([24, 11, 12, 13, 14, 15], Attributes(f, 3));
        var g = new Fixture();
        Bases(g, 3, 25, 11, 12, 13, 14, 15);
        g.Has(3, 63);
        g.World.EffectServices.Recalculate(3);
        Assert.Equal(25, Attributes(g, 3)[0]);                          // the floor is the higher of the two, then the cap
    }

    [Fact]
    public void KindsSixtyFourToSixtyEightAddTheirAuxiliaryToTheFirstAttributeBetweenThreeAndTwentyFour()
    {
        var f = new Fixture();
        Bases(f, 3, 10, 11, 12, 13, 14, 15);
        f.Effects.Insert(3, 0, 0, 64, -1, 5);
        f.Effects.Insert(3, 0, 0, 68, -1, 0xFE);                        // -2
        f.World.EffectServices.Recalculate(3);
        Assert.Equal([13, 11, 12, 13, 14, 15], Attributes(f, 3));
        var g = new Fixture();
        Bases(g, 3, 20, 11, 12, 13, 14, 15);
        g.Effects.Insert(3, 0, 0, 66, -1, 9);
        g.World.EffectServices.Recalculate(3);
        Assert.Equal(24, Attributes(g, 3)[0]);                          // 29 clamps to 24
        var h = new Fixture();
        Bases(h, 3, 4, 11, 12, 13, 14, 15);
        h.Effects.Insert(3, 0, 0, 67, -1, 0xF0);
        h.World.EffectServices.Recalculate(3);
        Assert.Equal(3, Attributes(h, 3)[0]);                           // -12 clamps to 3
    }

    [Fact]
    public void TheClampOfTheFirstAttributeOnlyHappensWhenAnEffectAddsToIt()
    {
        var f = new Fixture();
        Bases(f, 3, 30, 11, 12, 13, 14, 15);
        f.Effects.Insert(3, 0, 0, 40, -1, 5);                           // an unrelated kind
        f.World.EffectServices.Recalculate(3);
        Assert.Equal(25, Attributes(f, 3)[0]);                          // only the cap of 25
        var g = new Fixture();
        Bases(g, 3, 30, 11, 12, 13, 14, 15);
        g.Effects.Insert(3, 0, 0, 64, -1, 0);
        g.World.EffectServices.Recalculate(3);
        Assert.Equal(24, Attributes(g, 3)[0]);                          // the clamp to 24 came first
    }

    [Fact]
    public void KindNineteenFixesTheFourthAndFifthAttributesAtThree()
    {
        var f = new Fixture();
        Bases(f, 3, 10, 11, 12, 13, 14, 15);
        f.Has(3, 19);
        f.World.EffectServices.Recalculate(3);
        Assert.Equal([10, 11, 12, 3, 3, 15], Attributes(f, 3));
    }

    [Fact]
    public void OtherEffectsOfOtherActorsAreIgnored()
    {
        var f = new Fixture();
        Bases(f, 3, 10, 11, 12, 13, 14, 15);
        f.Has(2, 19);
        f.Has(4, 63);
        f.World.EffectServices.Recalculate(3);
        Assert.Equal([10, 11, 12, 13, 14, 15], Attributes(f, 3));
    }

    [Theory]
    [InlineData(0xFA, 0)]
    [InlineData(0xFB, 1)]
    [InlineData(0xFC, 2)]
    [InlineData(0xFD, 3)]
    [InlineData(0xFE, 4)]
    [InlineData(0xFF, 5)]
    public void AnItemWithASpecialOfFAToFFAddsToItsAttribute(int special, int attribute)
    {
        var f = new Fixture();
        Bases(f, 1, 10, 11, 12, 13, 14, 15);
        f.Item(0)[CombatRecords.ItemSpecial] = (byte)special;
        f.Item(0)[CombatRecords.ItemCooldown] = 3;
        f.World.EffectServices.Recalculate(1);
        var expected = new[] { 10, 11, 12, 13, 14, 15 };
        expected[attribute] += 3;
        Assert.Equal(expected, Attributes(f, 1));
    }

    [Fact]
    public void AnItemWithAnotherSpecialIsIgnored()
    {
        var f = new Fixture();
        Bases(f, 1, 10, 11, 12, 13, 14, 15);
        f.Item(0)[CombatRecords.ItemSpecial] = 0xF9;
        f.Item(0)[CombatRecords.ItemCooldown] = 3;
        f.World.EffectServices.Recalculate(1);
        Assert.Equal([10, 11, 12, 13, 14, 15], Attributes(f, 1));
    }

    [Fact]
    public void AnItemValueFromSixteenToThirtyOneSetsTheFloor()
    {
        var f = new Fixture();
        Bases(f, 1, 10, 22, 12, 13, 14, 15);
        f.Item(0)[CombatRecords.ItemSpecial] = 0xFA;
        f.Item(0)[CombatRecords.ItemCooldown] = 18;
        f.Item(1)[CombatRecords.ItemSpecial] = 0xFB;
        f.Item(1)[CombatRecords.ItemCooldown] = 20;
        f.World.EffectServices.Recalculate(1);
        // attribute 0: the floor 18 beats the sum 10; attribute 1: the sum 22 beats the floor 20; the others' floors are their bases
        Assert.Equal([18, 22, 12, 13, 14, 15], Attributes(f, 1));
    }

    [Fact]
    public void TheHighestFloorWins()
    {
        var f = new Fixture();
        Bases(f, 1, 10, 11, 12, 13, 14, 15);
        f.Item(0)[CombatRecords.ItemSpecial] = 0xFA;
        f.Item(0)[CombatRecords.ItemCooldown] = 16;
        f.Item(1)[CombatRecords.ItemSpecial] = 0xFA;
        f.Item(1)[CombatRecords.ItemCooldown] = 19;
        f.World.EffectServices.Recalculate(1);
        Assert.Equal(19, Attributes(f, 1)[0]);
        var g = new Fixture();
        Bases(g, 1, 20, 11, 12, 13, 14, 15);
        g.Item(0)[CombatRecords.ItemSpecial] = 0xFA;
        g.Item(0)[CombatRecords.ItemCooldown] = 16;
        g.World.EffectServices.Recalculate(1);
        Assert.Equal(20, Attributes(g, 1)[0]);                          // the base is the floor's start
    }

    [Fact]
    public void AnItemValueOfThirtyTwoOrMoreTakesTheValueLessThirtyOneOffTheSum()
    {
        var f = new Fixture();
        Bases(f, 1, 10, 11, 12, 13, 14, 15);
        f.Item(0)[CombatRecords.ItemSpecial] = 0xFD;
        f.Item(0)[CombatRecords.ItemCooldown] = 32;                      // -1
        f.Item(1)[CombatRecords.ItemSpecial] = 0xFD;
        f.Item(1)[CombatRecords.ItemCooldown] = 35;                      // -4
        f.World.EffectServices.Recalculate(1);
        Assert.Equal([10, 11, 12, 8, 14, 15], Attributes(f, 1));
    }

    [Fact]
    public void KindNineteenOverridesTheFloorAndTheSumForAttributesThreeAndFour()
    {
        var f = new Fixture();
        Bases(f, 1, 10, 11, 12, 13, 14, 15);
        f.Has(1, 19, 63);
        f.Item(0)[CombatRecords.ItemSpecial] = 0xFD;
        f.Item(0)[CombatRecords.ItemCooldown] = 20;
        f.World.EffectServices.Recalculate(1);
        Assert.Equal([24, 11, 12, 3, 3, 15], Attributes(f, 1));
    }

    [Fact]
    public void ItemsThatAreNotItemsInTheContentsAreSkipped()
    {
        var f = new Fixture();
        Bases(f, 1, 10, 11, 12, 13, 14, 15);
        f.Character(1)[CombatRecords.ItemSpecial] = 0xFA;               // the character record is in the list too, as a record
        f.Character(1)[CombatRecords.ItemCooldown] = 5;
        f.World.EffectServices.Recalculate(1);
        Assert.Equal([10, 11, 12, 13, 14, 15], Attributes(f, 1));
    }

    [Fact]
    public void ANonCombatantOrACreatureWithoutACharacterIsLeftAlone()
    {
        var f = new Fixture();
        Bases(f, 3, 10, 11, 12, 13, 14, 15);
        f.Record(3)[CombatRecords.Abilities] = 99;
        BinaryPrimitives.WriteInt16LittleEndian(f.Record(3)[4..], 17);   // the character reference is not below 17
        f.World.EffectServices.Recalculate(3);
        Assert.Equal(99, f.Record(3)[CombatRecords.Abilities]);
        f.World.EffectServices.Recalculate(PackOfOne);                    // an item
        f.World.EffectServices.Recalculate(100);                          // nothing
    }

    [Fact]
    public void RemovingAnEffectRecalculatesTheActorsAttributes()
    {
        var f = new Fixture();
        Bases(f, 3, 10, 11, 12, 13, 14, 15);
        f.Has(3, 19);
        f.Effects.RemoveKind(3, 19);
        Assert.Equal([10, 11, 12, 13, 14, 15], Attributes(f, 3));
        f.Record(3)[CombatRecords.Abilities + 3] = 3;
        f.Has(3, 19);
        f.Effects.RemoveKind(3, 19);
        Assert.Equal(13, Attributes(f, 3)[3]);
    }

    // sub_8400D with sub_845BD: the heal ----------------------------------------------------------------------------------

    private static void Hit(Fixture f, int handle, int hitPoints, int baseHitPoints, int status = 1)
    {
        BinaryPrimitives.WriteInt16LittleEndian(f.Record(handle), (short)hitPoints);
        BinaryPrimitives.WriteInt16LittleEndian(f.Character(handle)[8..], (short)baseHitPoints);
        f.Record(handle)[CombatRecords.Status] = (byte)status;
    }

    private static short HitPoints(Fixture f, int handle) => BinaryPrimitives.ReadInt16LittleEndian(f.Record(handle));

    [Theory]
    [InlineData(10, 30, 5, 15)]       // less than the room
    [InlineData(10, 30, 20, 30)]      // exactly the room
    [InlineData(10, 30, 50, 30)]      // more than the room: up to the base
    [InlineData(30, 30, 5, 30)]       // nothing to heal
    [InlineData(40, 30, 5, 40)]       // above the base: no change (the room is negative)
    [InlineData(10, 30, 0, 10)]
    [InlineData(10, 30, -5, 10)]      // a negative amount does not hurt
    [InlineData(-3, 5, 100, 5)]       // from below zero
    public void HealRaisesHitPointsUpToTheBase(int hitPoints, int baseHitPoints, int amount, int expected)
    {
        var f = new Fixture();
        Hit(f, 3, hitPoints, baseHitPoints);
        f.World.EffectServices.Heal(3, (short)amount);
        Assert.Equal(expected, HitPoints(f, 3));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 4)]
    [InlineData(5, 5)]
    public void HealPutsAnUnconsciousCreatureBackInCondition(int status, int expected)
    {
        var f = new Fixture();
        Hit(f, 3, 10, 30, status);
        f.World.EffectServices.Heal(3, 5);
        Assert.Equal(expected, f.Record(3)[CombatRecords.Status]);
    }

    [Fact]
    public void HealRestoresTheStatusEvenWhenNothingIsHealed()
    {
        var f = new Fixture();
        Hit(f, 3, 30, 30, 2);
        f.World.EffectServices.Heal(3, 5);
        Assert.Equal(30, HitPoints(f, 3));
        Assert.Equal(1, f.Record(3)[CombatRecords.Status]);
    }

    [Fact]
    public void WithoutEffectsTheRulesStopWithTheUnsupportedSignal()
    {
        var f = new Fixture();
        var bare = new GameWorld(f.World.Objects, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
            new TriggerTable(0), new LoggedScriptWorld(_ => { }));
        Assert.Throws<ScriptUnsupportedException>(() => bare.EffectServices.Accepts(3, 2, 5));
        Assert.Throws<ScriptUnsupportedException>(() => bare.EffectServices.BeforeRemove(3, 5));
    }
}
