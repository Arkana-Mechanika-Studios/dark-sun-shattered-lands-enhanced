using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

// The combat AI (the automatic turn of a creature).
public sealed partial class GameWorld
{
    private CombatAi? _combatAi;

    /// <summary>The combat AI: <see cref="CombatAi.TakeTurn"/> is the automatic turn of one actor.</summary>
    public CombatAi CombatAi => _combatAi ??= new CombatAi(this);
}
