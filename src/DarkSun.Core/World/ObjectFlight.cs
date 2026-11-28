using DarkSun.Core.Cinematics;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The flight of an object (an arrow, a bolt, a hurled thing) from where it is to a point of the map: the object steps along the line to the point, one point of a
/// line scaled down by a factor at a time, turned to face it, with the view following it and a frame shown for each step.
/// </summary>
/// <param name="world">the world whose actors, visible records and view the flight moves</param>
/// <param name="stepping">the animation stepping whose pass runs for the object at each step</param>
/// <param name="screen">the screen the frames are shown on</param>
/// <param name="lines">the line point generator, or null for one of the flight's own</param>
// orig: overlay 192 sub_89975 exe 0x81ED5 (symbolic TASM, read against the disassembly) and its wrapper sub_89F7E exe 0x824DE; the callees are ActorAnimations
// (sub_2F8C9, sub_30290), AnimationStepping (sub_302D9), ActorPlacer (sub_31643, sub_31840), Viewport (sub_293EF, sub_29471, sub_292E1), LinePoints (sub_18B92,
// sub_18AFE) and AreaCollectors.Angle (sub_6A688); the surfaces are IFlightScreen; tests: ObjectFlightTests, FlightScreenTests
public sealed class ObjectFlight(GameWorld world, AnimationStepping stepping, IFlightScreen screen, LinePoints? lines = null)
{
    private const int LastX = 0x7FF;
    private const int LastY = 0x61F;
    private const int BufferBytes = 0x4B0;
    private const int DirectionShift = 4;
    private const byte HiddenRecord = 0x10;
    private const byte MirroredRecord = 0x80;
    private const byte MovedFlag = 0x20;
    private const int FirstRectangle = 0;

    private readonly LinePoints _lines = lines ?? new LinePoints();
    private readonly ushort[] _buffer = new ushort[BufferBytes / 2];

    /// <summary>Flies an object to the middle of another actor's sprite.</summary>
    /// <param name="actor">the object</param>
    /// <param name="target">the actor whose sprite the object flies to</param>
    /// <param name="scale">the factor the line's points are scaled down by (a byte)</param>
    // orig: sub_89F7E exe 0x824DE (object, target, scale): the target's sprite origin (the words +3 and +5 of its record) plus half its width (+0x12) and half its height
    // (+0x13) is the point sub_89975 is given
    // C: the halves are of signed bytes, truncated towards zero; the sums are 16-bit words
    public void FlyToActor(int actor, int target, int scale)
    {
        var (originX, originY) = world.Actors.SpriteOrigin(target);
        var (width, height) = world.Actors.BitmapSize(target);
        FlyTo(actor, unchecked((short)(originX + width / 2)), unchecked((short)(originY + height / 2)), scale);
    }

