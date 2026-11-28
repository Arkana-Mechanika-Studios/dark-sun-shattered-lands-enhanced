using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// The script opcode DamagePercent: every creature a selector names loses a percentage of its hit points.
/// </summary>
// orig: sub_74A82 exe 0x6B6F2 (overlay 173, mechanical asm; reached from the opcode handler sub_15036 through sub_1505A (1) and sub_15136, whose stub calls
// 4251:003E; the opcode table entry 0x0B is ScriptMachine.DamagePercent); tests: PercentDamageTests
public sealed class PercentDamage(GameWorld world)
{
    /// <summary>
    /// Ends any open dialog, then hits each creature the selector names with the given percentage of its current hit points as damage, and flushes the
    /// deaths.
    /// </summary>
    /// <param name="selector">an object handle (nonnegative) or an external id (negative), as the other selector opcodes take</param>
    /// <param name="percent">the percentage of the creature's hit points (a signed word)</param>
    // orig: sub_74A82 exe 0x6B6F2 (selector, percent, unused): sub_856F5 (GameWorld.EndDialogs); then while the scan cursor is below 0x140: sub_2A9C2
    // (ObjectStore.Next) gives the next handle (9999: none); a handle whose catalog kind is 2 (a combatant) takes sub_81DF1 (PowerEngine.PresentDamage:
    // target, descriptor -1, mask 0) with the low word of percent * the combat record's hit points word (+0) / 100; at the end sub_62DC1 (DeathQueue.Flush)
    // and the empty overlay-resident sub_res_1a2f1 with the third argument
    // C: the percentage and the hit points are signed words, the product is a 32-bit signed product and the quotient truncates toward zero; the damage
    // is its low 16 bits as an unsigned word
    public void Apply(int selector, short percent)
    {
        world.EndDialogs();
        var cursor = 0;
        do
        {
            var handle = world.Objects.Next(ref cursor, selector);
            if (handle != ObjectStore.NoObject && world.Objects.Entry(handle).Kind == ObjectKind.Combatant)
            {
                var record = world.CombatRecords.Combatant(world.Objects.Entry(handle).Index);
                var hitPoints = BinaryPrimitives.ReadInt16LittleEndian(record[CombatRecords.HitPoints..]);
                var damage = unchecked((ushort)(percent * hitPoints / 100));
                world.Powers.PresentDamage((short)handle, -1, 0, damage);
            }
        }
        while (cursor < ObjectStore.ActorHandles);
        world.Deaths.Flush();
    }
}
