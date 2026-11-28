namespace DarkSun.Core.World;

// part "camera": the world's camera mover
public sealed partial class GameWorld
{
    private CameraScroll? _camera;

    /// <summary>The camera's movers: the turn focus' scroll to an actor and the walk's follow of the selected member.</summary>
    public CameraScroll Camera => _camera ??= new CameraScroll(this);
}
