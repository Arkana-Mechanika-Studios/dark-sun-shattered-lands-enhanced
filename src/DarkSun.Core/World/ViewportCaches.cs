namespace DarkSun.Core.World;

/// <summary>
/// The static objects a newly exposed part of the map brings into existence. A visible record whose owner is negative is a static
/// object that is still only a template; the first time the scene routine draws it inside the view it builds the object's actor
/// (the "static-object cache"), takes a handle from the actors' free list and stores the handle in the record. The camera service
/// redraws the whole 320 x 200 window, so every such record in the window is built.
/// </summary>
// orig: the draw loop of sub_2DBD2 exe 0x22FD2 (named mechanical assembly, labels 01F0..0294): for a record in the window that is not
// hidden and has a negative owner it calls sub_2F087(-owner, index, -1, flags & 7, 7) and, on success, stores the handle in the record
// and the template in the actor; the maintainers' notes (not published); an actor without a bitmap slot gets its bitmap
// prepared by the same loop through sub_30AFF (ActorBitmaps.Prepare; the slot numbers follow ActorBitmaps, not the original cache)
// tests: TravelRmapTests, TravelRmapReplayTests
public sealed partial class ViewportCaches(ActorBuilder builder, VisibleObjects visible, ActorTable actors, IActorBitmaps bitmaps)
{
    private const byte HiddenFlag = 0x10;
    private const int ClassMask = 7;
    private const int BuildFlags = 7;
    private const int NoHandle = -1;
    private const byte AlternateBitmapFlag = 4;

    /// <summary>
    /// Builds the actor of every deferred record the window shows, in the records' order. A record outside the window's x range
    /// (65 pixels beyond its sides), a hidden record and a record whose build fails stay as they were.
    /// </summary>
    /// <param name="viewX">the window's origin x</param>
    /// <param name="viewY">the window's origin y</param>
    /// <returns>how many actors were built</returns>
    // orig: sub_2DBD2 exe 0x22FD2 with the screen surface (right 319, bottom 199)
    // C: the record range is sub_2E373 exe 0x23773 (matched): the records from the first whose y is above the window's top less 64 to
    // the first whose y less 64 is below the bottom plus 64; the x compares are signed words
    public int Acquire(int viewX, int viewY)
    {
        var (start, end, left, right) = visible.InView(viewX, viewY, viewX + Viewport.Width - 1, viewY + Viewport.Height - 1);
        var built = 0;
        for (var index = start; index < end; index++)
        {
            ActorInView(index, left, right, ref built);
        }
        return built;
    }

    private const int NoOwner = -1;

    // the first part both passes share, for the visible record at the index: nothing (NoOwner) when it is outside the columns or hidden, or its owner is
    // not an actor and cannot be built; otherwise the owner's actor (built now when the record is still deferred, counted in built), with its bitmap prepared
    private int ActorInView(int index, int left, int right, ref int built)
    {
        var record = visible.Get(index);
        if ((short)record.X < left || (short)record.X >= right || (record.Flags & HiddenFlag) != 0)
        {
            return NoOwner;
        }
        var owner = (int)record.Owner;
        if (owner < 0)
        {
            owner = builder.Build(-owner, index, NoHandle, record.Flags & ClassMask, BuildFlags);
            if ((short)owner < 0)
            {
                return NoOwner;
            }
            built++;
        }
        else if (owner >= ActorTable.Capacity)
        {
            return NoOwner;
        }
        // orig: an actor whose bitmap slot is -1 gets its bitmap prepared by the draw (sub_30AFF(actor, 0, flags & 4))
        if (actors.BitmapSlot(owner) == -1)
        {
            bitmaps.Prepare(owner, false, actors.Flags(owner) & AlternateBitmapFlag);
        }
        return owner;
    }
}
