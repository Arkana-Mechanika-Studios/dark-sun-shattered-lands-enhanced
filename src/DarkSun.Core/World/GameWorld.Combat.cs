using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

// The combat engine's scratch and the host services it calls.
public sealed partial class GameWorld
{
    private CombatState? _combatState;

    /// <summary>The combat scratch (37BD arrays and loose DS words).</summary>
    public CombatState CombatState => _combatState ??= new CombatState(Objects, () => PathService.Reactions, () => Random);

    private CombatFlow? _flow;

    /// <summary>The turn machine (BeginTurn, the state machine, new rounds, the end of combat).</summary>
    public CombatFlow Flow => _flow ??= new CombatFlow(this);

    /// <summary>The user-interface services combat calls; nothing until the host supplies them.</summary>
    public ICombatHost CombatHost { get; set; } = NullCombatHost.Instance;

    /// <summary>Sets the game-over word the combat end maintains.</summary>
    // orig: word DS:116A (sub_64340 exe 0x59D20)
    internal void SetGameOverFlag(bool value) => GameOver = value;
}
