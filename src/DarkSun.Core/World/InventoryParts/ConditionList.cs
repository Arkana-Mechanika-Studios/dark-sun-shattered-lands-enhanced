namespace DarkSun.Core.World.Inventory;

/// <summary>The conditions of a character as the interface lists them: the kinds of the effects the character holds, most important first.</summary>
public static class ConditionList
{
    /// <summary>The most kinds listed.</summary>
    public const int MaxListed = 0x23;

    /// <summary>
    /// The kind at a place of the character's condition list. The list is the kinds of the effects whose bit in the kind classification is clear, then (unless only
    /// those are wanted) the kinds whose bit is set, cut to <see cref="MaxListed"/>, and sorted so that a kind of a higher <see cref="ConditionRank"/> comes first
    /// (a bubble sort that swaps neighbours only when the later one ranks strictly higher, so equal ranks keep their order).
    /// </summary>
    /// <param name="table">the effect list, or null for a world without one (then no kind is listed)</param>
    /// <param name="flags">the kind classification</param>
    /// <param name="member">the character's handle</param>
    /// <param name="place">the place in the sorted list</param>
    /// <param name="onlyClear">true to list only the kinds whose classification bit is clear (any nonzero value of the original's third argument)</param>
    /// <returns>the kind, or 0 when the list is empty or the place is beyond its end</returns>
    // orig: sub_7AB60 exe 0x71E70 matched (ovl_176, matching/auto/ovl_176/sub_7ab60.c): the conditions bitmap of the character (sub_52915, the overlay stub of sub_7F094,
    // ActorConditions.Of), the kinds with the clear bit (sub_5291A, the stub of sub_7F280, EffectListOperations.CollectKinds with the filter 0) and unless the
    // third argument is nonzero those with the set bit (filter 1) after them; the count held to 0x23; 0 for an empty list or a place not below the count (a signed
    // compare); the bubble sort by sub_7AC30 (ConditionRank.Of) on the items as unsigned bytes; the item at the place; tests: ConditionListTests
    // UNCERTAIN: that sub_52915 is the stub of sub_7F094 (it is called with the character and a ten-byte buffer, and the stub next to it, sub_5291A, is sub_7F280's)
    // C: the place is a signed word; the items are bytes sorted as unsigned
    // DIVERGENCE: a negative place reads below the original's item buffer; here it answers 0. The original's buffer holds 74 kinds and the second collection starts after the
    // first, so a list of more than 74 kinds overruns it; here the buffer is large enough and the count is cut to 0x23 as before the sort
    public static int Nth(EffectTable? table, EffectKindFlags flags, short member, short place, bool onlyClear)
    {
        ArgumentNullException.ThrowIfNull(flags);
        Span<byte> items = stackalloc byte[2 * EffectListOperations.MaxKinds];
        var count = 0;
        if (table is not null)
        {
            var conditions = ActorConditions.Of(table, member);
            count = EffectListOperations.CollectKinds(table, flags, member, 0, conditions.Bytes, items);
            if (!onlyClear)
            {
                count += EffectListOperations.CollectKinds(table, flags, member, 1, conditions.Bytes, items[count..]);
            }
        }
        count = count > MaxListed ? MaxListed : count;
        if (count == 0 || place >= count || place < 0)
        {
            return 0;
        }
        var changed = true;
        while (changed)
        {
            changed = false;
            for (var i = 1; i < count; i++)
            {
                if (ConditionRank.Of(items[i]) > ConditionRank.Of(items[i - 1]))
                {
                    changed = true;
                    (items[i], items[i - 1]) = (items[i - 1], items[i]);
                }
            }
        }
        return items[place];
    }

    /// <summary>The first kind of the character's condition list when only the kinds whose classification bit is clear are listed: the condition the name plate shows.</summary>
    /// <param name="table">the effect list, or null for a world without one</param>
    /// <param name="flags">the kind classification</param>
    /// <param name="member">the character's handle</param>
    /// <returns>the kind, or 0 when there is none</returns>
    // orig: sub_7AB4A exe 0x71E5A matched (ovl_176): sub_7AB60(member, 0x10000L), that is place 0 and the only-clear argument 1; its answer stays in AX for the caller; tests: ConditionListTests
    public static int First(EffectTable? table, EffectKindFlags flags, short member) => Nth(table, flags, member, 0, true);
}
