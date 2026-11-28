namespace DarkSun.Core.World;

// The end of the scene: the program's exit and the title's return give the scene's resources back and leave the scene mode at none.
public sealed partial class GameWorld
{
    /// <summary>
    /// Tears the scene down: nothing happens when there is none (the scene mode is 0). Otherwise the animation resources are given up, the scroll
    /// buffers are gone, the world is disabled and the scene mode is 0.
    /// </summary>
    // orig: sub_27EA1 exe 0x1D2A1 (matched C): when DS:0BC9 is not 0, the panel surfaces DS:1170 and DS:1172 (sub_2D205), the region file's chunk
    // (sub_348B2) and the far block DS:b12b16 (sub_3FB3C), sub_8A106 (CombatBackground.Release), sub_3575A(0) (GuiDispatcher.SetSceneCallback), DS:0BB6 = 0,
    // sub_79C49(0), the window DS:38BB:0000 closed (sub_6BC8F, then 0), the cursor bitmaps (sub_6C365), sub_2E0E8 (ActorAnimations.Release, DS:1F82 = 0),
    // sub_319A7 (the scroll buffers' surface and block, and DS:2F44 = 0 when it was 1) and DS:0BC9 = 0
    // DIVERGENCE: the surfaces, far blocks, window, cursor bitmaps and callbacks are the host's and .NET's to release (replaced.csv); the callback of the
    // GUI dispatcher is not held by the world
    public void TearDownScene()
    {
        if (SceneMode == SceneModes.None)
        {
            return;
        }
        Engine.Animations.Release(Resolver.Visible);
        WorldEnabled = false;
        Camera.Buffers = false;
        SceneMode = SceneModes.None;
    }
}
