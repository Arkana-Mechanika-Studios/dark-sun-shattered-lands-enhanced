using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Powers;

// Whether a member can cast a power now: the held test of the power book with the one region rule (part "chars").
public sealed partial class PowerEngine
{
    private const int RegionBoundPower = 0x49;

    /// <summary>
    /// Whether the member can cast the power now: a party member always can while the unlimited-slots word is set; otherwise the power must be
    /// held, and the power 0x49 also needs the region to be one of the listed ones.
    /// </summary>
    // orig: sub_68024 exe 0x5E034 (member, power; mechanical asm, ovl_160): a member below 4 with DS:1164 equal to 1 gives 1; else sub_68065
    // (AiPowerBook.Holds) must be true, and for the power 0x49 the far call 42AB:00F7 (sub_84AC2, InListedRegion) must be nonzero
    // C: the member is compared as a signed word
    public bool CastableNow(int member, int power)
    {
        if ((short)member < PartyRoster.FirstNonPartyHandle && World.CombatAi.Book.PartyUnlimited)
        {
            return true;
        }
        if (!World.CombatAi.Book.Holds(member, power))
        {
            return false;
        }
        return power != RegionBoundPower || InListedRegion();
    }
}
