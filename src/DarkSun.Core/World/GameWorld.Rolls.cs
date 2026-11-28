using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

// The script rolls RollSkill and RollAbility, and Drop: the world's side of the opcodes (ScriptMachine.Rolls).
public sealed partial class GameWorld
{
    private const int StatDifficultyAt = 4;
    private const int RollSteps = 20;
    private const int RollRange = 0x8000;
    private const int AutomaticFailure = 19;

    private ItemDrops? _drops;

    /// <summary>The difficulty modifiers of the rolls (set by <see cref="LoadExecutableTables"/>).</summary>
    public RollModifiers? RollTable { get; set; }

    private RollModifiers Modifiers => RollTable ?? throw new ScriptUnsupportedException("The roll modifiers are not loaded (LoadExecutableTables).");

    /// <summary>
    /// A skill roll of an actor: the party skill roll (a roll against the skill's chance) with the difficulty's bonus. 1 for a success.
    /// </summary>
    // orig: sub_73D7C exe 0x6A9EC (matched C): sub_87FF8 (<see cref="Resting.SkillChecks.Roll"/>) with the skill as an unsigned word and the
    // bonus the signed byte of the table at the difficulty
    public int SkillRoll(int actor, int difficulty, int skill) =>
        Traps.Skills.Roll((short)actor, (ushort)skill, Modifiers.Signed((ushort)difficulty)) != 0 ? 1 : 0;

    /// <summary>
    /// A roll against an ability score: a draw of 0 to 19, an automatic failure on 19, otherwise a success when the score plus the
    /// difficulty's modifier is above the draw. 1 for a success.
    /// </summary>
    // orig: sub_73DBD exe 0x6AA2D (named symbolic assembly): rand * 20 / 32768 in 32 bits; the score is the signed byte at +0x22 + the
    // ability of the combat record numbered by the actor (the pool is indexed by the argument itself, not through the catalog), the
    // modifier the signed byte of the table at the difficulty + 4; the sum and the comparison are signed words
    // C: the draw is made first; the record offset is the 16-bit product of the actor and the record size, plus the ability and 0x22
    // DIVERGENCE: a record beyond the combat pool (the original reads whatever lies there) counts as a score of 0
    public int StatRoll(int actor, int difficulty, int ability)
    {
        var draw = (short)(Random.Next() * RollSteps / RollRange);
        if (draw == AutomaticFailure)
        {
            return 0;
        }
        var pool = Objects.Pool(ObjectKind.Combatant) ?? throw new ScriptUnsupportedException("The Combatant pool is not loaded.");
        var at = (ushort)((ushort)(actor * Objects.Layout.Stride(ObjectKind.Combatant)) + ability + CombatRecords.Abilities);
        var score = at < pool.Length ? (sbyte)pool[at] : 0;
        return (short)(score + Modifiers.Signed((ushort)(difficulty + StatDifficultyAt))) > draw ? 1 : 0;
    }

    /// <inheritdoc />
    // orig: sub_2C996 exe 0x21D96, see WorldRegisters.AddMoney
    public void ChangeMoney(int amount) => Registers.AddMoney(amount);

    /// <summary>The drop of items to the ground.</summary>
    public ItemDrops Drops => _drops ??= new ItemDrops(this);

    /// <inheritdoc />
    // orig: sub_73AB0 exe 0x6A720, see ItemDrops
    public int Drop(int count, int item, int selector) => Drops.Run(count, item, selector);
}
