using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Resting;

/// <summary>
/// The per-character spell counters rest rebuilds: for each of the five party slots, nine counts of the first kind and nine of the second (levels 1 to 9),
/// 30 bytes apart. The storage is ItemUse's spell memory (the item-use finalize debits the same cells); this class only rebuilds them.
/// </summary>
// orig: the byte table DS:4B08 + 30 * actor + level (first kind) and DS:4B11 + 30 * actor + level (second kind), levels 1..9, written by sub_6C605 exe 0x62AB5
// (matched, overlay 166) from sub_6809C exe 0x5E0AC (mechanical asm, overlay 160) and its local sub_684B2 exe 0x5E4C2
public sealed class RestCache(GameWorld world)
{
    /// <summary>The slots the cache holds.</summary>
    public const int Slots = 5;

    /// <summary>The bytes between two slots' counters.</summary>
    public const int Stride = 30;

    /// <summary>The levels a slot counts.</summary>
    public const int Levels = 9;

    private const int FirstKindAt = 0x4B08;
    private const int SecondKindAt = 0x4B11;

    /// <summary>A counter: kind 1 or 2, a slot 0..4 and a spell level 1..9.</summary>
    // orig: DS:4B08 + 30 * slot + level (kind 1), DS:4B11 + 30 * slot + level (kind 2)
    // the cells are the per-actor spell memory ItemUse owns (the item-use finalize debits them): read and written through it, not a second copy
    public byte Counter(int kind, int slot, int level) => world.ItemUse.MemoryByte(Address(kind, slot, level));

    /// <summary>Sets a counter (the use of a spell takes one off).</summary>
    public void SetCounter(int kind, int slot, int level, byte value) => world.ItemUse.SetMemoryByte(Address(kind, slot, level), value);

    private static int Address(int kind, int slot, int level)
    {
        if (kind is not (1 or 2) || (uint)slot >= Slots || level is < 1 or > Levels)
        {
            throw new ArgumentOutOfRangeException(nameof(kind), $"No counter for kind {kind}, slot {slot}, level {level}.");
        }
        return (kind == 1 ? FirstKindAt : SecondKindAt) + slot * Stride + level;
    }

    /// <summary>Rebuilds a slot's counters from its classes, levels and wisdom.</summary>
    // orig: sub_6C605 exe 0x62AB5 (matched): for a slot of 4 or less, both kinds at the nine levels; a slot above 4 changes nothing
    // C: a negative slot would write below the table in the original; the party iteration never gives one
    public void Rebuild(int slot)
    {
        if ((short)slot is > 4 or < 0 || world.CombatAi.Tables == AiTables.Empty)
        {
            return;
        }
        for (var level = 1; level <= Levels; level++)
        {
            SetCounter(1, slot, level, (byte)Count(slot, 1, level));
            SetCounter(2, slot, level, (byte)Count(slot, 2, level));
        }
    }

    /// <summary>The number of spells of a level an actor can hold for a kind (1 or 2).</summary>
    // orig: sub_6809C exe 0x5E0AC with sub_684B2 exe 0x5E4C2, ported once in the power book (AiPowerBook.SpellSlots: the class masks as the start-up
    // fills them, the DS:1164 option as PartyUnlimited)
    public int Count(int actor, int kind, int level) => world.CombatAi.Book.SpellSlots(actor, kind, level);
}
