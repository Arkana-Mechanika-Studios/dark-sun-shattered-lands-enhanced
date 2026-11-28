using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// What the combat AI needs of the parts of combat that other batches port: the attack, the stat accessors, the effect engine's
/// cast, the turn-end commands and the power book. Each member names the original routine; the world supplies one implementation.
/// </summary>
// DIVERGENCE: a seam, not an original structure: the AI (sub_61E8D and its helpers) calls these routines directly
public interface IAiLinks
{
    /// <summary>The behaviour code of an actor's turn: clears the action permission bit 0x100 and returns combat+0x1E, or a condition's override.</summary>
    // orig: ai_mode sub_8056E exe 0x780CE
    int AiMode(int actor);

    /// <summary>The attack: attacker, target, the attacker's attack list and the tile distance. Returns the original's result.</summary>
    // orig: resolve_attack sub_62639 exe 0x58019
    int Resolve(int attacker, int target, byte[] list, int distance);

    /// <summary>The ammunition left for an attack list entry's item type (999 for a weapon that needs none), consuming one when asked.</summary>
    // orig: sub_632AF exe 0x58C8F (matched)
    int AmmoLeft(byte[] list, int item, int itemType, bool use);

    /// <summary>The damage bonus of a combatant's ability.</summary>
    // orig: sub_6898D exe 0x5EA2D (matched)
    int DamageBonus(int actor);

    /// <summary>The attack modifier of the weapon's size class.</summary>
    // orig: sub_68B09 exe 0x5EBA9
    int SizeModifier(int item, int itemType);

    /// <summary>A combatant's level in a skill (0 for one it lacks; 1 for skill 12, which everyone has).</summary>
    // orig: sub_675D4 exe 0x5D504 (mechanical asm)
    int SkillLevel(int actor, int skill);

    /// <summary>The level a caster casts at: its first skill's level for a class of 1, else the highest of its three skill levels.</summary>
    // orig: sub_687BF exe 0x5E85F (matched)
    int CasterLevel(int actor);

    /// <summary>Ends a turn: the action permission word and the initiative are cleared.</summary>
    // orig: sub_63876 exe 0x59256 (CombatState.GrantActions(actor, 0))
    void EndTurn(int actor);

    /// <summary>Waits (mode 1: the combatant is marked and the turn ends) or delays (mode 2).</summary>
    // orig: sub_637F4 exe 0x591D4 (matched)
    void Hold(int actor, int mode);

    /// <summary>The turn focus of an actor (camera and selection).</summary>
    // orig: sub_290D6 exe 0x1E4D6
    void BeginTurn(int actor);

    /// <summary>
    /// Casts a power. <paramref name="level"/> is the caster's level for the power, the pixel pair is where it lands, the flag byte
    /// is the cast routine's output byte. Returns whether the cast front end ran.
    /// </summary>
    // orig: cast_power sub_7F9F5 exe 0x772A5 (PowerEngine.Cast)
    void CastPower(int caster, int target, int power, int level, int pixelX, int pixelY, int tileX, int tileY);

    /// <summary>The powers the actor can use of the given kinds (bit mask) in a class (0xFF: any); fills <paramref name="into"/>.</summary>
    // orig: sub_67DEB exe 0x5DDFB (matched)
    int UsablePowers(int actor, Span<short> into, int kinds, int group);

    /// <summary>The uses of a power the actor still has (the high nibble of its power record); 0 for a power it does not hold.</summary>
    // orig: sub_67CE6 exe 0x5DCF6 (the record pointer) read through its high nibble, as sub_64718 and sub_6518B do
    int PowerUses(int actor, int power);

    /// <summary>Takes one use of a power (a party member's counters, or the creature's record nibble).</summary>
    // orig: sub_6518B exe 0x5AE4B (matched)
    void SpendPowerUse(int actor, int power);

    /// <summary>The range of a power for a caster, in 16ths of a tile.</summary>
    // orig: sub_8C750 exe 0x84F20 (matched), through sub_8C6F3 and the caster's level sub_6824C
    int PowerRange(int actor, int power);

