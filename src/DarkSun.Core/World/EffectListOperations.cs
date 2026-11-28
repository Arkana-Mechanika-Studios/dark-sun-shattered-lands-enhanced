namespace DarkSun.Core.World;

/// <summary>
/// Scans and edits of one owner's records in the effect list that the power code uses and that are not the insert or the removals of
/// <see cref="ActorEffects"/>: a countdown set by serial, the kinds an owner holds that a mask names, and the removal of the effects that
/// carry a parameter.
/// </summary>
// orig: overlay 179: sub_7F052 exe 0x76902 (matched), sub_7F280 exe 0x76B30 (mechanical asm), sub_7E96A exe 0x7621A (matched); the list is
// 3BF6:0106 with its count DS:1E24 (EffectTable); tests: EffectListOperationsTests
public static class EffectListOperations
{
    /// <summary>The filter value that accepts every kind.</summary>
    public const sbyte AnyKind = -1;

    /// <summary>The most kinds <see cref="CollectKinds"/> stores (the caller's buffer holds that many).</summary>
    public const int MaxKinds = 0x4A;

    /// <summary>Sets the countdown of the owner's effect with a serial; nothing happens when the owner has none.</summary>
    // orig: sub_7F052 exe 0x76902 (owner, serial, value): the position effect_find_serial gives is used when its owner is the owner and it is
    // below the count; the byte at record +8 (the charges or countdown of an effect with a negative duration) takes the value
    public static void SetCountdown(EffectTable table, short owner, byte serial, byte value)
    {
        ArgumentNullException.ThrowIfNull(table);
        var index = table.FindSerial(owner, serial);
        if (table.Owner(index) == owner && index < table.Count)
        {
            table.SetCountdown(index, value);
        }
    }

    /// <summary>
    /// Lists the kinds of the owner's effects that a mask names, in the list's order, at most <see cref="MaxKinds"/> of them. A filter other
    /// than <see cref="AnyKind"/> also requires the kind's bit in <paramref name="flags"/> to equal it. Returns how many were stored.
    /// </summary>
    /// <param name="table">the effect list</param>
    /// <param name="flags">the kind classification (sub_7F3D1)</param>
    /// <param name="owner">the owner's handle</param>
    /// <param name="filter">-1 for every kind, else 0 or 1</param>
    /// <param name="mask">the caller's bitmap: kind k is bit k % 8 of byte k / 8</param>
    /// <param name="output">where the kinds go, at least <see cref="MaxKinds"/> bytes</param>
    // orig: sub_7F280 exe 0x76B30 (owner, filter byte, near mask, near output): from effect_lower_bound while the record's owner is the owner and
    // the position is below the count (the owner is read at the end of the list too, as effect_find_serial does)
    // C: the kind is a signed byte: the filter test gets it sign-extended, the mask byte is the signed quotient kind / 8, the bit kind & 7; the
    // filter compares the bit (0 or 1) with the filter's byte sign-extended
    // DIVERGENCE: a kind whose mask byte lies outside the caller's mask (a kind of 80 or more, or below -7) reads whatever surrounds the
    // original's buffer; here it is not named by the mask
    public static int CollectKinds(EffectTable table, EffectKindFlags flags, short owner, sbyte filter, ReadOnlySpan<byte> mask, Span<byte> output)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(flags);
        var count = 0;
        for (var index = table.LowerBound(owner); table.Owner(index) == owner && index < table.Count; index++)
        {
            var kind = (sbyte)table.Kind(index);
            if (filter != AnyKind && (flags.Has(kind) ? 1 : 0) != filter)
            {
                continue;
            }
            var at = kind / 8;
            if ((uint)at >= mask.Length || (mask[at] & (1 << (kind & 7))) == 0 || count >= MaxKinds)
            {
                continue;
            }
            output[count++] = table.Kind(index);
        }
        return count;
    }

    /// <summary>Gives every actor of a list the same effect, each through the accepting insert.</summary>
    /// <param name="effects">the effect list</param>
    /// <param name="handles">the actors: the word at +2 of each four-byte entry of the caller's list (the area collector's output)</param>
    /// <param name="count">how many entries to use (a signed byte: a negative count does nothing)</param>
    /// <param name="source">the source actor stored in the effect</param>
    /// <param name="parameter">the effect's parameter word (the descriptor)</param>
    /// <param name="kind">the effect kind (a negative kind removes the effects of its negation)</param>
    /// <param name="duration">the duration</param>
    /// <param name="auxiliary">the effect's auxiliary byte</param>
    // orig: sub_7ECF8 exe 0x765A8 (list, count, source, parameter, kind, duration, auxiliary; mechanical asm, ovl_179): for si = 0 while count (cbw of the byte) > si,
    // effect_apply_checked (sub_7EB31, ActorEffects.ApplyChecked) on the word at list + 4 * si + 2 with the other arguments unchanged; its caller sub_806C3
    // (TurnConditions.EndOfTurn) reaches it through CombatLinks.TurnEffect, which is not wired to it
    // C: the count is a signed byte and the loop index a signed word
    public static void ApplyToList(ActorEffects effects, ReadOnlySpan<short> handles, sbyte count, short source, short parameter, sbyte kind, int duration,
        byte auxiliary)
    {
        ArgumentNullException.ThrowIfNull(effects);
        for (var entry = 0; count > entry; entry++)
        {
            effects.ApplyChecked(handles[entry], source, parameter, kind, duration, auxiliary);
        }
    }

    /// <summary>
    /// Removes the owner's effects whose parameter equals a value, one by one through the removal by serial; the scan does not advance after a
    /// removal.
    /// </summary>
    // orig: sub_7E96A exe 0x7621A (owner, parameter): from effect_lower_bound while the record's owner is the owner and the position is below
    // the count: a record with another parameter, or one the removal (sub_7ED32, ActorEffects.RemoveSerial) does not find, is stepped over
    // C: the parameter word is compared as a 16-bit value
    public static void RemoveByParameter(ActorEffects effects, short owner, short parameter)
    {
        ArgumentNullException.ThrowIfNull(effects);
        var table = effects.Table;
        var index = table.LowerBound(owner);
        while (table.Owner(index) == owner && index < table.Count)
        {
            if (table.Parameter(index) != parameter || !effects.RemoveSerial(owner, table.Serial(index)))
            {
                index++;
            }
        }
    }
}
