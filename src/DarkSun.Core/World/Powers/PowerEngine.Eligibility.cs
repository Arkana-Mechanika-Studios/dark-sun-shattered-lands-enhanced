using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The eligibility gate of the per-target engine (part "pgates").
// orig: sub_80F90 exe 0x78BA0 (mapped by the gap audit: this reproduces it)
public sealed partial class PowerEngine
{
    /// <summary>The eligibility gate; true when the target is rejected.</summary>
    // orig: sub_82475 exe 0x7A085 (target, source, far target conditions, descriptor, core byte 7, core word 8); nonzero AX rejects
    // the jump table at overlay 183:1607 (keys 8, 18, 53, 75, 111, 180) is read from the exe: key 8 -> the condition 46 test, the others -> the
    // call of the overlay-183 function at offset 0 (exe 0x78BA0), which only returns 1
    public bool Ineligible(short target, short source, ActorConditions targetConditions, short descriptor, byte argument7, short argument8)
    {
        if (!TryCombatant(target, out var combat, out _))
        {
            return false;
        }
        if (!TargetKindAllows(target, source, descriptor))
        {
            return true;
        }
        if (argument7 != 0)
        {
            if (targetConditions.Has(28))
            {
                QueueSelfCast(target);
                return true;
            }
            if (OgreHigh(target))
            {
                return true;
            }
        }
        // orig: 37BD:00D9 + 4 * combat index: an initiative of -1 is an uninitialised entry
        if (World.CombatState.Initiative[combat] == CombatState.NoInitiative
            && (descriptor == -1 || ReachAtLevelOne(descriptor) <= 8) && targetConditions.Has(5))
        {
            return true;
        }
        if (descriptor == -1)
        {
            return false;
        }
        if (targetConditions.Has(26))
        {
            if (GroupOneToThree(descriptor))
            {
                return true;
            }
            if (descriptor == 0x8B)
            {
                return true;
            }
        }
        if (SaveCategoryFour(descriptor) && targetConditions.Has(28))
        {
            return true;
        }
        switch (descriptor)
        {
            case 8:
                if ((argument8 == 0 || argument8 == 1) && targetConditions.Has(46))
                {
                    QueueSelfCast(target);
                    return true;
                }
                break;
            case 18 or 53 or 75 or 111 or 180:
                // orig: the function at overlay-183 offset 0 returns 1 whatever it is given, so these never reject
                break;
        }
        return false;
    }

    /// <summary>Whether the descriptor's relationship rule between source and target admits the target.</summary>
    // orig: sub_82C87 exe 0x7A897 (target, source, descriptor); its table at overlay 183:1DCF (14 keys) is read from the exe; 1 for any other key
    private bool TargetKindAllows(short target, short source, short descriptor)
    {
        var targetRecord = World.CombatRecords.CombatantOf(target);
        var sourceRecord = World.CombatRecords.CombatantOf(source);
        var same = sourceRecord[CombatRecords.Allegiance] == targetRecord[CombatRecords.Allegiance];
        switch (descriptor)
        {
            case 0x3C or 0x6B:
                return IsRace(target, 14);
            case 0x1F or 0xBE:
                return IsRace(target, 9);
            case 0x52:
                return RaceOneToSevenOrTwelve(target);
            case 0x02 or 0x1E or 0x56:
                return RaceOneToSeven(target);
            case 0x45 or 0x50:
                return NearbyOthers(target) == 0 && same;
            case 0x1D:
                return same;
            case 0x22 or 0x25 or 0x46:
                return !same;
            default:
                return true;
        }
    }
}
