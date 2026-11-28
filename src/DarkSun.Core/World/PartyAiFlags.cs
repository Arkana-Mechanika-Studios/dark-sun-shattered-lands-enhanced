using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>The party's four members play under the player's hand: the flag that makes a combatant act by itself is taken off them.</summary>
public static class PartyAiFlags
{
    private const byte AiControlled = 0x20;
    private const byte KeepsFlag = 0x40;

    /// <summary>
    /// Clears the AI-controlled bit of the combat record of each of the four party members, unless the record's bit 0x40 is set. A member
    /// that has no combat record with a character (the lookup fails) is left alone.
    /// </summary>
    // orig: sub_7440D exe 0x6B07D (matched C, overlay 173, far entry 4251:00D9): for the slots 0 to 3 the lookup sub_2D38F (ActorFootprint.Character
    // finds the character; the combat record is the catalog entry's index) and, when it succeeds and byte +33 has not bit 0x40, byte +33 &= 0xDF
    // DIVERGENCE: a combat record the pool does not hold is a fatal error (the lookup limits the record to below 42)
    public static void Clear(ObjectStore objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var pool = objects.Pool(ObjectKind.Combatant) ?? throw new Scripting.ScriptUnsupportedException("The Combatant pool is not loaded.");
        var stride = objects.Layout.Stride(ObjectKind.Combatant);
        for (var slot = 0; slot < PartyRoster.Size; slot++)
        {
            if (ActorFootprint.Character(objects, slot) is null)
            {
                continue;
            }
            var at = objects.Entry(slot).Index * stride + CombatRecords.Flags;
            if ((pool[at] & KeepsFlag) == 0)
            {
                pool[at] &= unchecked((byte)~AiControlled);
            }
        }
    }
}
