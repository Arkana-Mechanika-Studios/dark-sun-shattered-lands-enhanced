namespace DarkSun.Core.World.Powers;

/// <summary>
/// The presentation calls of the cast (sound, projectile and impact animations, redraws, waits). Each member is one far call of the
/// original direct cast sub_7D86B, made at its place in the original's order; the null implementation does nothing and answers
/// "no object" (-1) where the original's answer steers its control flow.
/// </summary>
// orig: sub_7D86B exe 0x7511B (the far calls sub_29C5F, sub_2849C, sub_2E48A, sub_89FC8, sub_2E839, sub_284FD, sub_284BD, sub_2932F,
// sub_7DDF7, 42F2:002A, 42AB:006B, 42A3:0034); DIVERGENCE: not ported, the host supplies them
public interface IPowerPresentation : ICorePresentation
{
    /// <summary>DS:0BC9: the original runs the launch and impact animations only while it is 1.</summary>
    int Mode { get; }

    /// <summary>Plays a sound (sub_29C5F).</summary>
    void Sound(int sound);

    /// <summary>Begins an animation batch (sub_2849C).</summary>
    void BeginAnimation();

    /// <summary>Creates an animated object (sub_2E48A: image, -1, x, y, z, 5, 3); returns its handle, -1 for none.</summary>
    int CreateObject(int image, int x, int y, int z);

    /// <summary>Plays the object's animation to its end (sub_89FC8(object, 2) with sub_2E839(visibleIndex, 1, 1, 1) and sub_284FD(1)).</summary>
    void PlayObject(int handle);

    /// <summary>Starts the impact animation on a created object (42F2:002A, sub_89975: object, x, y, 4).</summary>
    void StartImpact(int handle, int x, int y);

    /// <summary>Ends an animation batch (sub_284BD(0)).</summary>
    void EndAnimation();

    /// <summary>The descriptor's effect visual (sub_7DDF7: descriptor, level, allegiance, source pixel, then the four coordinate words).</summary>
    void EffectVisual(int descriptor, int level, int allegiance, int sourceX, int sourceY, int x1, int y1, int x2, int y2);

    /// <summary>
    /// The drawing of the effect visual (sub_7F83D for style 1, else sub_7DFBA), after the engine has made the random draws and built the points
    /// of sub_7DDF7 (EffectVisualCast); the host may draw it or ignore it. Called right after <see cref="EffectVisual"/>.
    /// </summary>
    void EffectDrawn(EffectVisualDrawing drawing)
    {
    }

    /// <summary>The other visual selected by descriptor flag bit 0 (42AB:006B, sub_83617: descriptor, two coordinate words, allegiance).</summary>
    void FlagVisual(int descriptor, int x1, int y1, int allegiance);

    /// <summary>
    /// The image of the summon the flag visual creates, chosen by the engine (its random draw made) before the engine places the creature
    /// (handle 4) itself; a host need not draw anything for it.
    /// </summary>
    void FlagDrawn(int descriptor, int image, int x1, int y1, int allegiance)
    {
    }

    /// <summary>Pumps the event and animation services (sub_2932F).</summary>
    void Pump();

    /// <summary>The visual after a damage result (42A3:0034, sub_806C3: source, descriptor).</summary>
    void AfterDamage(int source, int descriptor);

    /// <summary>The "not enough points" and failed-check messages of the psionic wrapper (sub_5FCAE with DS:0612, 0626, 0645).</summary>
    void Message(int text);
}

/// <summary>The presentation that shows nothing.</summary>
// DIVERGENCE: the default
public sealed class NullPowerPresentation : IPowerPresentation
{
    public static NullPowerPresentation Instance { get; } = new();

    public int Mode => 0;

    public void Sound(int sound) { }

    public void BeginAnimation() { }

    public int CreateObject(int image, int x, int y, int z) => -1;

    public void PlayObject(int handle) { }

    public void StartImpact(int handle, int x, int y) { }

    public void EndAnimation() { }

    public void EffectVisual(int descriptor, int level, int allegiance, int sourceX, int sourceY, int x1, int y1, int x2, int y2) { }

    public void FlagVisual(int descriptor, int x1, int y1, int allegiance) { }

    public void Pump() { }

    public void AfterDamage(int source, int descriptor) { }

    public void Message(int text) { }

    public void DamageShown(short damage, short target, ushort mask) { }

    public void TargetShown(short target) { }
}
