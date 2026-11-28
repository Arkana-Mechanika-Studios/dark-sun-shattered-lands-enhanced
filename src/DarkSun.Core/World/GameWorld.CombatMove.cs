using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

// The combat movement.
public sealed partial class GameWorld
{
    private CombatMovement? _combatMove;

    /// <summary>The combat movement: <see cref="CombatMovement.Walk"/> is the combat step of the active actor.</summary>
    public CombatMovement CombatMove => _combatMove ??= new CombatMovement(this);
}
