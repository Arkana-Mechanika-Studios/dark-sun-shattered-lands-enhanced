using DarkSun.Core.Frontend;

namespace DarkSun.Core.Characters;

/// <summary>The roster of saved characters the character file keeps: the nineteen CACT chunks that name them.</summary>
public static class CharacterRoster
{
    /// <summary>The number of saved characters the roster holds.</summary>
    public const int Capacity = 0x13;

    /// <summary>Whether every one of the nineteen places of the roster holds a character: each CACT chunk from 1 to 19 reads as a nonzero external id.</summary>
    /// <param name="services">the creation services, which read the character file's CACT chunks</param>
    // orig: sub_71268 exe 0x67C78 matched: resource_catalog_open, then for each id 1..19 vm_resource_read of CACT into a word (cleared once, before the loop), counted when the read
    // answers 0 and the word is nonzero; resource_catalog_close; the answer is 1 when all nineteen were counted
    // C: the word is not cleared between the reads, so a chunk too short to fill it that reads successfully would count with the word of the chunk before
    // DIVERGENCE: opening and closing the catalog are the host's; a chunk shorter than a word reads as missing (the host's SavedCharacterId answers null), so it is not counted
    // VERIFIED: original case oracle/contracts/unverified/numeric-boundaries.json (installed catalog, not full), NumericBoundariesReplayTests; ported from the matched C
    public static bool IsComplete(ICreationServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var count = 0;
        for (var chunk = 1; chunk < Capacity + 1; chunk++)
        {
            if (services.SavedCharacterId(chunk) is { } id && id != 0)
            {
                count++;
            }
        }
        return count == Capacity;
    }
}