    /// <summary>The combatants a power would affect when landed at a pixel: handles.</summary>
    // orig: sub_8C24D exe 0x84A1D, i.e. sub_8BF00 with the area shapes
    IReadOnlyList<int> AreaTargets(int actor, int power, int pixelX, int pixelY, int mask);

    /// <summary>Whether an innate power can be used by the actor.</summary>
    // orig: sub_52C90 (the overlay stub at exe 0x48090 of sub_84C50 exe 0x7CBB0: CombatRules.Trait)
    bool InnateAvailable(int actor, int power);
}

/// <summary>The links as the world has them: turns' conditions and delay, attack's stat tables, and the parts still pending.</summary>
// The power book is CombatAi.Book (the creature's spell list memorised on first use, the party's bytes), the range is the targeting's
// (sub_8C750), the area is the power engine's target list (sub_8C24D = sub_8BF00 without the follow-up pass) and an innate power is available when the
// creature has the trait of its id (sub_52C90 is the overlay stub of sub_84C50, CombatRules.Trait)
public sealed class AiLinks(GameWorld world) : IAiLinks
{
    /// <inheritdoc />
    public int AiMode(int actor) => world.Flow.Conditions.AiMode(actor);

    /// <inheritdoc />
    public int Resolve(int attacker, int target, byte[] list, int distance) => world.Attacks.Resolve(attacker, target, new AttackList(list), distance);

    /// <inheritdoc />
    public int AmmoLeft(byte[] list, int item, int itemType, bool use) => new AttackList(list).Ammunition(world, item, itemType, use);

    /// <inheritdoc />
    public int DamageBonus(int actor) => CombatStats.StrengthDamage(world.Objects, actor);

    /// <inheritdoc />
    public int SizeModifier(int item, int itemType) => CombatStats.DamageSizeModifier(world.Objects, item, itemType);

    /// <inheritdoc />
    public int SkillLevel(int actor, int skill) => CombatStats.ClassLevel(world.Objects, actor, skill);

    /// <inheritdoc />
    public int CasterLevel(int actor) => CombatStats.HighestLevel(world.Objects, actor);

    /// <inheritdoc />
    public void EndTurn(int actor) => world.CombatState.GrantActions(actor, 0);

    /// <inheritdoc />
    public void Hold(int actor, int mode) => world.Flow.Order.Delay(actor, mode);

    /// <inheritdoc />
    public void BeginTurn(int actor) => world.Flow.BeginTurn(actor);

    /// <inheritdoc />
    public void CastPower(int caster, int target, int power, int level, int pixelX, int pixelY, int tileX, int tileY) =>
        // orig: the AI routines pass the address of a local counter, auxiliary 0 and display 1 (sub_64660: (char far *)&v5, 0x10000L)
        world.Powers.Cast(new CastRequest(caster, target, power, (byte)level, pixelX, pixelY, tileX, tileY, new Powers.RepeatCounter(), 0, 1));

    /// <inheritdoc />
    public int UsablePowers(int actor, Span<short> into, int kinds, int group) => world.CombatAi.Book.Usable(actor, into, kinds, group);

    /// <inheritdoc />
    public int PowerUses(int actor, int power) => world.CombatAi.Book.Uses(actor, power);

    /// <inheritdoc />
    public void SpendPowerUse(int actor, int power) => world.CombatAi.Book.Spend(actor, power);

    /// <inheritdoc />
    public int PowerRange(int actor, int power) => world.Targeting.RangeOf(actor, power);

    /// <inheritdoc />
    public IReadOnlyList<int> AreaTargets(int actor, int power, int pixelX, int pixelY, int mask) =>
        world.Powers.TargetList((short)actor, (short)power, (short)pixelX, (short)pixelY, (byte)mask, followUp: false);

    /// <inheritdoc />
    public bool InnateAvailable(int actor, int power) => world.Rules.Trait(actor, power);

    private static ScriptUnsupportedException Missing(string what) => new($"The combat AI needs {what}, which is not ported in this build.");
}
