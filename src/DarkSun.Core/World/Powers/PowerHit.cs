namespace DarkSun.Core.World.Powers;

/// <summary>
/// The thirteen stack words of the per-target engine (sub_80F98 / sub_81009) except the far damage pointer, which the engine takes by
/// reference. Byte arguments occupy a word each; only their low byte is read.
/// </summary>
/// <param name="Target">word 0: the actor hit</param>
/// <param name="Source">word 1: the actor acting</param>
/// <param name="Descriptor">word 2: the descriptor index, -1 for a weapon blow (the physical damage path)</param>
/// <param name="DamageMask">word 3: the damage mask (descriptor word +26 for a direct cast)</param>
/// <param name="DamageAuxiliary">word 6: the damage roll's second output (twice the damage for a blow)</param>
/// <param name="Argument7">word 7 (byte): 0 for a direct cast; distance &gt; 1 for a blow</param>
/// <param name="Argument8">word 8: 0 for a direct cast; 4 for a flanking blow; 2 for the poison counter</param>
/// <param name="Distance">word 9: the source-to-target distance</param>
/// <param name="Argument10">word 10 (byte): 99 for a direct cast</param>
/// <param name="Level">word 11 (byte): the level</param>
/// <param name="SourceAllegiance">word 12 (byte): the source's combat allegiance</param>
/// <param name="NullDamagePointer">the damage pointer's offset word is zero (the wrapper tests the pointer, not the damage)</param>
// orig: the maintainers' notes (not published): sub_81009 reads [bp+6] target .. [bp+1Eh] allegiance
public readonly record struct PowerHit(short Target, short Source, short Descriptor, ushort DamageMask, ushort DamageAuxiliary, byte Argument7,
    short Argument8, short Distance, byte Argument10, byte Level, byte SourceAllegiance, bool NullDamagePointer = false);

/// <summary>
/// The repeat counter a cast is given by far pointer: the targeting's DS:942C, an AI routine's local, a weapon's local. The cast
/// compares it as a signed byte with the descriptor's application count.
/// </summary>
// orig: DS:942C (initialised to 0 by the targeting's begin, exe 0x84471); the maintainers' notes (not published)
public sealed class RepeatCounter
{
    public sbyte Value { get; set; }
}

/// <summary>The engine's result byte: bit 0 (1) the damage path ran, bit 1 (2) a condition or effect was applied.</summary>
// orig: [bp-7] of sub_81009, ORed by the dispatch through its near result pointer
[Flags]
public enum PowerResult : byte
{
    None = 0,
    Damage = 1,
    Effect = 2,
}
