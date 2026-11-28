namespace DarkSun.Core.Cinematics;

// The still pictures of the script: bitmap containers loaded into one of five slots, drawn onto the hidden page and given back. Each operation
// ends by waiting out two ticks since it began.
public sealed partial class Movie
{
    /// <summary>
    /// The load-still operation: loads the "BMP " resource of the second operand into the slot of the first, then waits out the two ticks.
    /// </summary>
    /// <returns>1, or 0 after reporting 0xD0008 (slot 5 or more), 0xD000E (slot in use), 0xD0009 (no such picture) or 0xD000A (the keyboard stopped it)</returns>
    // orig: sub_938D0 exe 0x8C970 matched (ovl_201's first entry; the resource read is vm_resource_read, IMovieHost.ReadStill); tests: MovieOperationsTests
    // C: the first poll comes before the tick count is looked at; with more than two ticks gone the late flag is set and the surplus added to the
    // still-late count; with fewer the keyboard is polled until two have passed. A stop in the wait loop reports 0xD000A like the first poll
    // DIVERGENCE: the read cannot fail for lack of memory; only a missing picture reports 0xD0009
    public int LoadStill()
    {
        var state = _state;
        state.LastTick = state.Ticks;
        var slot = Operand(1);
        var id = Operand(2);
        if (slot >= MovieState.StillSlots)
        {
            return ReportError(0xD0008);
        }
        if (state.Stills[slot] is not null)
        {
            return ReportError(0xD000E);
        }
        var picture = _host.ReadStill(id);
        if (picture is null)
        {
            return ReportError(0xD0009);
        }
        state.Stills[slot] = picture;
        return FinishStill(0xD000A, 0xD000A);
    }

    /// <summary>
    /// The release-still operation: gives the picture of the slot of the first operand back (when there is one), then waits out the two ticks.
    /// </summary>
    /// <returns>1, or 0 after reporting 0xE0008 (slot 5 or more) or 0xE000A (the keyboard stopped it at the first poll) or 0xD000A (in the wait loop)</returns>
    // orig: sub_939D5 exe 0x8CA75 matched (the member of ovl_201 after the load); tests: MovieOperationsTests
    // C: the wait loop reports 0xD000A, the load operation's code: the original passes the wrong routine number there (the two call sites differ in
    // the second argument of the error hook: 0xE and 0xD)
    public int ReleaseStill()
    {
        var state = _state;
        state.LastTick = state.Ticks;
        var slot = Operand(1);
        if (slot >= MovieState.StillSlots)
        {
            return ReportError(0xE0008);
        }
        state.Stills[slot] = null;
        return FinishStill(0xE000A, 0xD000A);
    }

    /// <summary>
    /// The draw-still operation: draws frame 0 of the picture of the slot of the first operand onto the hidden page at the position of the second and
    /// third operands, then waits out the two ticks.
    /// </summary>
    /// <returns>1, or 0 after reporting 0xF0008 (slot 5 or more), 0xF000B (no picture in the slot), 0xF000A (the keyboard stopped it at the first poll) or 0xD000A (in the wait loop)</returns>
    // orig: sub_93AA8 exe 0x8CB48 matched (the member of ovl_201 after the release; gfx_draw_bitmap_checked is IMovieHost.DrawBitmap); tests: MovieOperationsTests
    // C: the coordinates are signed words; the wait loop reports 0xD000A as the release operation does
    public int DrawStill()
    {
        var state = _state;
        state.LastTick = state.Ticks;
        var slot = Operand(1);
        var x = (short)Operand(2);
        var y = (short)Operand(3);
        if (slot >= MovieState.StillSlots)
        {
            return ReportError(0xF0008);
        }
        if (state.Stills[slot] is not { } picture)
        {
            return ReportError(0xF000B);
        }
        _host.DrawBitmap(VideoPages.Hidden, x, y, 0, picture, 0);
        return FinishStill(0xF000A, 0xD000A);
    }

    // The wait the three still operations end with: one poll first, then the ticks since the operation began are compared with 2.
    private int FinishStill(uint firstStopCode, uint loopStopCode)
    {
        var state = _state;
        if (Poll() == 0)
        {
            return ReportError(firstStopCode);
        }
        var passed = (ushort)(state.Ticks - state.LastTick);
        if (passed > 2)
        {
            state.Late = true;
            state.StillLateTicks += (ushort)(passed - 2);
            return 1;
        }
        while (passed < 2)
        {
            if (Poll() == 0)
            {
                return ReportError(loopStopCode);
            }
            passed = (ushort)(state.Ticks - state.LastTick);
        }
        return 1;
    }
}
