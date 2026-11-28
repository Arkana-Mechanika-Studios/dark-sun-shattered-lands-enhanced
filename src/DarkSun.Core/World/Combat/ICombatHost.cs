namespace DarkSun.Core.World.Combat;

/// <summary>The user-interface services combat calls (the original's GUI, text, sound and music code, which is the host's).</summary>
// orig: combat call map section 5: frame pump sub_28D26, scene redraw sub_292E1/sub_284FD, menu sub_5F861, message window sub_5FCAE, sound sub_29C5F, music sub_45D1A
public interface ICombatHost
{
    /// <summary>Runs one frame of the GUI and animation (sub_28D26, sub_89FC8).</summary>
    void Pump();

    /// <summary>Plays an actor's animation to its end, <paramref name="cycles"/> times: each pass redraws (the animation pass) until the actor's
    /// flag bit 0 clears. A host without a clock pumps once.</summary>
    // orig: sub_89FC8 exe 0x82528 matched (42F2:002F)
    void Animate(int actor, int cycles) => Pump();

    /// <summary>Redraws the scene a fixed number of times (the animation pass, without waiting for the clock).</summary>
    // orig: sub_8A00B exe 0x8256B: count x sub_294E4(DS:11B8 == 1)
    void Passes(int count)
    {
    }

    /// <summary>Flies a ranged attack's missile object to its target.</summary>
    // orig: sub_89F7E exe 0x824DE -> sub_89975 exe 0x81ED5 (42F2:002A), ported as ObjectFlight and wired by the SDL host (WorldPresentation); the default does nothing
    void Missile(int missile, int target)
    {
    }

    /// <summary>Redraws the scene (sub_292E1, sub_284FD).</summary>
    void Redraw();

    /// <summary>
    /// The turn focus brought the view to an actor (the world already moved it with <see cref="CameraScroll.ScrollToActor"/> when the
    /// window did not show the actor): the host draws it.
    /// </summary>
    // orig: the drawing of the scroll sub_28F8D exe 0x1E38D (via sub_31F58)
    void CenterOn(int actor);

    /// <summary>Opens a menu over the world; returns the 1-based answer, 0 for none (sub_5F861).</summary>
    int Menu(string title, IReadOnlyList<string> options);

    /// <summary>Shows a message (sub_5FCAE).</summary>
    void Message(string text);

    /// <summary>Plays a sound effect (sub_29C5F).</summary>
    void Sound(int id);

    /// <summary>Plays music by id (sub_45D1A).</summary>
    void Music(int id);
}

/// <summary>A host that shows nothing; menus answer 0.</summary>
// DIVERGENCE: the default
public sealed class NullCombatHost : ICombatHost
{
    public static NullCombatHost Instance { get; } = new();

    public void Pump()
    {
    }

    public void Redraw()
    {
    }

    public void CenterOn(int actor)
    {
    }

    public int Menu(string title, IReadOnlyList<string> options) => 0;

    public void Message(string text)
    {
    }

    public void Sound(int id)
    {
    }

    public void Music(int id)
    {
    }
}
