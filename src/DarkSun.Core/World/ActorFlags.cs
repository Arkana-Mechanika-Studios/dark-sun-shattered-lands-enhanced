namespace DarkSun.Core.World;

/// <summary>The bits of an actor record's flag byte (<see cref="ActorTable.Flags"/>) that the rules read and set.</summary>
// orig: the byte at +0 of the actor record (DS:6694 + 32 * actor); UNCERTAIN: the other bits are not traced (0x40 is a toggle state)
public static class ActorFlags
{
    /// <summary>An animation update is pending: the animation pass steps the actor.</summary>
    public const byte Pending = 0x01;

    /// <summary>The actor draws its alternate image set.</summary>
    public const byte Alternate = 0x04;

    /// <summary>The actor is walking a step.</summary>
    public const byte Moving = 0x20;

    /// <summary>The actor is hidden (the animation pass and the walks skip it).</summary>
    public const byte Hidden = 0x80;
}
