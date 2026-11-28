using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

// The world's side of the script opcodes that hurt or take from characters: Damage, DamagePercent and Take (ScriptMachine.Damage, ScriptMachine.Take).
public sealed partial class GameWorld
{
    private ScriptDamage? _scriptDamage;
    private PercentDamage? _percentDamage;

    private ScriptDamage ScriptDamageRule => _scriptDamage ??= new ScriptDamage(this);

    private PercentDamage PercentDamageRule => _percentDamage ??= new PercentDamage(this);

    /// <inheritdoc />
    // the Damage opcode's service is ScriptDamage; the selector is a signed word and the damage an unsigned word as the power engine takes it
    void IScriptWorld.Damage(int selector, int damage) => ScriptDamageRule.Apply((short)selector, (ushort)damage);

    /// <inheritdoc />
    // the DamagePercent opcode's service is PercentDamage; the selector and the percentage are signed words
    void IScriptWorld.PercentDamage(int selector, int percent) => PercentDamageRule.Apply((short)selector, (short)percent);

    /// <inheritdoc />
    // the Take opcode's service is the give-away of the effect rules (EffectServices.GiveAway)
    public int Take(int count, int item, int giver, int receiver) => EffectServices.GiveAway(count, item, giver, receiver);
}
