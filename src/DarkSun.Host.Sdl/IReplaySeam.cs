namespace DarkSun.Host.Sdl;

/// <summary>
/// The one seam a hidden-mode replay uses to put a recording's inputs where a player would give them, kept off the classes' own surface (explicit implementations; the test
/// projects see it through InternalsVisibleTo). <see cref="GuiSession"/> takes the message a hidden modal wait receives instead of Escape (a <c>Func&lt;GuiMessage&gt;</c>, null:
/// Escape); <see cref="WorldWindow"/> takes the answers its hidden script text receives instead of its own (an <c>ITextWindowInput</c>, null: its own).
/// </summary>
internal interface IReplaySeam<T>
{
    /// <summary>The replay's answer source, or null for the product's own behaviour.</summary>
    T? Answer { get; set; }
}
