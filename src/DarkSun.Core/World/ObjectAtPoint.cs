namespace DarkSun.Core.World;

/// <summary>
/// The object under a screen point: the visible records of the window are walked from the topmost down, and the first whose sprite
/// covers the point, down to the pixel, gives its owner.
/// </summary>
// orig: sub_30752 exe 0x25B52 (named symbolic assembly), with the window's records sub_2E373 exe 0x23773 (<see cref="VisibleObjects.InView"/>)
// and the pixel test sub_24936 exe 0x19D36 (<see cref="SpriteHit"/>); callers: the world view's click callbacks, the hover and the
// power geometry's hit test (CombatCommands.HitTest)
public sealed class ObjectAtPoint(GameWorld world, IBitmapData data)
{
    /// <summary>The answer for no object.</summary>
    public const int None = -1;

    private const byte Drawn = 0x10;
    private const byte Mirrored = 0x80;
    private const short NoBitmap = -1;
    private const short FullView = 3;
    private const int Width = Viewport.Width;
    private const int Height = Viewport.Height;

    /// <summary>
    /// The owner of the topmost visible record whose sprite covers a point, or -1. A record counts when it has an owner and lies within
    /// the window's x range, its actor is drawn (flag 0x10) and has a bitmap, and the point is inside the sprite's box. With the animation
    /// resources off, or in input mode 3, the box is enough; otherwise the bitmap must be at hand and the pixel under the point
    /// opaque (the point is mirrored across the box for a mirrored record).
    /// </summary>
    /// <param name="viewX">the window's origin</param>
    /// <param name="viewY">the window's origin</param>
    /// <param name="x">the point, in the window</param>
    /// <param name="y">the point, in the window</param>
    // orig: sub_30752 exe 0x25B52: the records between the window's first and last (DS:57CA .. DS:57C8 - 1) from the last, the x range
    // DS:574A .. DS:5746; the cache slot of the bitmap is made resident by sub_3096A (exe 0x25D6A, the host's memory)
    // C: the mirrored x replaces the argument, so a record that misses leaves the next ones the mirrored point
    // C: the box test uses the sprite's origin less the window's, the actor's height lowering the top; the width and height are signed
    // bytes, and every sum is a word
    // DIVERGENCE: with animation commands off, sub_2E373 does nothing and the walk would use the range the last call left; here
    // nothing is found. A bitmap the host cannot supply ends the walk with none, as a bitmap the original cannot make resident does
    public int Find(int viewX, int viewY, int x, int y)
    {
        var animations = world.Engine.Animations;
        if (!animations.CommandsEnabled)
        {
            return None;
        }
        var actors = world.Actors;
        var visible = world.Resolver.Visible;
        var (start, end, left, right) = visible.InView(viewX, viewY, (short)(viewX + Width), (short)(viewY + Height));
        visible.ScanCursor = (short)end;
        short pointX = (short)x, pointY = (short)y;
        for (var index = end - 1; index >= start; index--)
        {
            var record = visible.Get(index);
            if (record.Owner < 0 || (short)record.X < left || (short)record.X > right)
            {
                continue;
            }
            int actor = record.Owner;
            if ((actors.Flags(actor) & Drawn) == 0 || actors.BitmapSlot(actor) == NoBitmap)
            {
                continue;
            }
            var (width, height) = actors.BitmapSize(actor);
            var (originX, originY) = actors.SpriteOrigin(actor);
            var boxX = (short)(originX - viewX);
            var boxY = (short)(originY - viewY - actors.Z(actor));
            if (boxX > pointX || (short)(boxX + width) < pointX || boxY > pointY || (short)(boxY + height) < pointY)
            {
                continue;
            }
            if (!animations.ResourcesEnabled || world.Engine.Input.UpdateMode == FullView)
            {
                return actor;
            }
            var resource = world.Bitmaps.BitmapOf(actors.BitmapSlot(actor));
            if (resource < 0 || data.Resource(resource) is not { } bitmap)
            {
                return None;
            }
            if ((record.Flags & Mirrored) != 0)
            {
                // orig: the mirror across the middle of the box, the half width rounded toward zero
                var middle = (short)(boxX + width / 2);
                pointX = (short)(middle + (short)(middle - pointX) - 1);
            }
            if (SpriteHit.Test(bitmap, actors.BitmapFrame(actor), boxX, boxY, pointX, pointY))
            {
                return actor;
            }
        }
        return None;
    }

    /// <summary>The topmost owner under a point of the window the world's view shows, the point given as one dword (x low, y high).</summary>
    // orig: sub_25F2F exe 0x1B32F (matched C, seg 1587; its other six parameters are unused): sub_30752(DS:1178, DS:117A, point); the answer is
    // the call's, as the compiled function leaves it in AX
    public int FindInView(int point)
    {
        var view = world.Engine.View;
        return Find(view.X, view.Y, (short)point, (short)(point >> 16));
    }
}
