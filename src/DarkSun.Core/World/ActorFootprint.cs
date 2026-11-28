using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// The tiles an actor blocks around its position: a combatant's character record holds a size byte (width in its low three
/// bits, depth above them), and the actor covers that many tiles to each side of its tile and that many above it. Anything
/// that is not a combatant of a character covers its own tile only.
/// </summary>
// orig: actor_footprint sub_2CB54 exe 0x21F54 matched, with the combatant lookup sub_2D38F exe 0x2278F matched; the results are the
// words DS:1650 (half width) and DS:1652 (depth) when sub_2CB3E exe 0x21F3E asks
public static class ActorFootprint
{
    private const int CombatantLimit = 0x2A;
    private const int CharacterLimit = 0x11;
    private const int SizeOffset = 61;

    /// <summary>The size byte of an actor's character, or null for an actor that has none.</summary>
    // orig: sub_2CB54: v2 = character record +61 when sub_2D38F finds a character
    public static byte? SizeByte(ObjectStore objects, int actor)
    {
        ArgumentNullException.ThrowIfNull(objects);
        return Character(objects, actor) is { } character
            ? objects.Pool(ObjectKind.Character)![character * objects.Layout.Stride(ObjectKind.Character) + SizeOffset]
            : null;
    }

    /// <summary>The size byte of an actor's character as a signed char (0 for any actor that has none).</summary>
    public static int Size(ObjectStore objects, int actor) => SizeByte(objects, actor) is { } size ? (sbyte)size : 0;

    /// <summary>The half width (tiles to each side) and the depth (tiles above) an actor covers.</summary>
    // C: the size is a signed char: the width is its low three bits and the depth is the size divided by eight, toward zero
    public static (int Half, int Depth) Of(ObjectStore objects, int actor)
    {
        var size = Size(objects, actor);
        return (size & 7, size / 8);
    }

    /// <summary>The character record of a combatant actor: its combat record's reference when below 17.</summary>
    // orig: sub_2D38F exe 0x2278F: catalog kind 2, record below 42 (unsigned), the combat record's +4 below 17 (unsigned)
    // DIVERGENCE: a handle past the catalog (9999, "no object": the active actor DS:4979 holds it between the end of a fight and the party's return) reads the data segment past the 0x624
    // catalog bytes in the original (3972:8163 for 9999, a zeroed region of the executable's image, so the kind byte is not 2: no character); here it is "no character" without a read
    public static int? Character(ObjectStore objects, int actor)
    {
        if ((uint)actor >= (uint)objects.Count)
        {
            return null;
        }
        var (kind, index) = objects.Entry(actor);
        if (kind != ObjectKind.Combatant || (ushort)index >= CombatantLimit)
        {
            return null;
        }
        var combat = objects.Pool(ObjectKind.Combatant) ?? throw new Scripting.ScriptUnsupportedException("The Combatant pool is not loaded.");
        var character = BinaryPrimitives.ReadUInt16LittleEndian(
            combat.AsSpan(index * objects.Layout.Stride(ObjectKind.Combatant) + CombatRecords.CharacterIndex));
        return character < CharacterLimit ? character : null;
    }

    /// <summary>Whether the actor is a combatant (a party member or creature): the actors that occupy map cells.</summary>
    // orig: the catalog kind test of sub_2CA68 / sub_2CAE9 (kind byte at 3972:0C36 + handle * 3 equals 2)
    // DIVERGENCE: a handle past the catalog is no combatant (the original reads past the catalog; see Character)
    public static bool IsCombatant(ObjectStore objects, int actor) => (uint)actor < (uint)objects.Count && objects.Entry(actor).Kind == ObjectKind.Combatant;
}
