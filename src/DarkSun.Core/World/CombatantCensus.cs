using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>Counts the creatures of the world by their allegiance.</summary>
public static class CombatantCensus
{
    private const int FirstHandle = 5;

    /// <summary>
    /// How many handles from 5 to 319 are combatants; with a mask, only those whose allegiance byte has one of the mask's bits set.
    /// </summary>
    // orig: sub_88F29 exe 0x812E9 (matched C, overlay 189): the catalog's kind byte of the handle is 2 (a combatant), and the combat record
    // at its index word times 58 gives the byte at +29, which is sign-extended and ANDed with the mask (a word)
    // C: the allegiance byte is a signed char, so a byte with bit 7 set matches any mask bit from 7 up
    // DIVERGENCE: a combat record the pool does not hold (the original reads whatever follows the pool) counts as allegiance 0
    public static int Count(ObjectStore objects, int mask)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var pool = objects.Pool(ObjectKind.Combatant);
        var stride = objects.Layout.Stride(ObjectKind.Combatant);
        var count = 0;
        for (var handle = FirstHandle; handle < ObjectStore.ActorHandles; handle++)
        {
            var (kind, index) = objects.Entry(handle);
            if (kind != ObjectKind.Combatant)
            {
                continue;
            }
            if ((short)mask == 0)
            {
                count++;
                continue;
            }
            var at = (ushort)(index * stride) + CombatRecords.Allegiance;
            var allegiance = pool is not null && at < pool.Length ? (sbyte)pool[at] : 0;
            if (((short)mask & allegiance) != 0)
            {
                count++;
            }
        }
        return count;
    }
}
