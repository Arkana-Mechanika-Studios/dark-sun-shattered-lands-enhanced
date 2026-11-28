namespace DarkSun.Core.World;

/// <summary>The values of the world's mode register (<see cref="WorldRegisters.Mode"/>) that the rules tell apart.</summary>
// orig: the word 377E:0019 (name slot 0x20): sub_273B3 and combat_step sub_61787 pass it around; the AI's move order leaves 3 and the order planner 4
// (UNCERTAIN: what the planner's 4 means is not shown by the code, so it stays a number there)
public static class CombatMode
{
    /// <summary>No combat: the party roams and may rest.</summary>
    public const short None = 0;

    /// <summary>Combat is starting: it was just entered and the first turn has not begun (it still counts as outside a fight for powers).</summary>
    public const short Starting = 1;

    /// <summary>Combat is running: a turn was begun, or goes on.</summary>
    public const short Running = 2;
}
