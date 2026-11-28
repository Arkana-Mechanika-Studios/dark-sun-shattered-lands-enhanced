using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// Whether a party member can start a psionic power. The ownership byte of a power is the row of the
/// prepared-power flags (<see cref="CombatState.PowerFlags"/>, 37F0:0077 + 34 * member + power): bits 3..7 say the member has the power, bit 1
/// that it is already prepared.
/// </summary>
// orig: sub_66A82 exe 0x5C9B2 (matched), sub_66AE0 exe 0x5CA10 (matched); the cost table is 3FB9:0001 + 8 * power
// (AiTables.SpecialCost); tests: CombatInputReplayTests (party-psionic-targeting.json: the permission (0,3) returned 1)
// UNCERTAIN: the bit names (3..7 "known", 1 "prepared") are those the two routines test
public sealed class PsionicPermission(GameWorld world)
{
    private const int FlagsPerMember = 0x22;
    private const int KnownShift = 3;
    private const int PreparedBit = 1;
    private const int ActiveStatus = (int)CombatStatus.Okay;

    /// <summary>The ownership byte of a power for a party member; 0 outside the table.</summary>
    // orig: the byte at 37F0:0077 + 0x22 * actor + power (the original does not range check; the rows are contiguous, so a power past the row reads the next member's)
    public byte Flags(int actor, int power)
    {
        var at = actor * FlagsPerMember + power;
        var flags = world.CombatState.PowerFlags;
        return (uint)at < (uint)flags.Length ? flags[at] : (byte)0;
    }

    /// <summary>Whether the actor has the power: a party member needs one of bits 3..7 set; every other actor has all.</summary>
    // orig: sub_66A82 exe 0x5C9B2: actor below 4 -> (byte >> 3) != 0, else 1
    public bool Knows(int actor, int power) => actor >= PartyRoster.Size || (Flags(actor, power) >> KnownShift) != 0;

    /// <summary>Whether the actor can start the power now: it knows it, has the points for its cost and has not prepared it already.</summary>
    // orig: sub_66AE0 exe 0x5CA10: a party member (below 4) needs a nonzero word at character record [actor] +16 and status 1 at combat record [actor] +28
    // (both indexed by the handle itself, not through the catalog), and its prepared bit (bit 1) clear; then it must know the power and its points
    // (combat record of its catalog entry, +2, unsigned) must reach the byte of the cost table 3FB9:0001 + 8 * power
    public bool CanStart(int actor, int power)
    {
        var prepared = false;
        if (actor < PartyRoster.Size)
        {
            if (CharacterWord(actor, CombatRecords.CharacterExternalId) == 0 || CombatByte(actor, CombatRecords.Status) != ActiveStatus)
            {
                return false;
            }
            prepared = ((Flags(actor, power) >> PreparedBit) & 1) != 0;
        }
        var points = (ushort)CombatRecords.Word(world.CombatRecords.CombatantOf(actor), CombatRecords.PsionicPoints);
        var cost = world.CombatAi.Tables.SpecialCost(power);
        return Knows(actor, power) && points >= cost && !prepared;
    }

    // a combat record by index (not through the catalog) and a character record by index
    private byte CombatByte(int index, int offset) => world.CombatRecords.Combatant(index)[offset];

    private short CharacterWord(int index, int offset) => CombatRecords.Word(world.CombatRecords.Character(index), offset);
}
