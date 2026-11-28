using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The combat AI's power book on a small synthetic world: the slot count of a spell level (sub_6809C with sub_684B2), the memorising of a
/// creature's spell list (sub_679D9) and the reads and writes of its bytes (sub_67CE6, sub_68065, sub_67DEB, sub_6518B), and the psionic upkeep
/// of a party member (sub_66E47 with sub_66B9C). The expectations are worked out by hand from the matched C and the assembly; the original has no
/// captured case for the book itself (the arena fight is CombatAiPowersFightTests).
/// </summary>
public sealed class AiPowerBookTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;

    // exe offsets of the tables (AiTables)
    private const int PowerBlockAt = 282512;
    private const int SlotRowsAt = 298948;
    private const int SlotLimitsAt = 298968;

    private sealed class Rig
    {
        public byte[] Combat { get; } = new byte[42 * CombatStride];
        public byte[] Characters { get; } = new byte[20 * CharacterStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public byte[] Records { get; } = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        public GameWorld World { get; }

        public Rig()
        {
            var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
                new byte[ObjectLayout.FieldCount], [21, CombatStride, 1, CharacterStride, 20]), Catalog, [new byte[210], Combat, null, Characters, new byte[200]]);
            World = new GameWorld(store, new ActorTable(Records), new WorldRegisters(), new TriggerTable(8), new LoggedScriptWorld(_ => { }))
            {
                Map = new RegionGrid(new byte[RegionGrid.Cells]),
            };
            var image = new byte[300_000];
            // the slot rows: class 2 holds rows 3 and 4 (0x43), row 3 is offset -1, parity 0, limit 9 (0x900), row 4 offset 5, parity 0, limit 3 (0x360)
            image[SlotRowsAt + 2] = 0x43;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(SlotLimitsAt + 6), 0x900);
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(SlotLimitsAt + 8), 0x360);
            // spell list 1: powers 10, 11, 12 and four empty slots; the group (spell level) of 10 and 11 is 1, of 12 is 2; kinds 1 for 10 and 12, 2 for 11
            for (var slot = 0; slot < 7; slot++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(image.AsSpan(PowerBlockAt + 0x110 + 14 + slot * 2), slot < 3 ? (short)(10 + slot) : (short)-1);
            }
            (image[PowerBlockAt + 0x19C + 7 * 10], image[PowerBlockAt + 0x19D + 7 * 10]) = (1, 1);
            (image[PowerBlockAt + 0x19C + 7 * 11], image[PowerBlockAt + 0x19D + 7 * 11]) = (1, 2);
            (image[PowerBlockAt + 0x19C + 7 * 12], image[PowerBlockAt + 0x19D + 7 * 12]) = (2, 1);
            World.CombatAi.Tables = AiTables.FromExecutable(image);
        }

        /// <summary>A combatant: handle = pool index = character index; class 2 at the given level, spell list 1, base hit points 20, wisdom 14.</summary>
        public void Creature(int handle, int level, int hitPoints, int list = 1)
        {
            Catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)handle);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(handle * CombatStride), (short)hitPoints);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(handle * CombatStride + 4), (short)handle);
            Combat[handle * CombatStride + 28] = 1;
            Combat[handle * CombatStride + 34 + 4] = 14;
            var character = handle * CharacterStride;
            Characters[character + 33] = 2;
            Characters[character + 36] = (byte)level;
            Characters[character + 62] = (byte)list;
            BinaryPrimitives.WriteInt16LittleEndian(Characters.AsSpan(character + 8), 20);
        }
    }

    [Fact]
    public void TheSlotsOfASpellLevelCombineTheClassLevelAndTheWisdomRows()
    {
        var rig = new Rig();
        rig.Creature(5, 9, 20);
        var book = rig.World.CombatAi.Book;
        // row 3: 9 - 9/2 - (level - 1); row 4: 14 - 7 - (level + 5), one more when it is 1 and the score's parity matches, at most 3
        Assert.Equal([7, 4, 3, 2, 1, 0, 0], Enumerable.Range(1, 7).Select(level => book.SpellSlots(5, 3, level)));
        // a mask the class does not share gives none
        Assert.Equal(0, book.SpellSlots(5, 1, 1));
    }

    [Fact]
    public void ACreatureMemorisesItsListScaledByItsHitPointsAndDealsTheUsesOverTheList()
    {
        var rig = new Rig();
        rig.Creature(5, 9, 10);          // half its base hit points: the slots are halved (7, 4, 3 -> 3, 2, 1)
        var book = rig.World.CombatAi.Book;
        // level 1 has 3 uses for powers 10 and 11, level 2 has 1 for power 12; they are dealt one at a time over the list
        Assert.Equal(2, book.Uses(5, 10));
        Assert.Equal(1, book.Uses(5, 11));
        Assert.Equal(2, book.Uses(5, 12));
        Assert.True(book.Holds(5, 10) && book.Holds(5, 11) && book.Holds(5, 12));
        Assert.False(book.Holds(5, 13));
        Assert.Equal(0, book.Uses(5, 13));
    }

    [Fact]
    public void ASpentUseIsKeptAndTheListFiltersByKindsAndGroup()
    {
        var rig = new Rig();
        rig.Creature(5, 9, 10);
        var book = rig.World.CombatAi.Book;
        var powers = new short[0x8A];
        Assert.Equal(3, book.Usable(5, powers, 3, 0xFF));
        Assert.Equal([10, 11, 12], powers[..3]);
        Assert.Equal(2, book.Usable(5, powers, 1, 0xFF));
        Assert.Equal([10, 12], powers[..2]);
        Assert.Equal(2, book.Usable(5, powers, 3, 1));
        book.Spend(5, 10);
        book.Spend(5, 10);
        book.Spend(5, 10);       // no use left: nothing changes
        Assert.Equal(0, book.Uses(5, 10));
        Assert.True(book.Holds(5, 10));
        Assert.Equal(2, book.Uses(5, 12));
    }

    [Fact]
    public void ForgettingTheCreaturesMemorisesThemAgainAtFullStrength()
    {
        var rig = new Rig();
        rig.Creature(5, 9, 20);
        var book = rig.World.CombatAi.Book;
        // seven uses of level 1 dealt alternately over powers 10 and 11, four of level 2 on power 12
        Assert.Equal([4, 3, 4], new[] { 10, 11, 12 }.Select(power => book.Uses(5, power)));
        book.Spend(5, 12);
        Assert.Equal(3, book.Uses(5, 12));
        book.Clear();
        rig.Combat[5 * CombatStride] = 10;      // hurt before it is asked again: the same slots scaled by one half
        Assert.Equal([2, 1, 2], new[] { 10, 11, 12 }.Select(power => book.Uses(5, power)));
    }

    [Fact]
    public void APowerOffTheListIsNotHeldAndAPartyMemberHoldsWhatItsBytesSay()
    {
        var rig = new Rig();
        rig.Creature(5, 9, 20, list: 3);         // list 3 is empty in this image
        var book = rig.World.CombatAi.Book;
        Assert.False(book.Holds(5, 10));
        book.PartyBytes[2 * 0x8A + 10] = 0x31;     // member 2: held, three uses
        Assert.True(book.Holds(2, 10));
        Assert.Equal(3, book.Uses(2, 10));
        Assert.False(book.Holds(2, 11));
        book.PartyCounters[2 * 30 + 1] = 4;        // member 2's slots of level 1: spending power 10 takes one
        book.Spend(2, 10);
        Assert.Equal(3, book.PartyCounters[2 * 30 + 1]);
        Assert.Equal(3, book.Uses(2, 10));         // the memorised byte is not touched
    }

    [Fact]
    public void APreparedPsionicPowerThatCannotBePaidForIsForgotten()
    {
        var rig = new Rig();
        rig.World.CombatState.PowerFlags[1 * 0x22 + 5] = 0x0A;      // known and prepared
        rig.World.CombatState.PowerFlags[1 * 0x22 + 6] = 0x08;      // known, not prepared
        for (var handle = 0; handle < 2; handle++)
        {
            rig.Catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(rig.Catalog.AsSpan(handle * 3 + 1), (short)handle);
            rig.Combat[handle * CombatStride + 28] = 1;
        }
        // the upkeep of power 5 is 3 points (3FB9:0002 + 8 * 5) and member 1 has 2
        var image = new byte[300_000];
        image[PowerBlockAt + 2 + 8 * 5] = 3;
        rig.World.CombatAi.Tables = AiTables.FromExecutable(image);
        BinaryPrimitives.WriteInt16LittleEndian(rig.Combat.AsSpan(1 * CombatStride + 2), 2);
        rig.World.CombatAi.Upkeep.Run(1);
        Assert.Equal(0x08, rig.World.CombatState.PowerFlags[1 * 0x22 + 5]);
        Assert.Equal(0x08, rig.World.CombatState.PowerFlags[1 * 0x22 + 6]);
        // a creature (handle 4 or more) has no upkeep
        rig.World.CombatAi.Upkeep.Run(7);
    }

    [Fact]
    public void APreparedPsionicPowerThatCanBePaidForIsCastAgainAndItsUpkeepIsTaken()
    {
        var rig = new Rig();
        var casts = new List<string>();
        rig.World.CombatAi.Upkeep.CastOverride = (caster, target, power, level) => casts.Add($"{caster}:{target}:{power}:{level}");
        rig.World.CombatState.PowerFlags[1 * 0x22 + 5] = 0x0A;
        rig.Catalog[1 * 3] = (byte)ObjectKind.Combatant;
        BinaryPrimitives.WriteInt16LittleEndian(rig.Catalog.AsSpan(1 * 3 + 1), 1);
        rig.Combat[1 * CombatStride + 28] = 1;
        var image = new byte[300_000];
        image[PowerBlockAt + 2 + 8 * 5] = 3;
        rig.World.CombatAi.Tables = AiTables.FromExecutable(image);
        BinaryPrimitives.WriteInt16LittleEndian(rig.Combat.AsSpan(1 * CombatStride + 2), 10);
        rig.World.CombatAi.Upkeep.Run(1);
        Assert.Equal(["1:1:143:1"], casts);        // on itself, at level 1 (sub_675D4 answers 1 for the psionic skill when the character lacks it)
        Assert.Equal(7, BinaryPrimitives.ReadInt16LittleEndian(rig.Combat.AsSpan(1 * CombatStride + 2)));
        Assert.Equal(0x0A, rig.World.CombatState.PowerFlags[1 * 0x22 + 5]);
    }
}
