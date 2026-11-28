namespace DarkSun.Core.World;

/// <summary>The values of <see cref="GameWorld.SceneMode"/>: whether the scene runs, or why it does not.</summary>
// orig: word DS:0BC9 (sub_27B2A, sub_27CC9, the region change)
public static class SceneModes
{
    /// <summary>No scene: suspending does nothing.</summary>
    public const short None = 0;

    /// <summary>The scene runs.</summary>
    public const short Running = 1;

    /// <summary>A dialog suspended the scene.</summary>
    public const short Suspended = 2;

    /// <summary>The scene is being restored after a dialog.</summary>
    public const short Resuming = 3;

    /// <summary>A region change suspended the scene while the new region loads.</summary>
    public const short RegionChange = 4;
}
