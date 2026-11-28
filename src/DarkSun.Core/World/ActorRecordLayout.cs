namespace DarkSun.Core.World;

/// <summary>The offsets of the fields of an actor record (32 bytes, <see cref="ActorTable"/>) that the builders and the region code read and write.</summary>
// orig: the actor table DS:6694, one 32-byte record per handle; the field names are the rewrite's, from how the fields are used
public static class ActorRecordLayout
{
    /// <summary>The flag byte (see <see cref="ActorFlags"/>).</summary>
    public const int Flags = 0;

    /// <summary>The index of the actor's visible object record (word).</summary>
    public const int VisibleIndex = 1;

    /// <summary>The x of the sprite's origin in pixels (word).</summary>
    public const int SpriteX = 3;

    /// <summary>The y of the sprite's origin in pixels (word).</summary>
    public const int SpriteY = 5;

    /// <summary>The signed x anchor of the sprite: where the actor's position lies in it.</summary>
    public const int AnchorX = 7;

    /// <summary>The signed y anchor of the sprite.</summary>
    public const int AnchorY = 8;

    /// <summary>The cached x position in pixels (word).</summary>
    public const int CachedX = 9;

    /// <summary>The cached y position in pixels (word).</summary>
    public const int CachedY = 11;

    /// <summary>The height of the actor's object.</summary>
    public const int Height = 13;

    /// <summary>The state byte of the object definition the actor was made from.</summary>
    public const int State = 14;

    /// <summary>The index of the actor's bitmap slot.</summary>
    public const int BitmapIndex = 15;

    /// <summary>The frame of the bitmap the actor shows.</summary>
    public const int BitmapFrame = 17;

    /// <summary>The animation state.</summary>
    public const int AnimationState = 20;

    /// <summary>The pending animation command.</summary>
    public const int Command = 23;

    /// <summary>The bitmap resource id of the object definition.</summary>
    public const int BitmapId = 24;

    /// <summary>The game time of the last animation step.</summary>
    public const int Tick = 28;
}
