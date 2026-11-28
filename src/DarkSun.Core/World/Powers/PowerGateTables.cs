namespace DarkSun.Core.World.Powers;

/// <summary>
/// The fixed tables of the power engine's gates, read out of the player's own DSUN.EXE (the image's initialised data; nothing is embedded
/// here): the effect-visual rows (3C81:0000, 18 bytes each), the psychic resistance tables (3E45:00A8, 3E45:00D2) and the psionic special
/// records (3FB9:0000, 8 bytes each). Each slice is the image bytes from the table's start, so a read past a table reads what follows it as
/// the original does; a read past the slice reads 0.
/// </summary>
// orig: 3C81:0000 = exe file offset 269328, 3E45:0000 = 276560, 3FB9:0000 = 282512 (the unpublished C reconstruction's symbol tables _mechanic_item_023387 / f8d3c9 / specials)
public sealed class PowerGateTables
{
    private const int VisualAt = 269328;
    private const int VisualLength = 0x1000;
    private const int PsychicAt = 276560;
    private const int PsychicLength = 0x400;
    private const int SpecialsAt = 282512;
    private const int SpecialsLength = 0x200;
    private const int RowSize = 18;
    private const int ClassTable = 0xA8;
    private const int RecordTable = 0xD2;
    private const int RecordSize = 12;

    private readonly byte[] _visual;
    private readonly byte[] _psychic;
    private readonly byte[] _specials;

    /// <summary>Tables from slices already read: the image from 3C81:0000, from 3E45:0000 and from 3FB9:0000.</summary>
    public PowerGateTables(byte[] visual, byte[] psychic, byte[] specials) =>
        (_visual, _psychic, _specials) = (visual, psychic, specials);

    /// <summary>Reads the tables out of an executable image (the whole DSUN.EXE).</summary>
    public static PowerGateTables FromExecutable(byte[] exe)
    {
        byte[] Slice(int at, int length) => at < exe.Length ? exe.AsSpan(at, Math.Min(length, exe.Length - at)).ToArray()
            : throw new InvalidDataException("The executable is too short for the power gate tables.");
        return new PowerGateTables(Slice(VisualAt, VisualLength), Slice(PsychicAt, PsychicLength), Slice(SpecialsAt, SpecialsLength));
    }

    /// <summary>A byte of an effect-visual row: 3C81:0000 + 18 * row + offset (row is the descriptor's signed byte +23; 0 past the slice).</summary>
    // orig: the 18-byte rows read by sub_825AF (+2), the impact word of sub_81009 (+3) and sub_8C76F (bits 2..3 of +2)
    public byte VisualByte(int row, int offset) => At(_visual, RowSize * row + offset);

    /// <summary>Byte +2 of an effect-visual row (the row is the descriptor's byte +23, a signed byte). Byte +2 is read by sub_825AF, +3 is the impact word, +5 bits 2..3 the reach doubling of sub_8C76F (`mechanic_item_348b07` is 3C81:0005).</summary>
    // orig: 3C81:0000 + 18 * row + 2
    public byte VisualType(int row) => At(_visual, RowSize * row + 2);

    /// <summary>The psychic resistance record a creature type selects (3E45:00A8 + type).</summary>
    // orig: _mechanic_item_f8d3c9
    public byte ResistanceRecord(int type) => At(_psychic, ClassTable + type);

    /// <summary>A mask word of a resistance record (3E45:00D2 + 12 * record + 2 * slot).</summary>
    // orig: _mechanic_item_c9b348
    public ushort ResistanceMask(int record, int slot) =>
        (ushort)(At(_psychic, RecordTable + RecordSize * record + 2 * slot) | At(_psychic, RecordTable + RecordSize * record + 2 * slot + 1) << 8);

    /// <summary>A percentage byte of a resistance record (3E45:00DA + 12 * record + slot).</summary>
    // orig: _mechanic_item_0438ef
    public byte ResistanceValue(int record, int slot) => At(_psychic, RecordTable + 8 + RecordSize * record + slot);

    /// <summary>The kind byte of a psionic special (3FB9:0005 + 8 * special; 0xFE marks the defences).</summary>
    public byte SpecialKind(int special) => At(_specials, 8 * special + 5);

    /// <summary>The point cost of a psionic special (3FB9:0001 + 8 * special).</summary>
    public byte SpecialCost(int special) => At(_specials, 8 * special + 1);

    /// <summary>The effect-visual slice (3C81:0000 onward), for a test double of the power table's reach rule.</summary>
    public byte[] VisualSlice() => _visual;

    private static byte At(byte[] table, int at) => (uint)at < (uint)table.Length ? table[at] : (byte)0;
}
