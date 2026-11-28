using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World;

// Attack resolution, damage and death: the services of group B of the combat update.
public sealed partial class GameWorld
{
    /// <summary>The game's random numbers (the C library's rand), shared by combat; a host makes the scripts draw from the same sequence.</summary>
    // orig: seed DS:4122
    public BorlandRandom Random { get; set; } = new();

    /// <summary>The difficulty (1 is normal): a creature's attack bonus rises with it.</summary>
    // orig: word DS:11AE
    // C: the one word of the game: the creature builder's RecordPools read it through DifficultySource (ActorCreationServices.Attach), so the options window's change reaches new creatures
    public int Difficulty { get; set; } = 1;

    /// <summary>The conditions of an actor's effects; all clear for a world that holds no effects.</summary>
    // orig: actor_conditions sub_7F094 exe 0x76944
    // DIVERGENCE: a world made without effects reports no conditions
    public ActorConditions ConditionsOf(int actor) =>
        Effects is { } effects ? effects.Conditions((short)actor) : ActorConditions.FromBytes(new byte[ActorConditions.Size]);

    private CombatRecords? _combatRecords;
    private CombatRules? _rules;
    private DamageApplier? _damage;
    private DeathQueue? _deaths;
    private AttackResolver? _attacks;
    private ICombatEffects? _combatEffects;

    /// <summary>Typed access to the combat, character, item and template records.</summary>
    public CombatRecords CombatRecords => _combatRecords ??= new CombatRecords(Objects);

    /// <summary>The rules an attack consults (armour class, to-hit modifiers, weapon dice).</summary>
    public CombatRules Rules => _rules ??= new CombatRules(this);

    /// <summary>Damage to combatants and objects (sub_62BBA).</summary>
    public DamageApplier Damage => _damage ??= new DamageApplier(this);

    /// <summary>The queue of the dead and what becomes of them.</summary>
    public DeathQueue Deaths => _deaths ??= new DeathQueue(this);

    /// <summary>Attacks: the entry sub_28BF2, the resolution sub_62639, damage and the death queue.</summary>
    public AttackResolver Attacks => _attacks ??= new AttackResolver(this);

    /// <summary>The hit and spell effect engine behind combat; the first implementation does only damage.</summary>
    public ICombatEffects CombatEffects
    {
        get => _combatEffects ??= new PowerEffects(this);
        set => _combatEffects = value;
    }

    /// <summary>The attack's swing and missile (the attacker's stance commands, the missile object; the redraws and sounds go to the combat host).</summary>
    public IAttackPresentation AttackPresentation
    {
        get => _attackPresentation ??= new AttackAnimation(this);
        set => _attackPresentation = value;
    }

    private IAttackPresentation? _attackPresentation;
}
