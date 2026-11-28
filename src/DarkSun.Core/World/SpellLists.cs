using System.Buffers.Binary;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World;

/// <summary>
/// The lists of spells the spell screens show: the spells a member may learn, the spells a member may cast now, those a caster may use at all (the
/// permission of the conditions first), and the spell records' name pointers.
/// </summary>
// orig: overlay 160 (exe 0x5D9xx..): sub_67D61 exe 0x5DD71 (learnable), sub_67E78 exe 0x5DE88 (castable now), sub_67F02 exe 0x5DF12 (usable and castable),
// sub_68546 exe 0x5E556 (a spell's name pointer), all matched C; the spell records are 3FB9:019C + 7 * spell (the group byte, the kinds byte and the class mask
// dword from +1, the name's near pointer at +5); the held test is AiPowerBook.Holds (sub_68065), the castable test PowerEngine.CastableNow (sub_68024);
// tests: SpellListsTests
public sealed class SpellLists(GameWorld world)
{
    /// <summary>The spells there are (powers 0 to 0x89).</summary>
    public const int SpellCount = 0x8A;

    private const int ListCapacity = 0xAB;
    private const int GroupCapacity = 0x13;
    private const int AnyGroup = 0xFF;
    private const int PowerBlockLength = 1378;
    private const int PowerRecordsAt = 0x19C;
    private const int PowerRecord = 7;
    private const int NamePointerAt = 5;

    private byte[] _block = new byte[PowerBlockLength];

    /// <summary>Reads the power block (3FB9:0000, 1378 bytes) out of the player's executable.</summary>
    // orig: 3FB9:0000 is exe 282512
    public void LoadTables(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        _block = exe.AsSpan(282512, PowerBlockLength).ToArray();
    }

    /// <summary>
    /// Lists the spells the member does not hold whose kinds byte shares a bit with <paramref name="kinds"/> and, unless the group is 0xFF, whose group
    /// byte equals it.
    /// </summary>
    /// <param name="member">the member's handle</param>
    /// <param name="into">where the spells go: at least 0xAB entries (0x13 for a group)</param>
    /// <param name="kinds">the kinds mask</param>
    /// <param name="group">the spell group (spell level), 0xFF for any</param>
    /// <returns>how many spells were stored; with a full list the limit, 0xAB (0x13 for a group)</returns>
    // orig: sub_67D61 exe 0x5DD71 (member, out, kinds, group): the spells 0..0x89 in turn, each tested by the group byte (3FB9:019C + 7 * spell; unless the
    // group argument is 0xFF), the kinds byte (the next byte) and sub_6800C (not held: !sub_68065); a buffer takes the spell while the count is below the
    // limit 0xAB (0x13 for a group), else the function returns the limit
    // C: kinds and group are signed bytes; the kinds test only sees the low byte, the group test compares bytes
    public int Learnable(int member, Span<short> into, int kinds, int group)
    {
        CheckBuffer(into, group);
        return Scan(member, into, true, kinds, group, spell => !world.CombatAi.Book.Holds(member, spell));
    }

    /// <summary>How many spells <see cref="Learnable(int, Span{short}, int, int)"/> would list (no buffer).</summary>
    // orig: sub_67D61 exe 0x5DD71 with a null buffer: the raw count, not limited
    public int LearnableCount(int member, int kinds, int group) =>
        Scan(member, default, false, kinds, group, spell => !world.CombatAi.Book.Holds(member, spell));

    /// <summary>
    /// Lists the spells the member can cast now whose kinds byte shares a bit with <paramref name="kinds"/> and, unless the group is 0xFF, whose group byte
    /// equals it.
    /// </summary>
    /// <param name="member">the member's handle</param>
    /// <param name="into">where the spells go: at least 0xAB entries (0x13 for a group)</param>
    /// <param name="kinds">the kinds mask</param>
    /// <param name="group">the spell group (spell level), 0xFF for any</param>
    /// <returns>how many spells were stored; with a full list the limit, 0xAB (0x13 for a group)</returns>
    // orig: sub_67E78 exe 0x5DE88 (member, out, kinds, group): as sub_67D61 with sub_68024 (PowerEngine.CastableNow) as the test
    // C: the scan returns the limit as soon as a matching spell finds the buffer full (AiPowerBook.Usable, sub_67DEB, counts on to the end)
    public int Castable(int member, Span<short> into, int kinds, int group)
    {
        CheckBuffer(into, group);
        return Scan(member, into, true, kinds, group, spell => world.Powers.CastableNow(member, spell));
    }

