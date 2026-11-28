namespace DarkSun.Core.Cinematics;

/// <summary>
/// The scene operations of the script (opcodes 0x79..0x7F): they load one or two "BMP " pictures and scroll them across a window of the hidden
/// page by moving the edges of sub-surfaces, a step at a time, while they flip the pages. Each reads its operands from the script words after the
/// script position and gives its surfaces back.
/// </summary>
// orig: overlay 206, exe 0x92CA0..0x95170; tests: MovieSceneTests
public sealed class MovieScene
{
    private readonly Movie _movie;
    private readonly ITransitionVideo _video;
    private readonly IMovieHost _host;

    /// <summary>The scene operations over a player, the surfaces they scroll and the machine around it.</summary>
    public MovieScene(Movie movie, ITransitionVideo video, IMovieHost host)
    {
        _movie = movie;
        _video = video;
        _host = host;
    }

    private ushort Operand(int index) => _movie.Operand(index);

    // The window of the operands first..first + 3 (left, top, right, bottom), each limited to the screen from above (a signed compare, so a word
    // with the high bit set stays negative), then the left and right, and the top and bottom, put in order.
    private (short X0, short Y0, short X1, short Y1) ReadWindow(int first)
    {
        var x0 = (short)Operand(first);
        var y0 = (short)Operand(first + 1);
        var x1 = (short)Operand(first + 2);
        var y1 = (short)Operand(first + 3);
        if (x0 > Screen320.LastColumn)
        {
            x0 = Screen320.LastColumn;
        }
        if (x1 > Screen320.LastColumn)
        {
            x1 = Screen320.LastColumn;
        }
        if (y0 > Screen320.LastRow)
        {
            y0 = Screen320.LastRow;
        }
        if (y1 > Screen320.LastRow)
        {
            y1 = Screen320.LastRow;
        }
        if (x0 > x1)
        {
            (x0, x1) = (x1, x0);
        }
        if (y0 > y1)
        {
            (y0, y1) = (y1, y0);
        }
        return (x0, y0, x1, y1);
    }

    private static ushort Limited(ushort value, int limit) => value > limit ? (ushort)limit : value;

    /// <summary>Takes an edge's overshoot off a scroll step; false when the overshoot is the whole step or more, which ends the scroll.</summary>
    // orig: the overshoot test the scroll loops repeat for each moving edge (excess >= step leaves the loop, else step -= excess)
    private static bool Trim(ref ushort step, ushort excess)
    {
        if (excess >= step)
        {
            return false;
        }
        step -= excess;
        return true;
    }

    private static ushort Divisor(ushort wanted, ushort total) => (ushort)Movie.NearestDivisor((short)wanted, (short)total);

    /// <summary>
    /// Scrolls the first picture out of a window toward its left edge while the second scrolls in from the right edge: the window's right edge
    /// moves left a step at a time.
    /// </summary>
    /// <returns>1, or 0 with no report when a picture id is 0, or 0 after reporting 0x1D000C (no surface), 0x1D0009 (no picture) or 0x1D000A (the keyboard stopped it)</returns>
    // orig: sub_99490 exe 0x92CA0 asm (checked against the disassembly; the first entry of ovl_206); tests: MovieSceneTests
    public int ScrollLeft() => Scroll(0x1D0000, vertical: false, grow: false);

    /// <summary>
    /// The mirror of <see cref="ScrollLeft"/>: the window grows from its left edge, its right edge moving right a step at a time.
    /// </summary>
    /// <returns>1, or 0 with no report when a picture id is 0, or 0 after reporting 0x1E000C, 0x1E0009 or 0x1E000A</returns>
    // orig: sub_99970 exe 0x93180 asm (checked against the disassembly); tests: MovieSceneTests
    public int ScrollRight() => Scroll(0x1E0000, vertical: false, grow: true);

    /// <summary>
    /// The vertical form of <see cref="ScrollLeft"/>: the window's bottom edge moves up a step at a time.
    /// </summary>
    /// <returns>1, or 0 with no report when a picture id is 0, or 0 after reporting 0x1F000C, 0x1F0009 or 0x1F000A</returns>
    // orig: sub_99E5C exe 0x9366C asm (checked against the disassembly); tests: MovieSceneTests
    public int ScrollUp() => Scroll(0x1F0000, vertical: true, grow: false);

