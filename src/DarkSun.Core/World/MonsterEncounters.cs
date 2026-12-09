using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// Request 8: picks the monster an encounter table offers for the party's level, or, once one was picked, how many of
/// it to send. The table is GPLDATA's MONR/1: 42-byte rows, a region word and ten (id, weight) pairs.
/// </summary>
// orig: request_monster_table sub_88824 exe 0x80BE4 (named symbolic assembly), request_party_level_budget sub_88A06 exe 0x80DC6
// (named symbolic assembly); the C library rand() through the supplied generator; tests: MonsterEncountersTests, CloneReplayTests
// UNCERTAIN: the resource buffer's allocation and the 16-bit divide fault are reduced to ScriptFatalException (see DIVERGENCE)
public sealed class MonsterEncounters(ObjectStore objects, ReadOnlyMemory<byte> table, Func<int> rand)
{
    private const int RowSize = 42;
    private const int Pairs = 10;
    private const int PairSize = 4;
    private const int WorldRegion = 255;
    private const int FirstLevelByte = 0x24;
    private const int ClassSlots = 3;
    private const int MaxCount = 6;
    private const int NoChoice = 999;

    /// <summary>The region the party is in, the rows' first word (DS:117C).</summary>
    public short Region { get; set; }

    /// <summary>Where the current region is read from at each request, when it is not <see cref="Region"/> (the world's region word follows travel).</summary>
    public Func<short>? RegionSource { get; set; }

    /// <summary>The game's mode, read at each request (none: <see cref="GameplayMode.Classic"/>).</summary>
    public Func<GameplayMode>? ModeSource { get; set; }

    /// <summary>The last monster id picked, which a later "how many" request looks for.</summary>
    // orig: 3FAA:00B0, no individual save binding
    public short LastId { get; set; }

    /// <summary>
    /// Without <paramref name="reuseLast"/>, three random pairs of every row of the region are weighed against the party's
    /// level budget and the id with the smallest difference wins (the last pick becomes <see cref="LastId"/>). With it, the
    /// count of the last pick: twice the budget over the weight of the pair after it, clamped to 1..6; 0 if no row has it.
    /// </summary>
    // orig: request_monster_table exe 0x80BE4, called by the Request dispatcher exe 0x7FF30 with P2 and P3 as words
    // C: the pair after the found one is addressed by the incremented scan index, so the last pair of a row reads the next
    // row's first id as its divisor (and past the table's end, whatever follows it)
    // DIVERGENCE: a divisor of 0 (a weight of 0), a quotient outside 16 bits, and a read past the table are fatal errors;
    // the original takes the processor's divide fault or reads the heap after the resource
    public int Select(int reuseLast, int globalRegion)
    {
        var rows = table.Length / RowSize;
        var region = (short)(globalRegion != 0 ? WorldRegion : RegionSource?.Invoke() ?? Region);
        short result = 0;
        short best = NoChoice;
        var found = -1;
        var foundAt = 0;
        var fixedMode = ModeSource?.Invoke() == GameplayMode.Fixed;
        for (var row = 0; row < rows; row++)
        {
            var at = row * RowSize;
            if (Word(at) != region)
            {
                continue;
            }
            var budget = PartyBudget();
            if (reuseLast != 0)
            {
                var index = 0;
                for (; index < Pairs && found == -1; index++)
                {
                    if (Word(at + 2 + index * PairSize) == LastId)
                    {
                        found = index;
                        foundAt = at;
                    }
                }
                if (found < 0)
                {
                    result = 0;
                    continue;
                }
                // orig: index is one past the match when this row found it, 0 when an earlier row did
                var quotient = Divide((short)(2 * budget), Word(CountWeightAt(at, index, foundAt, found, fixedMode)));
                result = (short)Math.Clamp(quotient, 1, MaxCount);
            }
            else
            {
                for (var draw = 0; draw < 3; draw++)
                {
                    int pick;
                    do
                    {
                        pick = rand() * Pairs / BorlandRandom.Range;
                    }
                    while (Word(at + 2 + pick * PairSize) == 0);
                    var difference = Abs((short)(Word(at + 4 + pick * PairSize) - budget));
                    if (difference < best)
                    {
                        result = Word(at + 2 + pick * PairSize);
                        LastId = result;
                        best = difference;
                    }
                }
            }
        }
        return result;
    }

    /// <summary>
    /// The party's level budget: for each of the four party combatants with a nonzero id, the greatest positive class level
    /// plus the number of positive class levels minus one. The character records are read by party slot, not through the
    /// combatant's character index.
    /// </summary>
    // orig: request_party_level_budget exe 0x80DC6; the id is the combat record's +6 word, the levels the character
    // record's signed bytes +36..+38
    public short PartyBudget()
    {
        var combatants = objects.Pool(ObjectKind.Combatant) ?? throw new ScriptFatalException("The combat records are not loaded.");
        var characters = objects.Pool(ObjectKind.Character) ?? throw new ScriptFatalException("The character records are not loaded.");
        var combatStride = objects.Layout.Stride(ObjectKind.Combatant);
        var characterStride = objects.Layout.Stride(ObjectKind.Character);
        var budget = 0;
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (BinaryPrimitives.ReadInt16LittleEndian(combatants.AsSpan(member * combatStride + 6)) == 0)
            {
                continue;
            }
            var (greatest, count) = (0, 0);
            for (var slot = 0; slot < ClassSlots; slot++)
            {
                var level = (sbyte)characters[member * characterStride + FirstLevelByte + slot];
                if (level > 0)
                {
                    count++;
                    greatest = Math.Max(greatest, level);
                }
            }
            budget += greatest + count - 1;
        }
        return (short)budget;
    }

    /// <summary>Where the weight that divides the budget is read: the row's pair at the scan index (Classic) or the found pair (Fixed).</summary>
    // C: the divisor step of Select
    // BUG: the scan index is one past the match, so the count is worked out from the weight of the next pair of the row (and from a later row's
    // first pair when an earlier row held the monster)
    internal static int CountWeightAt(int rowAt, int scanIndex, int foundRowAt, int found, bool fixedMode) =>
        // FIX(random-monster-count-next-slot): the count is worked out from the weight of the monster that was picked
        fixedMode ? foundRowAt + 4 + found * PairSize : rowAt + 4 + scanIndex * PairSize;

    private short Word(int at) => at + 2 <= table.Length ? BinaryPrimitives.ReadInt16LittleEndian(table.Span[at..])
        : throw new ScriptFatalException("The monster table is read past its end.");

    private static int Divide(short dividend, short divisor)
    {
        if (divisor == 0)
        {
            throw new ScriptFatalException("The monster table has a weight of 0 where a divisor is read.");
        }
        var quotient = dividend / divisor;
        return quotient is >= short.MinValue and <= short.MaxValue ? quotient
            : throw new ScriptFatalException("The monster count overflows a word.");
    }

    // orig: cwd / xor / sub: the 16-bit absolute value, which leaves -32768
    private static short Abs(short value) => value < 0 ? (short)-value : value;
}
