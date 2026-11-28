using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The power descriptor table, read out of the player's own DSUN.EXE (it is initialised data of the image; nothing is embedded here). A descriptor
/// is 32 bytes at image 3CB4:0030 + 32 * power.
/// </summary>
// orig: image 3CB4:0000 is exe file offset 270144 (0x41F40) (the unpublished C reconstruction's symbol tables _typed_address_3CB4_0000); the records are read by sub_8C6F3, sub_8C76F, sub_8C484, sub_8CA43
// and sub_8BCF1 (descriptor pointer). The spell caster level sub_6824C (exe 0x5E25C) reads the school masks 3FB9:019D + 7 * power (exe 0x4528D) and the
// class masks 3800:0118 + 4 * class (exe 0x3D518) of the same image. The condition table of the reach (the 18-byte rows sub_8C76F reads) is not
// ported: DoublesReach always throws
public sealed class ExecutablePowerTable : IPowerTable
{
    private const int TableAt = 270144 + 0x30;
    private const int RecordSize = 32;
    private const int Powers = 196;
    private const int FirstPsionic = 0x8A;

    private const int SchoolMasksAt = 282512 + 0x19D;
    private const int SchoolStride = 7;
    private const int ClassMasksAt = 251160;
    private const int ClassMaskSpan = 128;

    private const int HeaderAt = 270144;
    private const int HeaderSize = 0x30;
    private const int PsionicAt = 282512;
    private const int PsionicSize = 1378;

    private readonly byte[] _records;
    private byte[] _header = new byte[HeaderSize];
    private byte[] _psionic = new byte[PsionicSize];
    private readonly byte[] _schoolMasks;
    private readonly byte[] _classMasks;

    private ExecutablePowerTable(byte[] records, byte[]? schoolMasks = null, byte[]? classMasks = null)
    {
        _records = records;
        _schoolMasks = schoolMasks ?? new byte[Powers * SchoolStride];
        _classMasks = classMasks ?? new byte[2 * ClassMaskSpan * 4];
    }

    /// <summary>The objects the caster level reads the character records of; set by whoever loads the table.</summary>
    public ObjectStore? Objects { get; set; }

    /// <summary>The offset of a power's descriptor inside image segment 3CB4.</summary>
    public static int DescriptorOffset(int power) => 0x30 + power * RecordSize;

    /// <summary>A table of descriptors already read (196 records of 32 bytes), for tests.</summary>
    /// <param name="schoolMasks">the 7-byte school records of 3FB9:019D (the first dword is the mask), for the caster level</param>
    /// <param name="classMasks">the class masks of 3800:0118 for classes -128..127 (4 bytes each, class -128 first)</param>
    public static ExecutablePowerTable FromRecords(byte[] records, byte[]? schoolMasks = null, byte[]? classMasks = null) =>
        records.Length == Powers * RecordSize ? new([.. records], schoolMasks is null ? null : [.. schoolMasks], classMasks is null ? null : [.. classMasks])
            : throw new ArgumentException($"The table is {Powers} records of {RecordSize} bytes.", nameof(records));

    /// <summary>The class masks the startup routine writes (3800:0118 + 4 * class, classes 0..19): the image holds zeros there.</summary>
    // orig: sub_68583 exe 0x5E593 (matched, overlay 160): twenty immediate stores into the array at 3800:0118, which nothing else initialises;
    // bit 0 marks the priest classes, bit 1 the wizard classes (sub_6809C tests the low byte against 3), the higher bits the schools of sub_6824C
    internal static readonly uint[] StartupClassMasks =
    [
        0, 6, 0xA, 0x12, 0x22, 0x42, 0x82, 0x102, 0x202, 0x400, 0x800, 0x1001, 0x2000, 0x4002, 0x8002, 0x10002, 0x20002, 0x40000, 0x80001, 0x100002,
    ];

    /// <summary>Reads the descriptors out of an executable image (the whole DSUN.EXE).</summary>
    public static ExecutablePowerTable FromExecutable(byte[] exe)
    {
        if (TableAt + Powers * RecordSize > exe.Length || PsionicAt + PsionicSize > exe.Length || SchoolMasksAt + Powers * SchoolStride > exe.Length)
        {
            throw new InvalidDataException("The executable is too short for the power table.");
        }
        var classMasks = exe.AsSpan(ClassMasksAt - ClassMaskSpan * 4, 2 * ClassMaskSpan * 4).ToArray();
        for (var classId = 0; classId < StartupClassMasks.Length; classId++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(classMasks.AsSpan((classId + ClassMaskSpan) * 4), StartupClassMasks[classId]);
        }
        return new ExecutablePowerTable(exe.AsSpan(TableAt, Powers * RecordSize).ToArray(), exe.AsSpan(SchoolMasksAt, Powers * SchoolStride).ToArray(), classMasks)
            .WithBlocks(exe.AsSpan(HeaderAt, HeaderSize).ToArray(), exe.AsSpan(PsionicAt, PsionicSize).ToArray());
    }