    /// <summary>
    /// The vertical form of <see cref="ScrollRight"/>: the window grows from its top edge, its bottom edge moving down a step at a time.
    /// </summary>
    /// <returns>1, or 0 with no report when a picture id is 0, or 0 after reporting 0x20000C, 0x200009 or 0x20000A</returns>
    // orig: sub_9A33C exe 0x93B4C asm (checked against the disassembly); tests: MovieSceneTests
    public int ScrollDown() => Scroll(0x200000, vertical: true, grow: true);

    // The four single-window scrolls. Operands: the two picture ids, the window (left, top, right, bottom), the distance, the step and the tick budget.
    // The operation keeps three sub-surfaces: A of the hidden page, B of the hidden page and C of one of two private screen-sized surfaces; the
    // edges that move are A's far edge, B's near edge and C's near edge ("far" is right or bottom, "near" left or top).
    //   shrinking (left, up): A is the window and B the strip at its far edge; the first picture is drawn into C and into A, the second into the other
    //     private surface; A's far edge and B's near edge move toward the window's near edge and C's near edge moves away from the screen's
    //   growing (right, down): A is the strip at the window's near edge and B the window; the first picture is drawn into the first private surface
    //     and into B, the second into C (a sub-surface of the other private surface), whose near edge is then set to the window's far edge; A's far
    //     edge and B's near edge move toward the window's far edge and C's near edge toward the window's near edge
    // C: the surfaces are made, the pictures drawn and the ends of the step chain checked as the code reads; a window edge, the distance and the
    // step are 16-bit words; the step is replaced by the divisor of the distance nearest to it (a step of 0 is a divide error); the far edge of the
    // moving part is held back so it never leaves the window, by taking the excess off the step, or the scroll ends when the excess is the whole step
    // C: the original reports through the sprintf of a diagnostic after a failed picture read; the text is never read, so it is not made
    private int Scroll(uint errors, bool vertical, bool grow)
    {
        var state = _movie.State;
        var first = Operand(1);
        var second = Operand(2);
        state.LastTick = state.Ticks;
        if (first == 0 || second == 0)
        {
            return 0;
        }
        var window = ReadWindow(3);
        var extent = vertical ? Screen320.Height : Screen320.Width;
        var total = Limited(Operand(7), extent);
        var step = Limited(Operand(8), extent);
        var budget = Operand(9);
        var near = vertical ? window.Y0 : window.X0;
        var far = vertical ? window.Y1 : window.X1;
        var whole = new ScreenRect(0, 0, Screen320.LastColumn, Screen320.LastRow);
        ScreenRect areaA;
        ScreenRect areaB;
        if (grow)
        {
            areaA = vertical
                ? new ScreenRect(window.X0, window.Y0, window.X1, window.Y0)
                : new ScreenRect(window.X0, window.Y0, window.X0, window.Y1);
            areaB = new ScreenRect(window.X0, window.Y0, window.X1, window.Y1);
        }
        else
        {
            areaA = new ScreenRect(window.X0, window.Y0, window.X1, window.Y1);
            areaB = vertical
                ? new ScreenRect(window.X0, window.Y1, window.X1, window.Y1)
                : new ScreenRect(window.X1, window.Y0, window.X1, window.Y1);
        }
        short farOfA = grow ? near : far;
        short nearOfB = grow ? near : far;
        short nearOfC = 0;
        var first1 = _video.CreateSurface(whole);
        var first2 = _video.CreateSurface(whole);
        if (!vertical && (first1 == -1 || first2 == -1))
        {
            return _movie.ReportError(errors | 0xC);
        }
        var subA = _video.CreateSubSurface(VideoPages.Hidden, areaA);
        var subB = _video.CreateSubSurface(VideoPages.Hidden, areaB);
        var subC = _video.CreateSubSurface(grow ? first2 : first1, whole);
        if (subA == -1 || subB == -1 || subC == -1 || (vertical && (first1 == -1 || first2 == -1)))
        {
            return _movie.ReportError(errors | 0xC);
        }
        var picture = _host.ReadStill(first);
        if (picture is null)
        {
            return _movie.ReportError(errors | 9);
        }
        if (grow)
        {
            _host.DrawBitmap(first1, whole.Left, whole.Top, 0, picture, 0);
            _host.DrawBitmap(subB, areaB.Left, areaB.Top, 0, picture, 0);
        }
        else
        {
            _host.DrawBitmap(subC, whole.Left, whole.Top, 0, picture, 0);
            _host.DrawBitmap(subA, areaA.Left, areaA.Top, 0, picture, 0);
        }
        picture = _host.ReadStill(second);
        if (picture is null)
        {
            return _movie.ReportError(errors | 9);
        }
        if (grow)
        {
            _host.DrawBitmap(subC, whole.Left, whole.Top, 0, picture, 0);
            SetNear(subC, far, vertical);
            nearOfC = far;
        }
        else
        {
            _host.DrawBitmap(first2, 0, 0, 0, picture, 0);
        }
        step = Divisor(step, total);
        _video.CopySurface(VideoPages.Hidden, VideoPages.Visible);
        ushort progress = 0;
        while (progress < total)
        {
            if (_movie.Poll() == 0)
            {
                foreach (var surface in new[] { subC, subB, subA, first2, first1 })
                {
                    if (surface != -1)
                    {
                        _video.ReleaseSurface(surface);
                    }
                }
                return _movie.ReportError(errors | 0xA);
            }
            if (grow)
            {
                if ((short)(farOfA + step) > far && !Trim(ref step, (ushort)(farOfA + step - far)))
                {
                    break;
                }
                if ((short)(nearOfB + step) > far && !Trim(ref step, (ushort)(nearOfB + step - far)))
                {
                    break;
                }
                if ((short)(nearOfC - step) < near && !Trim(ref step, (ushort)(near - (nearOfB + step))))
                {
                    break;
                }
                farOfA += (short)step;
                nearOfB += (short)step;
                nearOfC -= (short)step;
            }
            else
            {
                if ((short)(farOfA - step) < near && !Trim(ref step, (ushort)(near - (farOfA - step))))
                {
                    break;
                }
                if ((short)(nearOfB - step) < near && !Trim(ref step, (ushort)(near - (nearOfB - step))))
                {
                    break;
                }
                if ((short)(nearOfC + step) > extent - 1 && !Trim(ref step, (ushort)(nearOfC + step - (extent + 1))))
                {
                    break;
                }
                farOfA -= (short)step;
                nearOfB -= (short)step;
                nearOfC += (short)step;
            }
            SetFar(subA, farOfA, vertical);
            SetNear(subB, nearOfB, vertical);
            SetNear(subC, nearOfC, vertical);
            if (grow)
            {
                _video.CopySurface(first1, subB);
                _video.CopySurface(subC, subA);
            }
            else
            {
                _video.CopySurface(subC, subA);
                _video.CopySurface(first2, subB);
            }
            _movie.FlipPages();
            progress += step;
        }
        foreach (var surface in new[] { subC, subB, subA, first2, first1 })
        {
            _video.ReleaseSurface(surface);
        }
        return WaitBudget(budget, errors | 0xA);
    }

