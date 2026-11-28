namespace DarkSun.Core.World;

/// <summary>
/// The lists of powers that depend on the conditions of a target: which powers take a condition away that the target has (the cure powers of a
/// healer's list), and the filter that keeps those in a member's list of castable spells.
/// </summary>
// orig: overlay 179: sub_7F618 exe 0x76EC8 (matched C whose first lines are a placeholder; checked against the disassembly), sub_7F730 exe 0x76FE0 (matched C);
// the power's condition is byte +25 of its descriptor (image 3CB4:0030 + 32 * power + 25); tests: PowerListsTests
public sealed class PowerLists(GameWorld world)
{
    private const int Cure26 = 26;
    private const int Cure98 = 98;
    private const int Cure105 = 105;
    private const int CureAllBits = 74;

    /// <summary>
    /// Whether a power takes away a condition the mask holds. A power whose condition (descriptor byte +25) is negative removes the effect kind of its
    /// negation (ActorEffects.ApplyChecked), so it counts when that kind's bit is in the mask; powers 26 and 98 count when any condition bit is set
    /// other than nine they do not cure, and power 105 when byte 4 has bit 2 or byte 5 has bit 7.
    /// </summary>
    /// <param name="power">the power (a descriptor index), -1 for none</param>
    /// <param name="conditions">the ten-byte condition bitmap of the target (ActorConditions.Bytes)</param>
    // orig: sub_7F618 exe 0x76EC8 (power, near mask): the descriptor byte is read as a signed byte, 0 for power -1; when it is below 0 the mask byte
    // (-byte) / 8 is tested with the bit (-byte) & 7 (a hit returns 1); then power 26 and 98 copy the mask (10 bytes), clear bit 4 of byte 0, bit 5 of byte 1,
    // bit 3 of byte 2, bit 6 of byte 3, bits 0 and 3 of byte 4 and bits 1, 2 and 3 of byte 6, and return 1 if any of the first 74 bits is left; power 105
    // tests (byte 4 & 4) || (byte 5 & 0x80); anything else returns 0
    // C: the mask byte index is the signed quotient of the 16-bit negation by 8 and the bit is taken from the low byte of the negation
    // DIVERGENCE: a condition below -79 names a mask byte past the ten (up to byte 16); the original reads what follows the mask, here the bit is clear
    public bool Cures(int power, ReadOnlySpan<byte> conditions)
    {
        var condition = power == -1 ? 0 : world.Powers.Descriptor(power).Condition;
        if (condition < 0)
        {
            var at = -condition / 8;
            if (at < conditions.Length && (conditions[at] & (1 << (-condition & 7))) != 0)
            {
                return true;
            }
        }
        switch (power)
        {
            case Cure26:
            case Cure98:
                Span<byte> copy = stackalloc byte[ActorConditions.Size];
                conditions[..ActorConditions.Size].CopyTo(copy);
                copy[0] &= 0xEF;
                copy[1] &= 0xDF;
                copy[2] &= 0xF7;
                copy[3] &= 0xBF;
                copy[4] &= 0xFE;
                copy[4] &= 0xF7;
                copy[6] &= 0xFD;
                copy[6] &= 0xFB;
                copy[6] &= 0xF7;
                for (var bit = 0; bit < CureAllBits; bit++)
                {
                    if ((copy[bit / 8] & (1 << (bit & 7))) != 0)
                    {
                        return true;
                    }
                }
                return false;
            case Cure105:
                return ActorConditions.Test(conditions, EffectKind.Paralyzed) || ActorConditions.Test(conditions, EffectKind.Slowed);
            default:
                return false;
        }
    }

    /// <summary>
    /// The spells a member may use now whose powers cure a condition of the mask: the member's castable list (<see cref="SpellLists.Casting"/>), each
    /// kept when <see cref="Cures"/> says so.
    /// </summary>
    /// <param name="owner">the member's handle</param>
    /// <param name="output">where the kept spells go: at least 138 entries</param>
    /// <param name="kinds">the kinds mask the list is filtered by</param>
    /// <param name="group">the spell group (spell level), 0xFF for any</param>
    /// <param name="conditions">the ten-byte condition bitmap</param>
    /// <returns>how many spells were kept</returns>
    // orig: sub_7F730 exe 0x76FE0 (owner, out, kinds, group, mask): sub_67F02 (SpellLists.Casting) into a local 138-word buffer, then each spell for which
    // sub_7F618 answers nonzero is copied to the output; the count of those is the result (a byte)
    // C: the result is a char (a signed byte)
    public int CuringSpells(int owner, Span<short> output, int kinds, int group, ReadOnlySpan<byte> conditions)
    {
        Span<short> candidates = stackalloc short[SpellLists.SpellCount];
        var found = world.SpellLists.Casting(owner, candidates, kinds, group);
        var kept = 0;
        for (var index = 0; index < found; index++)
        {
            if (Cures(candidates[index], conditions))
            {
                output[kept++] = candidates[index];
            }
        }
        return (sbyte)kept;
    }
}