    /// <summary>Flies an object to a point of the map.</summary>
    /// <param name="actor">the object</param>
    /// <param name="targetX">where it flies to (a map pixel, held to 0..2047)</param>
    /// <param name="targetY">where it flies to (a map pixel, held to 0..1567)</param>
    /// <param name="scale">the factor the line's points are scaled down by (a byte): the object moves by this many pixels a step</param>
    // orig: sub_89975 exe 0x81ED5 (object, x, y, scale): the point is held inside the map; the object's visible record is hidden (flag 0x10) and the view is brought to the
    // object (sub_293EF, redrawing) when its sprite (the origin at +3 and +5, the width +0x12 for both directions) is not in it; the line from the object's cached
    // position to the point, both divided by the scale (the start by an unsigned division, the point by a signed one), is generated into a 1200-byte buffer; the object's
    // animation is materialized and the command for the direction (the angle >> 4) selected from its animation's table; sub_284FD(1); a 65 x 65 scratch surface and a
    // window onto each page are made (any failure ends the flight at the release). Then, for each point of the line up to the sentinel 999: the object's pending flag (1)
    // is set and its animation pass (sub_302D9 with the view and index 0) runs; the object's cached position is the point times the scale and its sprite origin and
    // record follow (sub_31840); the rectangle from the pass's first update rectangle (DS:57D0) and the sprite is clipped to the screen (a rectangle with its left or top
    // beyond the screen is not shown), the object's flag 0x20 is set and the frame is shown. When nothing was shown or the sprite (width and height) is not in the view:
    // the camera goes to the point (sub_29471, no redraw), the cached position is held inside the view, placed (sub_31643), flagged 0x20, the scene drawn (sub_292E1,
    // sub_284FD(1)) and the line made again from there. The flight ends when the point just read is the point flown to, with the scene drawn once more and
    // presented, or at the sentinel, without
    // C: the scale is a byte and divides as an unsigned word; the points and rectangle edges are 16-bit words compared as signed values, except the clamps of the cached
    // position into the view, which compare as unsigned words; the point's multiply is a 16-bit multiply; the first check that the sprite is in the view uses the width
    // for both directions; the visible record's index is read afresh at each use, since the passes may move records; the mirror mark, once set, stays
    // DIVERGENCE: a scale of 0 faults in the original at the first division; it is a fatal error here. An animation slot outside the cache's table reads whatever lies
    // there in the original; the selector is 0 here
    public void FlyTo(int actor, int targetX, int targetY, int scale)
    {
        var actors = world.Actors;
        var view = world.Engine.View;
        var multiplier = (byte)scale;
        targetX = Hold((short)targetX, LastX);
        targetY = Hold((short)targetY, LastY);
        SetRecordFlags(actor, flags => (byte)(flags | HiddenRecord));
        var (originX, originY) = actors.SpriteOrigin(actor);
        if (!Within(originX, originY, actors.BitmapSize(actor).Width, actors.BitmapSize(actor).Width, view))
        {
            view.CenterOn(actor, 1);
        }
        var (points, x0, y0, x1, y1) = Line(actor, targetX, targetY, multiplier);
        var animations = world.Engine.Animations;
        animations.Materialize(actor);
        animations.SetCommand(actor, (byte)Selector(actors.Animation(actor), world.Areas.Angle(x0, y0, x1, y1) >> DirectionShift));
        screen.Present();
        if (!screen.Open())
        {
            screen.Close();
            return;
        }
        var at = 0;
        var mirrored = false;
        while (true)
        {
            actors.SetFlags(actor, (byte)(actors.Flags(actor) | ActorFlags.Pending));
            stepping.Animate(view.X, view.Y, unchecked((short)(view.X + Screen320.Width)), unchecked((short)(view.Y + Screen320.Height)), actor, FirstRectangle);
            (x0, y0) = (points[at], points[at + 1]);
            if (x0 == LinePoints.Sentinel)
            {
                screen.Close();
                return;
            }
            actors.SetCachedPosition(actor, unchecked((ushort)(x0 * multiplier)), unchecked((ushort)(y0 * multiplier)));
            var index = (ushort)actors.VisibleIndex(actor);
            world.Resolver.Visible.Set(index, world.Placer.Resync(actor, world.Resolver.Visible.Get(index)));
            var shown = Show(actor, view, ref mirrored);
            if (shown)
            {
                at += 2;
            }
            (originX, originY) = actors.SpriteOrigin(actor);
            var (width, height) = actors.BitmapSize(actor);
            if (!shown || !Within(originX, originY, width, height, view))
            {
                (points, x0, y0, x1, y1) = Reposition(actor, view, targetX, targetY, multiplier);
                at = 0;
            }
            if (x0 == x1 && y0 == y1)
            {
                view.Redraw();
                screen.Present();
                screen.Close();
                return;
            }
        }
    }

    // the point held in 0..last (a signed word compared with 0 and with last)
    private static int Hold(short value, int last) => value < 0 ? 0 : value > last ? last : value;

    // whether a sprite's origin and its extents reach into the view: not beyond the right or bottom edge, and its far corner not before the left or top edge
    private static bool Within(short originX, short originY, int extentX, int extentY, Viewport view) =>
        originX <= unchecked((short)(view.X + Screen320.Width)) && unchecked((short)(originX + extentX)) >= view.X
        && originY <= unchecked((short)(view.Y + Screen320.Height)) && unchecked((short)(originY + extentY)) >= view.Y;