    /// <summary>The class mask of a class id (a signed byte): the low byte is what the slot count tests.</summary>
    // orig: 3800:0118 + 4 * class
    public uint ClassMask(int classId) => (uint)(classId + ClassMaskSpan) < 2 * ClassMaskSpan ? BinaryPrimitives.ReadUInt32LittleEndian(_classMasks.AsSpan((classId + ClassMaskSpan) * 4)) : 0;

    /// <summary>The school mask of a power: the first dword of its 7-byte record at 3FB9:019D + 7 * power (0 outside the table).</summary>
    // orig: 3FB9:019D + 7 * power, read by sub_89636 exe 0x81B16 and sub_6824C exe 0x5E25C
    public uint SchoolMask(int power) => (uint)power < Powers ? BinaryPrimitives.ReadUInt32LittleEndian(_schoolMasks.AsSpan(power * SchoolStride)) : 0;

    /// <inheritdoc />
    public ReadOnlySpan<byte> Record(int power) =>
        (uint)power < Powers ? _records.AsSpan(power * RecordSize, RecordSize) : throw new ScriptUnsupportedException($"Power {power} is outside the descriptor table.");

    /// <inheritdoc />
    // orig: sub_6824C exe 0x5E25C (matched, overlay 160): the character of the caster's combat record; for each of its three class slots (a class byte of 0 is
    // skipped, and for a human (race 1) so is a later slot whose level is not below the first slot's) the class's mask (3800:0118 + 4 * class, the class a
    // signed byte) ANDed with the power's school mask (3FB9:019D + 7 * power) must have a bit in 0x1FFFFC; the level is the highest such slot's (signed)
    public int Level(int caster, int power)
    {
        var objects = Objects ?? throw new ScriptUnsupportedException("The caster level needs the object store (ExecutablePowerTable.Objects).");
        var character = new CombatRecords(objects).CharacterOf(caster);
        var school = BinaryPrimitives.ReadUInt32LittleEndian(_schoolMasks.AsSpan(power * SchoolStride));
        var best = 0;
        for (var slot = 0; slot < 3; slot++)
        {
            var classId = (sbyte)character[CombatRecords.ClassIds + slot];
            if (classId == 0 || (slot != 0 && character[CombatRecords.Race] == 1 && (sbyte)character[CombatRecords.ClassLevels + slot] >= (sbyte)character[CombatRecords.ClassLevels]))
            {
                continue;
            }
            var at = (classId + ClassMaskSpan) * 4;
            var mask = BinaryPrimitives.ReadUInt32LittleEndian(_classMasks.AsSpan(at));
            if ((school & mask & 0x1FFFFC) != 0)
            {
                best = Math.Max(best, (sbyte)character[CombatRecords.ClassLevels + slot]);
            }
        }
        return best;
    }

    /// <summary>Supplies the 48-byte header before the descriptors (3CB4:0000) and the psionic block (3FB9:0000), for tests (the arrays are kept, not copied).</summary>
    public ExecutablePowerTable WithBlocks(byte[]? header, byte[]? psionic)
    {
        _header = header ?? _header;
        _psionic = psionic ?? _psionic;
        return this;
    }

    /// <inheritdoc />
    public int ProjectileImage(int selector) =>
        (uint)(selector * 3 + 1) < _header.Length ? BinaryPrimitives.ReadUInt16LittleEndian(_header.AsSpan(selector * 3)) : 0;

    /// <inheritdoc />
    public byte PsionicRecordByte(int power, int offset) => (uint)(power * 8 + offset) < _psionic.Length ? _psionic[power * 8 + offset] : (byte)0;

    /// <inheritdoc />
    public void Patch(int power, int offset, byte value) => _records[power * RecordSize + offset] = value;

    /// <inheritdoc />
    public bool DoublesReach(int condition) =>
        throw new ScriptUnsupportedException("The condition table of sub_8C76F is not located in the executable image.");
}
