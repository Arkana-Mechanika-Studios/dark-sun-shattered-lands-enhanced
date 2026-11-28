using System.Buffers.Binary;

namespace DarkSun.Core.World.Powers;

/// <summary>
/// A power descriptor: the 32 bytes the cast and the per-target engine read for a descriptor index (0..195). Fields whose role is
/// not settled keep a neutral name after their offset (none is left unnamed that the cast code reads).
/// </summary>
// orig: image 3CB4:0030 + 32 * descriptor; the engine reads it through
// segment 3CB4 with absolute offsets 0x30 + field (for example _sym_absolute16_0041 is +17, _sym_absolute16_0049 is +25)
// UNCERTAIN: the names follow POWER_ENGINE.md; each reader's signedness is recorded where it reads the field
/// <summary>The targeting kinds of a power (<see cref="PowerDescriptor.TargetKind"/>) the area geometry tells apart; the others (3, 4, 5, 8) are not named.</summary>
public enum PowerTargetKind : byte
{
    /// <summary>A point.</summary>
    Point = 1,

    /// <summary>Two points: the area is measured between them and centred between them.</summary>
    TwoPoints = 2,

    /// <summary>A point four pixels from the caster toward the first point.</summary>
    PointBesideCaster = 6,

    /// <summary>The caster: the area is centred on the caster's row, at the point's column.</summary>
    Caster = 7,
}

/// <summary>The shape of a power's area (bits 2 and 3 of its effect-visual row's byte 5).</summary>
public enum AreaShape
{
    /// <summary>A rotated rectangle from one point to another.</summary>
    Rectangle = 0,

    /// <summary>A ring around a point.</summary>
    Ring = 1,

    /// <summary>A sector of a ring between two angles.</summary>
    Sector = 2,
}

/// <summary>A read-only view of one 32-byte power descriptor record, with a named property for each field the power engine reads.</summary>
public readonly ref struct PowerDescriptor(ReadOnlySpan<byte> bytes)
{
    public const int Size = 32;

    /// <summary>Where the targeting kind is in the record.</summary>
    public const int TargetKindOffset = 12;

    private readonly ReadOnlySpan<byte> _bytes = bytes;

    /// <summary>The raw 32 bytes.</summary>
    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>Byte +0: the application count in bits 2..7 (the cast repeats while the counter is below (byte0 &gt;&gt; 2) - 1).</summary>
    public byte RepeatInfo => _bytes[0];

    /// <summary>Word +7 (signed): the duration multiplier of the power (-9999 for unlimited); the core also tests it against -1 before removing the condition kind.</summary>
    public short DurationScale => Word(7);

    /// <summary>Byte +12: the targeting kind (1 and 6 a point, 2 and 8 two points, 3, 4 and 5 a creature, 7 the caster).</summary>
    public byte TargetKind => _bytes[TargetKindOffset];

    /// <summary>Word +13 (signed): the animation shown at the caster when the power is launched, -1 for none.</summary>
    public short LaunchAnimation => Word(13);

    /// <summary>Byte +15: the sound of the launch animation.</summary>
    public byte LaunchSound => _bytes[15];

    /// <summary>Byte +16: the projectile selector.</summary>
    public byte Projectile => _bytes[16];

    /// <summary>Byte +19: the sound of the projectile.</summary>
    public byte ProjectileSound => _bytes[19];

    /// <summary>Word +17: flags (0x0200 rejects modes 0 and 1, 0x4000 the attack-trigger path, 0x8000 a save cancels the damage).</summary>
    public ushort Flags => (ushort)Word(17);

    /// <summary>Word +20 (signed): the impact animation, -1 for the effect-visual table's.</summary>
    public short Impact => Word(20);

    /// <summary>Byte +22: the sound.</summary>
    public byte Sound => _bytes[22];

    /// <summary>Signed byte +23: the effect-visual selector (a row of the 18-byte table at 3C81), -1 for none.</summary>
    public sbyte EffectVisual => (sbyte)_bytes[23];

    /// <summary>Signed byte +25: the condition (effect kind) the power gives on a failed save; 0 for none.</summary>
    public sbyte Condition => (sbyte)_bytes[25];

    /// <summary>Word +26: the damage mask.</summary>
    public ushort DamageMask => (ushort)Word(26);

    /// <summary>Byte +31: the save: bit 0 enables it, bits 1..4 a signed modifier, bits 5..7 the category (6 skips).</summary>
    public byte SaveFlags => _bytes[31];

    /// <summary>A word at an offset of the descriptor (little endian, signed).</summary>
    public short Word(int offset) => BinaryPrimitives.ReadInt16LittleEndian(_bytes[offset..]);
}
