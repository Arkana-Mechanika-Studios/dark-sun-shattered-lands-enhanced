using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The spell and psionic wrappers of the cast dispatcher (part "pcast").
public sealed partial class PowerEngine
{
    private const int PsionicDiscipline = 12;
    private const int FlagsPerMember = 0x22;
    private const int PreparedBit = 2;
    private const int FirstCostlessMark = 99;
    private const int NotEnoughPoints = 0x612;
    private const int CheckFumbled = 0x626;
    private const int CheckFailed = 0x645;

    /// <summary>The spell wrapper: turns the caster to face the target and casts at the caster's level for the power.</summary>
    // orig: sub_67F95 exe 0x5DFA5 (matched, overlay 160): when the two coordinate pairs differ the combat record's facing word (+56) becomes
    // sub_1975B of them (RouteBuilder.Direction); the level is sub_6824C (IPowerTable.Level); the counter arrives as a near offset and is rebuilt as
    // DS:offset, so a null counter reaches the direct cast as the data segment's byte 0; AX is the direct cast's
    public short SpellCast(short source, short target, short index, short x1, short y1, short x2, short y2, RepeatCounter? counter, int display)
    {
        if (x1 != x2 || y1 != y2)
        {
            var facing = World.PathService.Builder.Direction(x1, y1, x2, y2);
            CombatRecords.SetWord(World.CombatRecords.CombatantOf(source), CombatRecords.Facing, facing);
        }
        var table = World.PowerTable ?? throw new Scripting.ScriptUnsupportedException("The power descriptor table is not loaded.");
        return DirectCast(source, target, index, (byte)table.Level(source, index), x1, y1, x2, y2, counter ?? _dataSegmentCounter, display);
    }

    /// <summary>The psionic wrapper: permission, point cost, the power check, the active-power bit and the cast at descriptor index + 138.</summary>
    // orig: sub_66C00 exe 0x5CB30 (mechanical asm): a counter that is not null and not zero is a repeat: no permission, check or debit, the earlier
    // success byte is used. Otherwise the permission sub_66AE0 must hold (else the earlier success byte decides), the cost is twice 24 less the
    // target's character byte 27 for power 15, 3 / 8 / 13 / 18 by the target's highest level for powers 20 and 21, else byte 1 of the power's
    // record in 3FB9 (never below 0); too few points print DS:0612 for a party member and end; the check sub_6766D sets the success byte; a success
    // marks the party member's power as prepared (bit 1 of 37F0:0077 + 0x22 * member + power) unless the record's byte 2 is 99; a failure prints
    // DS:0626 (fumble) or DS:0645 and takes half the table cost; the full cost is taken from a first application whose success byte is positive; the
    // cast is descriptor index + 138 at the level of source class 12 (sub_675D4)
    // C: when the permission fails but the success byte of an earlier cast is still positive the cost is taken from a register the wrapper never sets:
    // the caller's DI, the dispatcher's y1 here
    // UNCERTAIN: that DI survives the overlay manager's far call
    public short PsionicCast(short source, short target, short index, short x1, short y1, short x2, short y2, RepeatCounter? counter, int display)
    {
        var records = World.CombatRecords;
        var table = World.PowerTable ?? throw new Scripting.ScriptUnsupportedException("The power descriptor table is not loaded.");
        var present = Presentation;
        var cost = (int)y1;
        var repeat = counter is not null && counter.Value != 0;
        if (!repeat)
        {
            var permitted = World.Psionics.CanStart(source, index);
            if (permitted)
            {
                cost = index switch
                {
                    15 => (short)(24 - (sbyte)records.CharacterOf(target)[27]) << 1,
                    20 or 21 => CombatStats.HighestLevel(World.Objects, target) switch { < 6 => 3, < 11 => 8, < 16 => 13, _ => 18 },
                    _ => table.PsionicRecordByte(index, 1),
                };
                cost = (short)cost;
                if (cost < 0)
                {
                    cost = 0;
                }
                var combat = records.CombatantOf(source);
                if (CombatRecords.Word(combat, CombatRecords.PsionicPoints) < cost)
                {
                    if (source < PartyRoster.Size)
                    {
                        present.Message(NotEnoughPoints);
                    }
                    return 0;
                }
                PsionicRoll = PsionicCheck(source, index, 0);
                if (PsionicRoll > 0)
                {
                    if (table.PsionicRecordByte(index, 2) != FirstCostlessMark && source < PartyRoster.Size)
                    {
                        World.CombatState.PowerFlags[source * FlagsPerMember + index] |= PreparedBit;
                    }
                }
                else
                {
                    if (PsionicRoll == -1)
                    {
                        present.Message(CheckFumbled);
                    }
                    else if (source < PartyRoster.Size)
                    {
                        present.Message(CheckFailed);
                    }
                    var half = table.PsionicRecordByte(index, 1) / 2;
                    CombatRecords.SetWord(combat, CombatRecords.PsionicPoints, CombatRecords.Word(combat, CombatRecords.PsionicPoints) - half);
                }
            }
        }
        if (PsionicRoll <= 0)
        {
            return 0;
        }
        if (counter is null || counter.Value == 0)
        {
            var combat = records.CombatantOf(source);
            CombatRecords.SetWord(combat, CombatRecords.PsionicPoints, CombatRecords.Word(combat, CombatRecords.PsionicPoints) - cost);
        }
        var level = (byte)CombatStats.ClassLevel(World.Objects, source, PsionicDiscipline);
        return DirectCast(source, target, index + FirstPsionicDescriptor, level, x1, y1, x2, y2, counter ?? _dataSegmentCounter, display);
    }

