namespace DarkSun.Core.World;

/// <summary>The lists of psionic powers a member can start now, and those of them that cure a condition of a mask.</summary>
/// <param name="world">the world whose members, power flags and power records the lists read</param>
// orig: overlay 159 sub_66980 exe 0x5C8B0 (mechanical asm, checked against the disassembly) and overlay 179 sub_7F7A5 exe 0x77055 (mechanical asm); tests: PsionicListsTests
// DUPLICATE: SpellScreenRules.ListPowers (sub_90F6F) is the same scan with the test PsionicPermission.Knows in place of CanStart; it is another contributor's, so the scan is written out here
public sealed class PsionicLists(GameWorld world)
{
    /// <summary>The most powers a list of one level holds, and the most the list of every level holds.</summary>
    public const int LevelLimit = 0x0E;
    public const int FullLimit = 0x2A;

    /// <summary>The group byte that asks for every level.</summary>
    public const int AnyLevel = 0xFF;

    /// <summary>How many psionic powers there are.</summary>
    public const int Powers = 0x22;

    // the group byte of a power's record (3FB9:0003 + 8 * power): bits 0..5 the level, bit 6 and bit 7 the kind
    private const int GroupByte = 3;
    private const int LevelMask = 0x3F;
    private const int SecondKind = 0x40;
    private const int ThirdKind = 0x80;

    // a psionic power's number among the powers: the spells come first
    private const int FirstPower = 0x8A;

    private readonly GameWorld _world = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>
    /// Lists the psionic powers the owner can start now: the powers 0 to 0x21 that <see cref="Combat.PsionicPermission.CanStart"/> allows, of the level asked for (any level for
    /// <see cref="AnyLevel"/>) and of a kind the mask asks for. The powers go into <paramref name="output"/> when there is one; with none they are only counted.
    /// </summary>
    /// <param name="owner">the owner's handle</param>
    /// <param name="level">the level the power's group byte holds in its low six bits, or <see cref="AnyLevel"/></param>
    /// <param name="kinds">the kinds wanted: 4 the powers whose group byte has bit 6, 2 those without it, 1 those with bit 7 (bit 7 adds 1 to either)</param>
    /// <param name="output">where the powers go (at least the limit: 0x2A, or 0x0E for one level), or an empty span to count them</param>
    /// <param name="hasOutput">whether the output is a buffer (the original's pointer is not null)</param>
    /// <returns>how many powers were found, or the limit when a buffer is full; a byte</returns>
    // orig: sub_66980 exe 0x5C8B0 (owner, level byte, kinds byte, out far): the limit is 0x2A for the level 0xFF and 0x0E for any other; for the powers 0 to 0x21: sub_66AE0
    // (PsionicPermission.CanStart, owner, power) must allow it, a level other than 0xFF must equal the group byte (3FB9:0003 + 8 * power) and 0x3F, and the kind (4 for bit 6,
    // else 2, or'd with 1 for bit 7) must meet the mask; with a buffer a count that has reached the limit returns the limit at once, else the power is stored and the count rises
    // C: the level and the kinds are the low bytes of the caller's words; the count is a word, the answer its low byte
    public int Startable(int owner, int level, int kinds, Span<short> output, bool hasOutput = true)
    {
        var limit = (byte)level == AnyLevel ? FullLimit : LevelLimit;
        var count = 0;
        for (var power = 0; power < Powers; power++)
        {
            if (!_world.Psionics.CanStart(owner, power))
            {
                continue;
            }
            var group = _world.PowerTable?.PsionicRecordByte(power, GroupByte) ?? 0;
            if ((byte)level != AnyLevel && (group & LevelMask) != (byte)level)
            {
                continue;
            }
            var kind = ((group & SecondKind) != 0 ? 4 : 2) | ((group & ThirdKind) != 0 ? 1 : 0);
            if (((byte)kinds & kind) == 0)
            {
                continue;
            }
            if (hasOutput)
            {
                if (limit <= count)
                {
                    return limit;
                }
                output[count] = (short)power;
            }
            count++;
        }
        return (byte)count;
    }

    /// <summary>The psionic powers the owner can start now that cure a condition of the mask: each power of <see cref="Startable"/> kept when <see cref="PowerLists.Cures"/> says so.</summary>
    /// <param name="owner">the owner's handle</param>
    /// <param name="level">the level wanted, or <see cref="AnyLevel"/></param>
    /// <param name="kinds">the kinds wanted</param>
    /// <param name="output">where the kept powers go: at least 0x22 entries</param>
    /// <param name="conditions">the ten-byte condition bitmap</param>
    /// <returns>how many powers were kept</returns>
    // orig: sub_7F7A5 exe 0x77055 (matched, ovl_179/sub_7f618_run.c; owner, level byte, kinds byte, out far, mask near): sub_66980 into a local buffer of 34 words, its answer taken as a
    // char; then each power for which sub_7F618 (PowerLists.Cures, power + 0x8A, mask) answers nonzero is copied to the output, and the count of those is the answer (a char)
    // C: the power is the entry plus 0x8A, the number of the first psionic power among the powers
    // DIVERGENCE: nothing calls this routine in the executable; the replaced.csv row that called sub_66980 unreachable is withdrawn because both are ported
    public int CuringPowers(int owner, int level, int kinds, Span<short> output, ReadOnlySpan<byte> conditions)
    {
        Span<short> found = stackalloc short[Powers];
        var count = (sbyte)Startable(owner, level, kinds, found);
        var kept = 0;
        for (var index = 0; index < count; index++)
        {
            if (_world.PowerLists.Cures(found[index] + FirstPower, conditions))
            {
                output[kept++] = found[index];
            }
        }
        return (sbyte)kept;
    }
}
