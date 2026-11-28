namespace DarkSun.Core.Frontend;

/// <summary>
/// The executable's data segments the individual-creation screens and the character rules read: the creation tables of 38D4 (race and
/// class combinations, hit dice, racial modifiers, minimum scores, the scratch character and combat records' initial image), 38F0 (the
/// classes each race may take, the combination masks, the experience thresholds) and 40B1 (the class groups' levels and hit points, the
/// saving-throw rows). Addressed as the original does, segment:offset.
/// </summary>
// orig: the data segments 38D4 (exe 0x3E140), 38F0 and 40B1 of the player's DSUN.EXE; a segment paragraph S is at exe S * 16 + 0x5400 (as DS 4356 is
// at 297312); the unpublished C reconstruction's symbol tables gives the labels (mechanic_item_xxxx) and sizes; the scratch records are 38D4:0048 and 38D4:008F
public sealed class CreationTables
{
    /// <summary>The creation tables' segment.</summary>
    public const int Creation = 0x38D4;

    /// <summary>The class and race tables' segment.</summary>
    public const int Races = 0x38F0;

    /// <summary>The class-group tables' segment.</summary>
    public const int Groups = 0x40B1;

    private const int SegmentBase = 0x5400;

    private readonly byte[] _exe;

    private CreationTables(byte[] exe)
    {
        _exe = exe;
    }

    /// <summary>Reads the tables from the player's DSUN.EXE.</summary>
    public static CreationTables FromExecutable(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        return new CreationTables(exe);
    }

    /// <summary>The byte at segment:offset (unsigned).</summary>
    public byte Byte(int segment, int offset) => _exe[Address(segment, offset)];

    /// <summary>The signed byte at segment:offset.</summary>
    public sbyte SByte(int segment, int offset) => (sbyte)_exe[Address(segment, offset)];

    /// <summary>The word at segment:offset (unsigned).</summary>
    public ushort Word(int segment, int offset) => (ushort)(_exe[Address(segment, offset)] | _exe[Address(segment, offset) + 1] << 8);

    /// <summary>The bytes at segment:offset.</summary>
    public ReadOnlySpan<byte> Bytes(int segment, int offset, int count) => _exe.AsSpan(Address(segment, offset), count);

    private static int Address(int segment, int offset) => segment * 16 + SegmentBase + (offset & 0xFFFF);
}