    /// <summary>
    /// The layered scroll to the left: the first picture scrolls out of a window as in <see cref="ScrollLeft"/> while two further pictures, drawn
    /// side by side at the window's top, pan across it at a second step.
    /// </summary>
    /// <returns>1, or 0 with no report when one of the first two picture ids is 0, or 0 after reporting 0x21000C, 0x210009 or 0x21000A</returns>
    // orig: sub_9A828 exe 0x94038 asm (checked against the disassembly); tests: MovieSceneTests
    public int ScrollLayersLeft() => ScrollLayers(grow: false, 0x21000C, 0x210009, 0x21000A, 0x21000A);

    /// <summary>
    /// The layered scroll to the right: the mirror of <see cref="ScrollLayersLeft"/>, the window growing from its left edge while the two panning
    /// pictures move the other way.
    /// </summary>
    /// <returns>1, or 0 with no report when one of the first two picture ids is 0, or 0 after reporting 0x1E000C, 0x220009, 0x22000A or 0x1E000A</returns>
    // orig: sub_9AF67 exe 0x94777 asm (checked against the disassembly); tests: MovieSceneTests
    // C: the codes are those the original uses: the surface and the final wait report the number of the right scroll (0x1E), the picture reads and
    // the polls in the loop report 0x22
    public int ScrollLayersRight() => ScrollLayers(grow: true, 0x1E000C, 0x220009, 0x22000A, 0x1E000A);