    /// <summary>The psionic power check: 0 fails, -1 is blocked or fumbled, a positive roll succeeds.</summary>
    // orig: sub_6766D exe 0x5D59D (mechanical asm; source, power index, a bonus byte): 0 when the source does not know the power. While an effect of kind
    // 30 exists (428F:00CA finds its owner among all 192 records): its owner being the source blocks (-1); another owner makes a contest: a d20 above
    // the source's level value blocks, then a second d20 that is neither above (the owner's intelligence + the byte 3FB9:0100 / 8 + the owner's level
    // value - 1) nor below the first blocks. The check proper rolls a d20: 20 fails; the roll succeeds when it is not above the byte
    // (ability(source, record byte 0 & 7) + bonus + (record byte 0 >> 3, signed) + level value - 1), or is 1; it returns the roll
    // C: the sums wrap as bytes or words as the original's registers do; the calls whose results the original discards are not made
    public sbyte PsionicCheck(short source, short power, byte bonus)
    {
        var table = World.PowerTable!;
        if (!World.Psionics.Knows(source, power))
        {
            return 0;
        }
        var holder = FirstOwnerOfKind((byte)EffectKind.SynapticStatic);
        if (holder != ObjectStore.NoObject)
        {
            if (holder == source)
            {
                return -1;
            }
            var intelligence = CombatStats.AbilityScore(World.Objects, holder, 3);
            var shift = (sbyte)table.PsionicRecordByte(32, 0) >> 3;
            var high = (short)(intelligence + shift + PowerLevelValue(holder, 0x20) - 1);
            var own = PowerLevelValue(source, power);
            var first = (sbyte)RandomRange(1, 20);
            if (first > own)
            {
                return -1;
            }
            var second = (sbyte)RandomRange(1, 20);
            if (!(second > high) && !(second < first))
            {
                return -1;
            }
        }
        var first0 = table.PsionicRecordByte(power, 0);
        var ability = CombatStats.AbilityScore(World.Objects, source, first0 & 7);
        var threshold = (sbyte)(byte)((byte)(ability + bonus + ((sbyte)first0 >> 3)) + PowerLevelValue(source, power) - 1);
        var roll = (sbyte)RandomRange(1, 20);
        if (roll == 20)
        {
            return 0;
        }
        return threshold >= roll || roll == 1 ? roll : (sbyte)0;
    }

    // orig: sub_66AB7 exe 0x5C9E7 (SpellMemory.Level): 1 for a handle of 4 or more, else the high five bits of the power's ownership byte
    private byte PowerLevelValue(int handle, int power) => (byte)World.Spells.Level(handle, power);

    /// <summary>The owner of the first effect record of a kind, scanning all 192 records (0x270F when none).</summary>
    // orig: 428F:00CA, exe 0x76A43 (ovl_179 link 0x1963; not matched, read from the executable): for each of the 192 records, the kind byte (+6) equal
    // to the argument returns the owner word (+0); the unused records are scanned too
    private int FirstOwnerOfKind(int kind)
    {
        var table = World.Effects?.Table;
        if (table is null)
        {
            return ObjectStore.NoObject;
        }
        for (var index = 0; index < EffectTable.Capacity; index++)
        {
            if (table.Kind(index) == (byte)kind)
            {
                return table.Owner(index);
            }
        }
        return ObjectStore.NoObject;
    }

    /// <summary>A random number from <paramref name="low"/> to <paramref name="high"/>.</summary>
    // orig: sub_2D049 exe 0x22449 (read from the executable): low when low is not below high, else low + rand * (high - low + 1) / 0x8000 in 16 bits
    private int RandomRange(int low, int high) =>
        (short)low >= (short)high ? (short)low : (short)(low + (short)((long)World.Random.Next() * (short)(high - low + 1) / BorlandRandom.Range));
}
