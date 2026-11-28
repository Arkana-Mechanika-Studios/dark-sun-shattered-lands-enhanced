namespace DarkSun.Core.World;

/// <summary>The marks the party keeps beside its prepared powers.</summary>
public static class PreparedPowers
{
    private const int Slots = 0x22;
    private const byte SyncMark = 0x02;

    /// <summary>
    /// Clears the mark (bit 1) of a party member's flag byte for every one of the 34 powers that costs upkeep (a first record byte above 0).
    /// </summary>
    // orig: sub_2CDEE exe 0x221EE (matched C, seg 1a0a): the member's flags are the 34 bytes at 37F0:0077 + 0x22 * member
    // (CombatState.PowerFlags), the cost the first byte of the 8-byte records at 3FB9:0002 (AiTables.UpkeepCost); the ActorUpdatePass's
    // time sync calls it for a party actor
    // DIVERGENCE: a member past the four (the original writes on past the table) is a fatal error
    public static void ClearSyncMarks(GameWorld world, int member)
    {
        ArgumentNullException.ThrowIfNull(world);
        var flags = world.CombatState.PowerFlags;
        var tables = world.CombatAi.Tables;
        for (var power = 0; power < Slots; power++)
        {
            if (tables.UpkeepCost(power) > 0)
            {
                flags[(int)(member * (long)Slots) + power] &= unchecked((byte)~SyncMark);
            }
        }
    }
}
