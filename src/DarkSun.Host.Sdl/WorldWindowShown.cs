namespace DarkSun.Host.Sdl;

internal sealed partial class WorldWindow
{
    /// <summary>
    /// The screen pixels between where the game has an actor's sprite (its place less the view's origin) and where the smooth movement shows the actor now: the speech bubbles and the object
    /// menu's place follow the shown figure. Zero when the display is not smoothed.
    /// </summary>
    // DIVERGENCE: presentation only (not in the original, which draws the game's own places). The shown place is the one DrawWorld last drew: the actor's offset from its cached position on the
    // timeline, relative to the shown (rounded) scroll origin, which itself lags the view's origin; the game's state is read, never written
    internal (int X, int Y) ShownShift(int actor)
    {
        if (_smoothing is not { } smoothing || Session is null)
        {
            return (0, 0);
        }
        var at = Session.World.Actors.CachedPosition(actor);
        var offset = smoothing.ActorOffset(actor, at.X, at.Y);
        var origin = smoothing.ViewOrigin;
        var view = Session.World.Engine.View;
        return (offset.X - (origin.X - view.X), offset.Y - (origin.Y - view.Y));
    }
}