    // The two layered scrolls. Operands: four picture ids (the first two for the window, the last two for the pan), the window (left, top, right,
    // bottom), the distance, the step, the pan step and the tick budget. The first picture is drawn into a private surface and into a part of the
    // window as the plain scrolls do, the second into a second private surface (shrinking) or into a sub-surface of it whose near edge is then set to the
    // window's far edge (growing); the pan pictures are drawn onto the window itself at moving positions after the copies.
    // C: a step of 0 does not move the window's edges (the flag below) and is replaced by the divisor 1 of the distance, so only the pan moves; the
    // pan step of the shrinking form is replaced by divisor 1 when 0, that of the growing form is not (a divide error); the checks of the chain of
    // sub-surfaces leave out the one on the window; a failed read of the third picture reports twice in the shrinking form; the surfaces are given
    // back through the common exit, so the error paths leave nothing behind, while a keyboard stop in the final wait returns at once
    private int ScrollLayers(bool grow, uint createCode, uint loadCode, uint loopStopCode, uint tailStopCode)
    {
        var state = _movie.State;
        var holdEdges = false;
        var result = 1;
        state.LastTick = state.Ticks;
        var id1 = Operand(1);
        var id2 = Operand(2);
        var id3 = Operand(3);
        var id4 = Operand(4);
        if (id1 == 0 || id2 == 0)
        {
            return 0;
        }
        var window = ReadWindow(5);
        var total = Limited(Operand(9), Screen320.Width);
        var step = Limited(Operand(10), Screen320.Width);
        var panStep = Limited(Operand(11), Screen320.Width);
        var budget = Operand(12);
        var whole = new ScreenRect(0, 0, Screen320.LastColumn, Screen320.LastRow);
        var areaA = grow
            ? new ScreenRect(window.X0, window.Y0, window.X0, window.Y1)
            : new ScreenRect(window.X0, window.Y0, window.X1, window.Y1);
        var areaB = grow
            ? new ScreenRect(window.X0, window.Y0, window.X1, window.Y1)
            : new ScreenRect(window.X1, window.Y0, window.X1, window.Y1);
        var areaWindow = new ScreenRect(window.X0, window.Y0, window.X1, window.Y1);
        var farOfA = grow ? window.X0 : window.X1;
        var nearOfB = grow ? window.X0 : window.X1;
        short nearOfC = 0;
        var layerOne = _video.CreateSurface(whole);
        var layerTwo = _video.CreateSurface(whole);
        var subWindow = _video.CreateSubSurface(VideoPages.Hidden, areaWindow);
        var subA = _video.CreateSubSurface(VideoPages.Hidden, areaA);
        var subB = _video.CreateSubSurface(VideoPages.Hidden, areaB);
        var subC = _video.CreateSubSurface(grow ? layerTwo : layerOne, whole);
        byte[]? picture;
        byte[]? panOne = null;
        byte[]? panTwo = null;
        if (subA == -1 || subB == -1 || subC == -1 || layerOne == -1 || layerTwo == -1)
        {
            result = _movie.ReportError(createCode);
        }
        else if ((picture = _host.ReadStill(id1)) is null)
        {
            result = _movie.ReportError(loadCode);
        }
        else
        {
            if (grow)
            {
                _host.DrawBitmap(layerOne, 0, 0, 0, picture, 0);
                _host.DrawBitmap(subB, areaB.Left, areaB.Top, 0, picture, 0);
            }
            else
            {
                _host.DrawBitmap(subC, whole.Left, whole.Top, 0, picture, 0);
                _host.DrawBitmap(subA, areaA.Left, areaA.Top, 0, picture, 0);
            }
            if ((picture = _host.ReadStill(id2)) is null)
            {
                result = _movie.ReportError(loadCode);
            }
            else
            {
                if (grow)
                {
                    _host.DrawBitmap(subC, whole.Left, whole.Top, 0, picture, 0);
                    _video.SetSurfaceLeft(subC, window.X1);
                    nearOfC = window.X1;
                }
                else
                {
                    _host.DrawBitmap(layerTwo, 0, 0, 0, picture, 0);
                }
                if ((panOne = _host.ReadStill(id3)) is null)
                {
                    result = _movie.ReportError(loadCode);
                    if (!grow)
                    {
                        result = _movie.ReportError(loadCode);
                    }
                }
                else if ((panTwo = _host.ReadStill(id4)) is null)
                {
                    result = _movie.ReportError(loadCode);
                }
                else
                {
                    result = RunLayers();
                }
            }
        }
        foreach (var surface in new[] { layerOne, layerTwo, subWindow, subA, subB, subC })
        {
            if (surface != -1)
            {
                _video.ReleaseSurface(surface);
            }
        }
        return result;

        // The panning loop and the final wait, once the pictures are in; answers the value the whole operation returns.
        int RunLayers()
        {
            short panOneAt = 0;
            short panTwoAt = grow ? (short)-320 : (short)Screen320.Width;
            if (step == 0)
            {
                step = Divisor(1, total);
                holdEdges = true;
            }
            else
            {
                step = Divisor(step, total);
            }
            panStep = !grow && panStep == 0 ? Divisor(1, total) : Divisor(panStep, total);
            _host.DrawBitmap(subWindow, panOneAt, window.Y0, 0, panOne!, 0);
            _video.CopySurface(VideoPages.Hidden, VideoPages.Visible);
            ushort progress = 0;
            var near = window.X0;
            var far = window.X1;
            while (progress < total)
            {
                if (_movie.Poll() == 0)
                {
                    return _movie.ReportError(loopStopCode);
                }
                if (grow)
                {
                    if ((short)(farOfA + step) > far && !Trim(ref step, (ushort)(farOfA + step - far)))
                    {
                        break;
                    }
                    if ((short)(nearOfB + step) > far && !Trim(ref step, (ushort)(nearOfB + step - far)))
                    {
                        break;
                    }
                    if ((short)(nearOfC - step) < near && !Trim(ref step, (ushort)(near - (nearOfB + step))))
                    {
                        break;
                    }
                    if (!holdEdges)
                    {
                        farOfA += (short)step;
                        nearOfB += (short)step;
                        nearOfC -= (short)step;
                    }
                }
                else
                {
                    if ((short)(farOfA - step) < near && !Trim(ref step, (ushort)(near - (farOfA - step))))
                    {
                        break;
                    }
                    if ((short)(nearOfB - step) < near && !Trim(ref step, (ushort)(near - (nearOfB - step))))
                    {
                        break;
                    }
                    if ((short)(nearOfC + step) > Screen320.LastColumn && !Trim(ref step, (ushort)(nearOfC + step - 0x141)))
                    {
                        break;
                    }
                    if (!holdEdges)
                    {
                        farOfA -= (short)step;
                        nearOfB -= (short)step;
                        nearOfC += (short)step;
                    }
                }
                _video.SetSurfaceRight(subA, farOfA);
                _video.SetSurfaceLeft(subB, nearOfB);
                _video.SetSurfaceLeft(subC, nearOfC);
                panOneAt = (short)(grow ? panOneAt + panStep : panOneAt - panStep);
                panTwoAt = (short)(grow ? panTwoAt + panStep : panTwoAt - panStep);
                if (grow)
                {
                    _video.CopySurface(layerOne, subB);
                    _video.CopySurface(subC, subA);
                }
                else
                {
                    _video.CopySurface(subC, subA);
                    _video.CopySurface(layerTwo, subB);
                }
                _host.DrawBitmap(subWindow, panOneAt, window.Y0, 0, panOne!, 0);
                _host.DrawBitmap(subWindow, panTwoAt, window.Y0, 0, panTwo!, 0);
                _movie.FlipPages();
                progress += step;
            }
            foreach (var surface in new[] { subC, subB, subA, subWindow, layerTwo, layerOne })
            {
                _video.ReleaseSurface(surface);
            }
            subC = subB = subA = subWindow = layerTwo = layerOne = -1;
            return WaitBudgetLayers();
        }

        int WaitBudgetLayers()
        {
            var passed = (ushort)(state.Ticks - state.LastTick);
            if (passed > budget)
            {
                return 1;
            }
            while (passed < budget)
            {
                if (_movie.Poll() == 0)
                {
                    _movie.ReportError(tailStopCode);
                    subC = subB = subA = subWindow = layerTwo = layerOne = -1;
                    return 0;
                }
                passed = (ushort)(state.Ticks - state.LastTick);
            }
            return 1;
        }
    }

    private void SetNear(int surface, short value, bool vertical)
    {
        if (vertical)
        {
            _video.SetSurfaceTop(surface, value);
        }
        else
        {
            _video.SetSurfaceLeft(surface, value);
        }
    }

    private void SetFar(int surface, short value, bool vertical)
    {
        if (vertical)
        {
            _video.SetSurfaceBottom(surface, value);
        }
        else
        {
            _video.SetSurfaceRight(surface, value);
        }
    }

    // The tail of the scene operations: when the ticks since the start do not exceed the budget the keyboard is polled until they do; a scene that ran
    // over its budget just ends (it does not touch the late counters, unlike the transitions).
    private int WaitBudget(ushort budget, uint stopCode)
    {
        var state = _movie.State;
        var passed = (ushort)(state.Ticks - state.LastTick);
        if (passed > budget)
        {
            return 1;
        }
        while (passed < budget)
        {
            if (_movie.Poll() == 0)
            {
                return _movie.ReportError(stopCode);
            }
            passed = (ushort)(state.Ticks - state.LastTick);
        }
        return 1;
    }
}
