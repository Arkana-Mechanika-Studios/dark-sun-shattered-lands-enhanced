using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// The script opcode DamageObject: every object a selector names takes a fixed amount of damage.
/// </summary>
// orig: sub_749EA exe 0x6B65A (overlay 173, matched C; reached from the opcode handler sub_15048 through sub_1505A (0) and sub_15136, whose stub calls
// the overlay function; the opcode table entry 0x2D is ScriptMachine.Damage); tests: ScriptDamageTests
public sealed class ScriptDamage(GameWorld world)
{
    /// <summary>
    /// Ends any open dialog, then hits each object the selector names with the damage, flushes the deaths, and outside combat resets the party and
    /// selects the selected member again when it is in condition.
    /// </summary>
    /// <param name="selector">an object handle (nonnegative) or an external id (negative), as the other selector opcodes take</param>
    /// <param name="damage">the damage, an unsigned word as the power engine takes it</param>
    // orig: sub_749EA exe 0x6B65A (selector, damage, unused): sub_856F5 (GameWorld.EndDialogs); then while the scan cursor is below 0x140: sub_2A9C2
    // (ObjectStore.Next) gives the next handle (9999: none) and any other handle takes sub_81DF1 (PowerEngine.PresentDamage: target, descriptor -1,
    // mask 0, damage); then sub_62DC1 (DeathQueue.Flush); then, outside combat (the mode word, name slot 0x20, is 0), the selected member is read, sub_64340
    // (CombatEnd.ResetParty) runs and, when that member's status byte is 1, sub_28850 (CombatEnd.SelectMember) selects it with a redraw; the
    // overlay-resident sub_res_1a2f1 closes with the third argument and does nothing
    // C: unlike DamagePercent (PercentDamage) there is no test of the catalog kind, so a handle of any kind is presented; the last block repeats the end
    // of sub_62DC1, so the party is reset and the member selected twice outside combat
    public void Apply(int selector, ushort damage)
    {
        world.EndDialogs();
        var cursor = 0;
        do
        {
            var handle = world.Objects.Next(ref cursor, selector);
            if (handle != ObjectStore.NoObject)
            {
                world.Powers.PresentDamage((short)handle, -1, 0, damage);
            }
        }
        while (cursor < ObjectStore.ActorHandles);
        world.Deaths.Flush();
        if (!world.Registers.InCombat)
        {
            var selected = world.Registers.SelectedActor;
            world.Flow.End.ResetParty();
            if (world.CombatRecords.CombatantOf(selected)[CombatRecords.Status] == (byte)Combat.CombatStatus.Okay)
            {
                world.Flow.End.SelectMember(selected, true);
            }
        }
    }
}
