namespace DarkSun.Core.World.Combat;

/// <summary>
/// The fixed tables of the combat AI's power code: the weights it draws powers by, the character specials and their costs, the
/// item-class order of the support powers and the innate power ids. They are part of the player's executable image, so nothing
/// is embedded here: <see cref="FromExecutable"/> reads them out of the player's own DSUN.EXE at the file offsets below, and
/// a world without them (<see cref="Empty"/>) reads every table as zeros.
/// </summary>
// orig: 37E5:0000 (exe 0x3D250, 174 bytes), 37F0:001C (exe 0x3D31C, 9 x 10 bytes), 3B67:0000 (exe 0x40BF0, 14 bytes), 3FB9:0000
// (exe 0x44090, 1378 bytes: specials at +1 in records of 8, power records at +0x19C in records of 7), DS:05D0 and DS:05DB (exe 0x48CB0
// and 0x48CBB, 11 bytes each); the file offsets are the unpublished C reconstruction's symbol tables. Read only: the AI never writes them.
// UNCERTAIN: the tables are initialised data of the image; no code was found that rewrites them at run time (the only readers
// found are sub_64787, sub_647BF, sub_64AB3, sub_64EB4, sub_64C4F, sub_6518B and sub_675AA). The power book (AiPowerBook) also reads, from the same
// 3FB9 block, the creature spell lists (+0x110, 10 lists of 7 words) and the kinds byte of the power records (+0x19D), and from the data segment the
// slot rows DS:0664 and the row words DS:0678 (exe 0x48D44 and 0x48D58; the segment starts at exe 0x486E0)
public sealed class AiTables
{
    private const int WeightsAt = 250448;
    private const int WeightsLength = 174;
    private const int SpecialsAt = 250652;
    private const int SpecialsLength = 90;
    private const int ClassesAt = 264816;
    private const int ClassesLength = 14;
    private const int PowerBlockAt = 282512;
    private const int PowerBlockLength = 1378;
    private const int InnateIdsAt = 298800;
    private const int InnatePowersAt = 298811;
    private const int InnateLength = 11;
    private const int SpecialRecord = 8;
    private const int PowerRecordsAt = 0x19C;
    private const int PowerRecord = 7;
    private const int SpecialChoices = 10;
    private const int SpellListsAt = 0x110;
    private const int SpellListRecord = 14;
    private const int DataSegmentAt = 298800 - 0x5D0;
    private const int SlotRowsAt = DataSegmentAt + 0x664;
    private const int SlotRowsBefore = 128;
    private const int SlotRowsLength = 256;
    private const int SlotLimitsAt = DataSegmentAt + 0x678;
    private const int SlotLimitsLength = 32;

    private readonly byte[] _weights;
    private readonly byte[] _specials;
    private readonly byte[] _classes;
    private readonly byte[] _powerBlock;
    private readonly byte[] _innateIds;
    private readonly byte[] _innatePowers;
    private readonly byte[] _slotRows;
    private readonly byte[] _slotLimits;

    private AiTables(byte[] weights, byte[] specials, byte[] classes, byte[] powerBlock, byte[] innateIds, byte[] innatePowers,
        byte[] slotRows, byte[] slotLimits) =>
        (_weights, _specials, _classes, _powerBlock, _innateIds, _innatePowers, _slotRows, _slotLimits) =
            (weights, specials, classes, powerBlock, innateIds, innatePowers, slotRows, slotLimits);

    /// <summary>Every table zero: no power has a weight, no special exists, no innate power is known.</summary>
    public static AiTables Empty { get; } = new(new byte[WeightsLength], new byte[SpecialsLength], new byte[ClassesLength],
        new byte[PowerBlockLength], new byte[InnateLength], new byte[InnateLength], new byte[SlotRowsLength], new byte[SlotLimitsLength]);

    /// <summary>Reads the tables out of an executable image (the whole DSUN.EXE).</summary>
    public static AiTables FromExecutable(byte[] exe)
    {
        byte[] Slice(int at, int length) => at + length <= exe.Length ? exe.AsSpan(at, length).ToArray()
            : throw new InvalidDataException("The executable is too short for the AI tables.");
        return new AiTables(Slice(WeightsAt, WeightsLength), Slice(SpecialsAt, SpecialsLength), Slice(ClassesAt, ClassesLength),
            Slice(PowerBlockAt, PowerBlockLength), Slice(InnateIdsAt, InnateLength), Slice(InnatePowersAt, InnateLength),
            Slice(SlotRowsAt - SlotRowsBefore, SlotRowsLength), Slice(SlotLimitsAt, SlotLimitsLength));
    }

