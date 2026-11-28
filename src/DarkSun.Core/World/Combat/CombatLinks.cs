namespace DarkSun.Core.World.Combat;

/// <summary>
/// The services of the other combat parts and of the effects engine that the turn code calls. Each is a settable member whose default
/// is what the turn code can do alone (documented per member); the world's wiring replaces them with the real parts.
/// </summary>
// DIVERGENCE: the originals are direct far calls; the parts are built in separate branches, so the calls go through these members
public sealed class CombatLinks
{
    /// <summary>The AI actor's turn: returns 2 (the turn is done) or 3 (a move was ordered; run again next frame).</summary>
    // orig: ai_take_turn sub_61E8D exe 0x5786D (the ai part); default: the actor does nothing and the turn is done
    public Func<int, int> AiTurn { get; set; } = _ => 2;

    /// <summary>Refreshes an actor's action permission bits from its conditions.</summary>
    // orig: sub_839AD exe 0x7B5BD (the cmove part); default: nothing
    public Action<int> RefreshStatus { get; set; } = _ => { };

    /// <summary>Drains the death queue.</summary>
    // orig: sub_62DC1 exe 0x587A1 (the attack part); default: nothing
    public Action FlushDeaths { get; set; } = () => { };

    /// <summary>Applies damage to a combatant.</summary>
    // orig: sub_62BBA exe 0x5859A (the attack part); default: nothing
    public Action<int, int> Damage { get; set; } = (_, _) => { };

    /// <summary>Heals a combatant up to its maximum.</summary>
    // orig: sub_8400D exe 0x7BC1D (the effects engine); default: nothing
    public Action<int, int> Heal { get; set; } = (_, _) => { };

    /// <summary>The skill roll behind a per-turn effect: true when the condition skill succeeds.</summary>
    // orig: sub_84C50 exe 0x7CBB0; default: never
    public Func<int, int, bool> SkillRoll { get; set; } = (_, _) => false;

    /// <summary>Runs the visibility script of an actor's order record.</summary>
    // orig: sub_2B9B4 exe 0x20DB4 (ScriptEvents.Visibility), wired by the world update
    public Action<int> Visibility { get; set; } = _ => { };

    /// <summary>The awareness update after a turn starts or an actor steps.</summary>
    // orig: sub_7E49E exe 0x75D4E (ported as QueuedEffectVisuals.Contact, not wired to this link); default: nothing
    public Action<int> Awareness { get; set; } = _ => { };

    /// <summary>Opens the in-combat command menu at the actor's position relative to the view.</summary>
    // orig: sub_2871F exe 0x1DB1F (the cinput part); default: nothing
    public Action<int, int> CommandMenu { get; set; } = (_, _) => { };

    /// <summary>The combat step of the active actor; returns the step direction (8: none).</summary>
    // orig: sub_26BB6 exe 0x1BFB6 (the cmove part); default: no step
    public Func<int> Walk { get; set; } = () => NoncombatWalk.NoDirection;

    /// <summary>Gathers the party at combat start.</summary>
    // orig: sub_28979(1) exe 0x1DD79 (the cmove part); default: nothing
    public Action Gather { get; set; } = () => { };

    /// <summary>Re-forms the party after combat.</summary>
    // orig: sub_28B52(1) exe 0x1DF52 (the cmove part); default: nothing
    public Action Reform { get; set; } = () => { };

    /// <summary>The party was wiped out: the game over sequence.</summary>
    // orig: sub_862E9 exe 0x7E459 (not ported); default: nothing
    public Action GameOver { get; set; } = () => { };

    /// <summary>The effect an actor's per-turn condition applies (the fear ring).</summary>
    // orig: sub_7ECF8 exe 0x765A8 (ported as EffectListOperations.ApplyToList, not wired to this link); default: nothing
    public Action<int, int> TurnEffect { get; set; } = (_, _) => { };

    /// <summary>The start-of-turn hit of the poison condition: the actor is hit by itself for the rolled damage (2d4).</summary>
    // orig: sub_80F98 exe 0x78BA8 called by sub_8064B exe 0x781AB with (actor, actor, -1, 4, &damage, ...); the effects engine
    // behind it is the world's ICombatEffects (the first implementation applies the damage only); default: nothing
    public Action<int, int> PoisonTick { get; set; } = (_, _) => { };
}
