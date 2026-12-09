namespace DarkSun.Core.World;

// The sprite bitmaps the per-frame update needs (see WorldUpdate).
public sealed partial class GameWorld
{
    private ActorBitmaps? _bitmaps;

    /// <summary>The sizes of the sprite bitmaps; the host supplies the game's.</summary>
    // DIVERGENCE: none until the host sets it, so no actor loads a bitmap
    public IBitmapSizes BitmapSizes { get; set; } = NoBitmapSizes.Instance;

    /// <summary>Loads actors' sprite bitmaps (their slot, frame and frame size); pass it to the actor animation binding.</summary>
    public ActorBitmaps Bitmaps => _bitmaps ??= new ActorBitmaps(Actors, () => BitmapSizes, () => Engine.Animations.Clock, () => Engine.Animations.ResourcesEnabled)
    {
        ModeSource = () => Mode,
    };
}
