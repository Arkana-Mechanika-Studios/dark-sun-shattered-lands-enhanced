namespace DarkSun.Core.World;

/// <summary>
/// An object placed in a region (an ETAB record): position, a vertical offset, flags and the object number.
/// UNCERTAIN: field meanings are inferred from the rendered scenes, not from the drawing code: drawn at (X, Y - YOffset), flag bit 7 mirrors it, and a negative object
/// number -N names object definition N (the GPL negative object-id encoding).
/// </summary>
public readonly record struct Placement(short X, short Y, sbyte YOffset, byte Flags, short ObjectNumber)
{
    public const byte MirroredFlag = 0x80;

    public bool Mirrored => (Flags & MirroredFlag) != 0;

    /// <summary>The object definition the placement names (OJFF id), or null when the number is not negative.</summary>
    public int? ObjectId => ObjectNumber < 0 ? -ObjectNumber : null;
}