    private void SetRecordFlags(int actor, Func<byte, byte> change)
    {
        var visible = world.Resolver.Visible;
        var index = (ushort)world.Actors.VisibleIndex(actor);
        var record = visible.Get(index);
        visible.Set(index, record with { Flags = change(record.Flags) });
    }

    // the line from the object's cached position to the point, each divided by the scale, made in the buffer: the points, the start and the end of the line
    private (ushort[] Points, int X0, int Y0, int X1, int Y1) Line(int actor, int targetX, int targetY, byte multiplier)
    {
        if (multiplier == 0)
        {
            throw new ScriptFatalException("The flight's scale divides by zero.");
        }
        var (cachedX, cachedY) = world.Actors.CachedPosition(actor);
        int x0 = (ushort)(cachedX / multiplier), y0 = (ushort)(cachedY / multiplier);
        int x1 = (ushort)(targetX / multiplier), y1 = (ushort)(targetY / multiplier);
        _lines.SetBuffer(_buffer, BufferBytes);
        return (_lines.Generate(x0, y0, x1, y1), x0, y0, x1, y1);
    }

    // the animation command the actor's animation names for a direction
    private ushort Selector(short slot, int direction) =>
        world.Engine.Animations.Cache is { } cache && (uint)slot < AnimationCache.Slots ? cache.Selector(slot, direction) : (ushort)0;

    // the changed rectangle of a step on the screen, and its frame; false when the rectangle lies beyond the screen's right or bottom edge
    private bool Show(int actor, Viewport view, ref bool mirrored)
    {
        var actors = world.Actors;
        var (originX, originY) = actors.SpriteOrigin(actor);
        var (width, height) = actors.BitmapSize(actor);
        var earlier = stepping.Rectangles[FirstRectangle];
        var left = unchecked((short)(Math.Min(originX, (short)earlier.X) - view.X));
        var top = unchecked((short)(Math.Min((short)earlier.Y, originY) - view.Y));
        var right = unchecked((short)(Math.Max(unchecked((short)(originX + width)), unchecked((short)(earlier.X + earlier.Width))) - view.X));
        var bottom = unchecked((short)(Math.Max(unchecked((short)(originY + height)), unchecked((short)(earlier.Y + earlier.Height))) - view.Y));
        left = Math.Max(left, (short)0);
        top = Math.Max(top, (short)0);
        if (right > Screen320.Width - 1)
        {
            right = Screen320.Width - 1;
            if (left > Screen320.Width - 1)
            {
                return false;
            }
        }
        if (bottom > Screen320.Height - 1)
        {
            bottom = Screen320.Height - 1;
            if (top > Screen320.Height - 1)
            {
                return false;
            }
        }
        actors.SetFlags(actor, (byte)(actors.Flags(actor) | MovedFlag));
        mirrored |= (world.Resolver.Visible.Get((ushort)actors.VisibleIndex(actor)).Flags & MirroredRecord) != 0;
        screen.Frame(new FlightFrame(left, top, right, bottom, actor, unchecked((short)(originX - view.X)), unchecked((short)(originY - view.Y)),
            actors.BitmapSlot(actor), actors.BitmapFrame(actor), mirrored));
        return true;
    }

    // the object has left the view: the camera goes to the point, the object is held inside the view and placed, the scene is drawn and the line made again from there
    private (ushort[] Points, int X0, int Y0, int X1, int Y1) Reposition(int actor, Viewport view, int targetX, int targetY, byte multiplier)
    {
        var actors = world.Actors;
        view.SetCamera(targetX, targetY, 0);
        var (cachedX, cachedY) = actors.CachedPosition(actor);
        cachedX = Between(cachedX, (ushort)view.X, (ushort)(view.X + Screen320.Width));
        cachedY = Between(cachedY, (ushort)view.Y, (ushort)(view.Y + Screen320.Height));
        actors.SetCachedPosition(actor, cachedX, cachedY);
        world.Placer.Place(actor, cachedX, cachedY);
        actors.SetFlags(actor, (byte)(actors.Flags(actor) | MovedFlag));
        view.Redraw();
        screen.Present();
        return Line(actor, targetX, targetY, multiplier);
    }

    // a position held between the view's edges, compared as unsigned words
    private static ushort Between(ushort position, ushort low, ushort high) => high < position ? high : position < low ? low : position;
}
