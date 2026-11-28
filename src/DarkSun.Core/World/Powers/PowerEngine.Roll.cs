using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The damage roll (part "pcast").
public sealed partial class PowerEngine
{
    /// <summary>The damage roll of a descriptor at a level; <paramref name="auxiliary"/> is the roll's second output (the largest roll).</summary>
    /// <remarks>
    /// The descriptor's bytes +28..+30 hold the dice: A = byte 29 &gt;&gt; 3 base dice, B = byte 28 &gt;&gt; 5 dice per step, C = byte 28 and 31 flat
    /// per step, D = byte 30 and 15 sides, the divisor byte 29 and 7 and the signed level adjustment byte 30 &gt;&gt; 4. With the level clamped to
    /// 10 and q = max(1, (level + adjustment) / divisor): damage = C * q + (A + B * q) d D, auxiliary = C * q + (A + B * q) * D.
    /// </remarks>
    // orig: sub_7F4F2 exe 0x76DA2 (descriptor, level byte, near output pointer; mechanical asm), the dice sub_6E311 exe 0x648C1
    // C: a descriptor of -1 or without any of the four fields gives 0 and leaves the output untouched; a zero divisor is written back as 1 into the
    // descriptor table (the original patches its own table); all sums are 16-bit
    public ushort RollDamage(short descriptor, byte level, out ushort auxiliary)
    {
        auxiliary = 0;
        return RollDamageKeeping(descriptor, level, ref auxiliary);
    }

    /// <summary>
    /// The roll with the output kept when the original does not write it (the direct cast's local keeps its last value). This is the exact binding of the original
    /// entry (a pointer to a word, preserved on every early return, descriptor -1 included; answer 12 of the maintainers' notes (not published)): the differential command
    /// calls it with the word by reference, and <see cref="RollDamage"/> is the convenience wrapper that clears the word first.
    /// </summary>
    internal ushort RollDamageKeeping(short descriptor, byte level, ref ushort auxiliary)
    {
        if (descriptor == -1)
        {
            return 0;
        }
        var table = World.PowerTable ?? throw new Scripting.ScriptUnsupportedException("The power descriptor table is not loaded.");
        if (level > 10)
        {
            level = 10;
        }
        var record = table.Record(descriptor);
        byte b28 = record[28], b29 = record[29], b30 = record[30];
        if ((b28 >> 5 & 7) == 0 && (b28 & 0x1F) == 0 && (b29 >> 3 & 0x1F) == 0 && (b30 & 0xF) == 0)
        {
            return 0;
        }
        if ((b29 & 7) == 0)
        {
            b29 = (byte)((b29 & 0xF8) | 1);
            table.Patch(descriptor, 29, b29);
        }
        var adjustment = (sbyte)b30 >> 4;
        var quotient = (short)(level + adjustment) / (b29 & 7);
        if (quotient < 1)
        {
            quotient = 1;
        }
        var dice = (short)((b29 >> 3 & 0x1F) + (b28 >> 5 & 7) * quotient);
        var flat = (short)((b28 & 0x1F) * quotient);
        var sides = b30 & 0xF;
        auxiliary = (ushort)(short)(flat + (short)(dice * sides));
        // orig: sub_6E311(dice, sides): no draw for a count below 1
        return (ushort)(short)(flat + Dice.Roll(World.Random.Next, dice, sides));
    }
}