    /// <summary>The signed weight of a power (the byte at 37E5:power); 0 outside the table.</summary>
    public int Weight(int power) => (uint)power < _weights.Length ? (sbyte)_weights[power] : 0;

    /// <summary>The item class a support power category stands for (the byte at 3B67:category).</summary>
    public int ItemClass(int category) => (uint)category < _classes.Length ? _classes[category] : 0;

    /// <summary>The cost of a special (the first byte of its record in 3FB9, records of 8 from +1).</summary>
    // orig: sub_675AA exe 0x5D4DA (mapped by the gap audit: this reproduces it)
    public int SpecialCost(int special) => Read(_powerBlock, 1 + SpecialRecord * special);

    /// <summary>The power a special draws for a roll of 0..9 (37F0:001C, ten choices per special).</summary>
    public int SpecialPower(int special, int roll) => Read(_specials, special * SpecialChoices + roll);

    /// <summary>The group byte of a power's record (3FB9:019C, records of 7): the counter the party's use of it is kept in.</summary>
    // orig: sub_6856E exe 0x5E57E (mapped by the gap audit: this reproduces it)
    public int PowerGroup(int power) => Read(_powerBlock, PowerRecordsAt + PowerRecord * power);

    /// <summary>The psionic points a prepared power costs each round (3FB9:0002 + 8 * power).</summary>
    // orig: sub_66B9C exe 0x5CACC and sub_66E47 exe 0x5CD77
    // orig: sub_675BF exe 0x5D4EF (mapped by the gap audit: this reproduces it)
    public int UpkeepCost(int power) => Read(_powerBlock, 2 + 8 * power);

    /// <summary>The kinds byte of a power's record (3FB9:019D, records of 7): the bits the usable-power list filters by.</summary>
    public int PowerKinds(int power) => Read(_powerBlock, PowerRecordsAt + PowerRecord * power + 1);

    /// <summary>The power in a slot of a creature spell list (3FB9:0110, 10 lists of 7 words); int.MinValue outside the image block.</summary>
    // orig: the words sub_679D9 and sub_67CAB read at 4152ef (3FB9:0110) + 14 * list + 2 * slot; the list is a signed byte, so a list below zero
    // reads the bytes before the table
    public int SpellListPower(int list, int slot)
    {
        var at = SpellListsAt + SpellListRecord * list + 2 * slot;
        return at >= 0 && at + 1 < _powerBlock.Length ? (short)(_powerBlock[at] | _powerBlock[at + 1] << 8) : int.MinValue;
    }

    /// <summary>The packed slot-table rows of a class (DS:0664 + class, a signed byte): two nibbles, each a row of <see cref="SlotLimit"/>.</summary>
    // orig: sub_684B2 exe 0x5E4C2 reads the byte at DS:0664 + class
    public int SlotRows(int classId) => (uint)(classId + SlotRowsBefore) < (uint)_slotRows.Length ? (sbyte)_slotRows[classId + SlotRowsBefore] : 0;

    /// <summary>A row of the slot table (DS:0678 + 2 * row): the parity in bit 0, the offset in bits 4..7 and the limit in bits 8..11.</summary>
    public int SlotLimit(int row) => (uint)(row * 2 + 1) < (uint)_slotLimits.Length ? _slotLimits[row * 2] | _slotLimits[row * 2 + 1] << 8 : 0;

    /// <summary>The class mask the startup routine stores at 3800:0118 + 4 * class (classes 0..19; zero elsewhere).</summary>
    // orig: sub_68583 exe 0x5E593, see ExecutablePowerTable.StartupClassMasks
    public static uint ClassMask(int classId) => (uint)classId < ExecutablePowerTable.StartupClassMasks.Length ? ExecutablePowerTable.StartupClassMasks[classId] : 0;

    /// <summary>The innate power ids tried in order and the power each stands for.</summary>
    public int InnateId(int index) => Read(_innateIds, index);

    public int InnatePower(int index) => Read(_innatePowers, index);

    public const int InnateCount = InnateLength;

    // C: out of range reads give 0 (the original reads whatever follows the table)
    private static int Read(byte[] table, int at) => (uint)at < table.Length ? table[at] : 0;
}
