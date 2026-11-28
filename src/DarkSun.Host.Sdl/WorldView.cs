using DarkSun.Content.Graphics;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Presentation;

namespace DarkSun.Host.Sdl;

/// <summary>What the host needs of the world's drawing: the 320 x 200 view, its palette, and the object under a screen point.</summary>
/// <remarks>The game's own drawing is <c>WorldRenderer</c> (DarkSun.Presentation); the target is the GUI session's page (<see cref="GuiSession"/>).</remarks>
internal interface IWorldView
{
    Palette Palette { get; }

    /// <summary>Draws the view whose top-left corner is (viewX, viewY) onto a 320 x 200 canvas (the session's page).</summary>
    void Draw(IndexedCanvas target, GameWorld world, int viewX, int viewY);

    /// <summary>The actor handle under a screen point, or null.</summary>
    int? ObjectAt(GameWorld world, int viewX, int viewY, int screenX, int screenY);

    /// <summary>The picture an actor is drawn with at a frame (the effect objects and flying things the presentation draws).</summary>
    IndexedImage? Sprite(ActorTable actors, int actor, int frame);
}

/// <summary>The game's drawing: <see cref="WorldRenderer"/> over the region, GPLDATA.GFF, SEGOBJEX.GFF and RESOURCE.GFF.</summary>
internal sealed class RendererWorldView(WorldRenderer renderer) : IWorldView
{
    public Palette Palette => renderer.Palette;

    public void Draw(IndexedCanvas target, GameWorld world, int viewX, int viewY) => renderer.Draw(target, world, viewX, viewY);

    /// <summary>Draws with the actors displaced by the display's interpolation (<see cref="WorldRenderer.ActorOffset"/>) for this one drawing.</summary>
    public void Draw(IndexedCanvas target, GameWorld world, int viewX, int viewY, Func<int, (int X, int Y)> actorOffset)
    {
        renderer.ActorOffset = actorOffset;
        try
        {
            renderer.Draw(target, world, viewX, viewY);
        }
        finally
        {
            renderer.ActorOffset = null;
        }
    }

    public int? ObjectAt(GameWorld world, int viewX, int viewY, int screenX, int screenY) =>
        renderer.ObjectAt(world, viewX, viewY, screenX, screenY);

    public IndexedImage? Sprite(ActorTable actors, int actor, int frame) => renderer.Sprite(actors, actor, frame);
}
