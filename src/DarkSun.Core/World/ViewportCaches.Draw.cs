namespace DarkSun.Core.World;

/// <summary>The scene-draw part of the viewport caches: builds the deferred objects of a surface's rectangle and keeps the actors' drawn mark.</summary>
public sealed partial class ViewportCaches
{
    private const byte HiddenSprite = 0x80;
    private const byte ActiveOrMoving = 0x21;
    private const byte DrawnMark = 0x08;
    private const int MaskActive = 1;
    private const int MaskStationary = 2;
    private const int MaskMark = 4;

    /// <summary>
    /// The object part of the scene draw into a surface that shows a rectangle of the map: the deferred records the rectangle reaches
    /// get their actors, and the draw mask decides which actors are drawn and keeps the "drawn" mark (actor flag 8): with mask bit 4
    /// a drawn actor gets the mark, and an active or moving actor that the mask leaves out loses it.
    /// </summary>
    /// <param name="left">the surface's origin on the map</param>
    /// <param name="top">the surface's origin on the map</param>
    /// <param name="right">the surface's last column on the map</param>
    /// <param name="bottom">the surface's last row on the map</param>
    /// <param name="mask">bit 0 draws active and moving actors, bit 1 the stationary ones, bit 2 maintains the mark</param>
    /// <returns>how many actors were built</returns>
    // orig: sub_2DBD2 exe 0x22FD2 (mechanical assembly, labels 0115..0343): for a record in range that is not hidden, the build as in
    // Acquire, then: an actor with flag 0x80 is skipped; with flags 0x21 and mask bit 0 clear the mark is cleared when mask bit 2 is set
    // and the actor is not drawn; with neither flag and mask bit 1 clear it is not drawn; a drawn actor gets the mark when mask bit 2 is set
    public int Draw(int left, int top, int right, int bottom, int mask)
    {
        var (start, end, minX, maxX) = visible.InView(left, top, right, bottom);
        var built = 0;
        for (var index = start; index < end; index++)
        {
            var owner = ActorInView(index, minX, maxX, ref built);
            if (owner == NoOwner)
            {
                continue;
            }
            var flags = actors.Flags(owner);
            if ((flags & HiddenSprite) != 0)
            {
                continue;
            }
            if ((flags & ActiveOrMoving) != 0)
            {
                if ((mask & MaskActive) == 0)
                {
                    if ((mask & MaskMark) != 0)
                    {
                        actors.SetFlags(owner, (byte)(flags & ~DrawnMark));
                    }
                    continue;
                }
            }
            else if ((mask & MaskStationary) == 0)
            {
                continue;
            }
            if ((mask & MaskMark) != 0)
            {
                actors.SetFlags(owner, (byte)(flags | DrawnMark));
            }
        }
        return built;
    }
}
