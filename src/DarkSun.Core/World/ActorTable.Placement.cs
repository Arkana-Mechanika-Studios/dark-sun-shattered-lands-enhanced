using System.Buffers.Binary;

namespace DarkSun.Core.World;

// The actor record's cells that placing an actor reads and writes: the sprite anchor and origin.
public sealed partial class ActorTable
{
    /// <summary>The sprite anchor (+7, +8): the sprite's origin lies this far left of and above the actor's cached position.</summary>
    public (sbyte X, sbyte Y) Anchor(int actor) => ((sbyte)Record(actor)[7], (sbyte)Record(actor)[8]);

    /// <summary>Sets the sprite origin in pixels (+3, +5).</summary>
    public void SetSpriteOrigin(int actor, short x, short y)
    {
        BinaryPrimitives.WriteInt16LittleEndian(Record(actor)[3..], x);
        BinaryPrimitives.WriteInt16LittleEndian(Record(actor)[5..], y);
    }
}