    /// <summary>How many spells <see cref="Castable(int, Span{short}, int, int)"/> would list (no buffer).</summary>
    // orig: sub_67E78 exe 0x5DE88 with a null buffer
    public int CastableCount(int member, int kinds, int group) =>
        Scan(member, default, false, kinds, group, spell => world.Powers.CastableNow(member, spell));

    /// <summary>
    /// Lists the spells the member holds and may use (<see cref="AiPowerBook.Usable"/>) when the conditions allow spells at all, each kept when the member
    /// can cast it now or is a member of the party's handles (nonnegative).
    /// </summary>
    /// <param name="member">the member's handle</param>
    /// <param name="into">where the spells go: at least 138 entries</param>
    /// <param name="kinds">the kinds mask</param>
    /// <param name="group">the spell group (spell level), 0xFF for any</param>
    /// <returns>how many spells were stored; 0 when the conditions forbid spells (sub_83081 category 4)</returns>
    // orig: sub_67F02 exe 0x5DF12 (member, out, kinds, group): sub_83081 (4, member, 0) (PowerEngine.MayUse) must allow it, else 0; the usable list of sub_67DEB
    // (AiPowerBook.Usable) goes to a local buffer of 138 words; each spell is kept when sub_68024 (CastableNow) is nonzero or the member is not negative (the
    // castable test is made first and always, the test of the sign makes it moot for every real handle); a buffer takes the kept spells
    // C: the member is a signed word; the sign test follows the castable call, which can memorise a creature's list
    public int Casting(int member, Span<short> into, int kinds, int group) => Casting(member, into, true, kinds, group);

    /// <summary>How many spells <see cref="Casting(int, Span{short}, int, int)"/> would list (no buffer).</summary>
    // orig: sub_67F02 exe 0x5DF12 with a null buffer
    public int CastingCount(int member, int kinds, int group) => Casting(member, default, false, kinds, group);

    /// <summary>The near pointer (an offset in the data segment) of a spell's name; 0 for a number outside 0..0x89.</summary>
    // orig: sub_68546 exe 0x5E556 (spell): the word at 3FB9:01A1 + 7 * spell for 0 <= spell < 0x8A, else a null pointer
    // C: the number is a signed word
    public ushort NamePointer(int spell) =>
        (short)spell is < 0 or >= SpellCount ? (ushort)0
            : BinaryPrimitives.ReadUInt16LittleEndian(_block.AsSpan(PowerRecordsAt + NamePointerAt + PowerRecord * (short)spell));

    private int Casting(int member, Span<short> into, bool hasBuffer, int kinds, int group)
    {
        if (!world.Powers.MayUse((short)PowerUseCategory.Casting, (short)member, 0))
        {
            return 0;
        }
        Span<short> usable = stackalloc short[SpellCount];
        var found = world.CombatAi.Book.Usable(member, usable, kinds, group);
        var kept = 0;
        for (var index = 0; index < found; index++)
        {
            var castable = world.Powers.CastableNow(member, usable[index]);
            if (castable || (short)member >= 0)
            {
                if (hasBuffer)
                {
                    into[kept] = usable[index];
                }
                kept++;
            }
        }
        return kept;
    }

    // the scan of sub_67D61 and sub_67E78
    private int Scan(int member, Span<short> into, bool hasBuffer, int kinds, int group, Func<int, bool> test)
    {
        var limit = (byte)group == AnyGroup ? ListCapacity : GroupCapacity;
        var count = 0;
        var tables = world.CombatAi.Tables;
        for (var spell = 0; spell < SpellCount; spell++)
        {
            if ((byte)group != AnyGroup && tables.PowerGroup(spell) != (byte)group)
            {
                continue;
            }
            if ((tables.PowerKinds(spell) & (byte)kinds) == 0 || !test(spell))
            {
                continue;
            }
            if (hasBuffer)
            {
                if (count >= limit)
                {
                    return limit;
                }
                into[count] = (short)spell;
            }
            count++;
        }
        return count;
    }

    private static void CheckBuffer(Span<short> into, int group)
    {
        var limit = (byte)group == AnyGroup ? ListCapacity : GroupCapacity;
        if (into.Length < limit)
        {
            throw new ArgumentException($"The list holds at least {limit} spells.", nameof(into));
        }
    }
}
