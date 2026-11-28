namespace DarkSun.Core.Cinematics;

// The fourteen transition effects of the script (opcodes 0x50..0x5D): each shows the picture on the hidden page by uncovering it step by step over
// the picture on the visible page. They share a frame: take the delay word after the opcode, make a surface that keeps the new picture (a copy of
// the hidden page), copy the visible page over the hidden one, then step - build the shape of the uncovered area, copy the area from the kept
// surface to the hidden page and from the hidden page to the visible one (a flip between), remember the area - until the shape reaches the end of
// its range; then show the whole kept picture, give the surface back and wait out the delay in ticks.
//
// The original's buffers (the edge tables, 800 bytes each) come from the far heap and are freed on the way out; here they are objects, so the
// allocation failures (code 5 of each effect) cannot happen and the frees are the garbage collector's. Every effect has its own number for the high
// word of its error codes (0xC for a failed surface, 0xA for the keyboard stopping it).
public sealed partial class Transition
{
    private const short Step = 15;

    // the largest radius (189) of the circle iris: where it starts when it closes and where its steps stop when it opens
    private const short IrisRadius = 0xBD;

    // The vertical step that goes with a horizontal one of the same shape on the 320 x 200 screen: (step * 200) / 320 in 16 bits.
    private static short VerticalStep(int horizontalStep) => (short)((ushort)(horizontalStep * 200) / Screen320.Width);

    /// <summary>The kept surface: a copy of the hidden page, with the visible page copied over the hidden one.</summary>
    /// <returns>the handle, or -1 when no surface could be made</returns>
    private int KeepPicture()
    {
        var surface = _video.CreateSurface(new ScreenRect(0, 0, Screen320.Width - 1, Screen320.Height - 1));
        if (surface != -1)
        {
            _video.CopySurface(VideoPages.Hidden, surface);
            _video.CopySurface(VideoPages.Visible, VideoPages.Hidden);
        }
        return surface;
    }

    // The way out of an effect whose keyboard poll said stop: gives the kept surface back and reports.
    private int StopEffect(int surface, uint code)
    {
        if (surface != -1)
        {
            _video.ReleaseSurface(surface);
        }
        return Player.ReportError(code);
    }

    // The end of an effect: shows the whole kept picture, gives the kept surface back and waits out the delay.
    private int FinishEffect(int surface, ushort delay, uint stopCode)
    {
        _video.CopySurface(surface, VideoPages.Hidden);
        Player.FlipPages();
        _video.ReleaseSurface(surface);
        return Player.FinishTimed(delay, stopCode);
    }

    // The word after the opcode (the effect's delay or first parameter) and the one after it, from the script.
    private ushort Operand(int index) => Player.Operand(index);

    /// <summary>
    /// The iris that closes: the picture appears outside a circle that shrinks from radius 189 by 15 a step.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x27000A (the keyboard stopped it) or 0xFFFF000C (no surface)</returns>
    // orig: sub_93D70 exe 0x8CE80 asm (checked against the disassembly; the first entry of ovl_202); tests: TransitionEffectTests
    // C: the tick count is taken before the operand is read; the delay is the first operand word; the loop ends when the size, less the step, is no
    // longer above 0, so the last circle drawn has radius 9 and the picture is completed by the final copy; an error in the surface leaves the two
    // edge tables allocated
    public int CircleClose()
    {
        var movie = Player;
        var state = _state;
        var edges = new EdgeTable();
        var old = new EdgeTable();
        movie.State.LastTick = movie.State.Ticks;
        var delay = Operand(1);
        state.Size = IrisRadius;
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(0xFFFF000C);
        }
        while ((short)(state.Size - Step) > 0)
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, 0x27000A);
            }
            state.Size -= Step;
            BuildCircleEdge(edges);
            CopyExposedRows(surface, 0, edges, old);
            old.CopyFrom(edges);
            movie.FlipPages();
            StepClosingCircle();
        }
        return FinishEffect(surface, delay, 0x27000A);
    }

    /// <summary>
    /// The iris that opens: the picture appears inside a circle that grows from radius 0 by 15 a step to 189.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x28000A (the keyboard stopped it) or 0x28000C (no surface)</returns>
    // orig: sub_93FC8 exe 0x8D0D8 asm (checked against the disassembly); tests: TransitionEffectTests
    // C: the loop runs while the size, before the step, is below 189, so there are 13 steps and the last circle drawn has radius 195
    public int CircleOpen()
    {
        var movie = Player;
        var state = _state;
        var edges = new EdgeTable();
        var old = new EdgeTable();
        movie.State.LastTick = movie.State.Ticks;
        var delay = Operand(1);
        state.Size = 0;
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(0x28000C);
        }
        while ((short)(state.Size + Step) < (short)(Step + IrisRadius))
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, 0x28000A);
            }
            state.Size += Step;
            BuildCircleEdge(edges);
            CopyExposedRows(surface, 1, edges, old);
            old.CopyFrom(edges);
            movie.FlipPages();
            StepOpeningCircle();
        }
        return FinishEffect(surface, delay, 0x28000A);
    }

    /// <summary>
    /// The rectangle that closes: the picture appears outside a rectangle (half-width 160, half-height 100) that shrinks by 8 columns and 5 rows a
    /// step.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x29000A (the keyboard stopped it) or 0x29000C (no surface)</returns>
    // orig: sub_94226 exe 0x8D336 asm (checked against the disassembly; the two rectangles start as copies of DS:34BC and DS:34C4, four words of -1
    // in the player's DSUN.EXE); tests: TransitionEffectTests
    // C: the vertical step is 8 * 200 / 320 = 5; the tick count is taken after the two page copies; the loop ends when the half-width, less the
    // step, is no longer above 0
    public int RectangleClose()
    {
        var movie = Player;
        var old = ScreenRect.AllUnset;
        var delay = Operand(1);
        short half = 0xA0;
        short height = 0x64;
        const short stepX = 8;
        var stepY = VerticalStep(stepX);
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(0x29000C);
        }
        movie.State.LastTick = movie.State.Ticks;
        while ((short)(half - stepX) > 0)
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, 0x29000A);
            }
            half -= stepX;
            height -= stepY;
            var area = CentredArea(half, height);
            CopyExposedBands(0, surface, VideoPages.Hidden, area, old);
            movie.FlipPages();
            CopyExposedBands(0, VideoPages.Visible, VideoPages.Hidden, area, old);
            old = area;
        }
        return FinishEffect(surface, delay, 0x29000A);
    }

    /// <summary>
    /// The rectangle that opens: the picture appears inside a rectangle that grows from nothing by 8 columns and 5 rows a step to the screen's width.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x2A000A (the keyboard stopped it) or 0x2A000C (no surface)</returns>
    // orig: sub_94453 exe 0x8D563 asm (checked against the disassembly; the rectangles start as copies of DS:34CC and DS:34D4); tests: TransitionEffectTests
    // C: the loop ends when the half-width plus the step reaches the step plus 160
    public int RectangleOpen()
    {
        var movie = Player;
        var old = ScreenRect.AllUnset;
        var delay = Operand(1);
        short half = 0;
        short height = 0;
        const short stepX = 8;
        var stepY = VerticalStep(stepX);
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(0x2A000C);
        }
        movie.State.LastTick = movie.State.Ticks;
        while ((short)(half + stepX) < (short)(stepX + 0xA0))
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, 0x2A000A);
            }
            half += stepX;
            height += stepY;
            var area = CentredArea(half, height);
            CopyExposedBands(1, surface, VideoPages.Hidden, area, old);
            movie.FlipPages();
            CopyExposedBands(1, VideoPages.Visible, VideoPages.Hidden, area, old);
            old = area;
        }
        return FinishEffect(surface, delay, 0x2A000A);
    }

    // The rectangle around the screen's centre (159, 99) of a half-width and a half-height, each edge limited to the screen.
    private static ScreenRect CentredArea(short half, short height)
    {
        var left = (short)(0x9F - half);
        var top = (short)(0x63 - height);
        var right = (short)(half + 0x9F);
        var bottom = (short)(height + 0x63);
        Clamp(ref left, Screen320.LastColumn);
        Clamp(ref top, Screen320.LastRow);
        Clamp(ref right, Screen320.LastColumn);
        Clamp(ref bottom, Screen320.LastRow);
        return new ScreenRect(left, top, right, bottom);
    }

    /// <summary>
    /// The ellipse that closes: the picture appears outside an ellipse (horizontal extent 260, vertical 162) that shrinks by 15 columns and 9 rows a
    /// step.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x2B000A (the keyboard stopped it) or 0x2B000C (no surface)</returns>
    // orig: sub_94688 exe 0x8D798 asm (checked against the disassembly); tests: TransitionEffectTests
    // C: the extents are set before the edge tables are made; the vertical extent is 260 * 200 / 320 = 162 and the step 15 * 200 / 320 = 9; the
    // tick count is taken after the two page copies; an error in the surface leaves the tables allocated
    public int EllipseClose()
    {
        var movie = Player;
        var state = _state;
        var edges = new EdgeTable();
        var old = new EdgeTable();
        var delay = Operand(1);
        state.ExtentX = 0x104;
        state.ExtentY = VerticalStep(state.ExtentX);
        var stepY = VerticalStep(Step);
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(0x2B000C);
        }
        movie.State.LastTick = movie.State.Ticks;
        while ((short)(state.ExtentX - Step) > 0)
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, 0x2B000A);
            }
            state.ExtentX -= Step;
            state.ExtentY -= stepY;
            BuildIrisEdge(edges);
            CopyExposedRows(surface, 0, edges, old);
            old.CopyFrom(edges);
            movie.FlipPages();
            StepClosingEllipse();
        }
        return FinishEffect(surface, delay, 0x2B000A);
    }

    /// <summary>
    /// The ellipse that opens: the picture appears inside an ellipse that grows from nothing by 15 columns and 9 rows a step to 260 columns.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x2C000A (the keyboard stopped it) or 0x2C000C (no surface)</returns>
    // orig: sub_94917 exe 0x8DA27 asm (checked against the disassembly); tests: TransitionEffectTests
    // C: the loop runs while the extent, before the step, is below 260, so there are 18 steps and the last ellipse drawn has extent 270
    public int EllipseOpen()
    {
        var movie = Player;
        var state = _state;
        var edges = new EdgeTable();
        var old = new EdgeTable();
        var delay = Operand(1);
        state.ExtentX = 0;
        state.ExtentY = 0;
        var stepY = VerticalStep(Step);
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(0x2C000C);
        }
        movie.State.LastTick = movie.State.Ticks;
        while ((short)(state.ExtentX + Step) < (short)(Step + 0x104))
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, 0x2C000A);
            }
            state.ExtentX += Step;
            state.ExtentY += stepY;
            BuildIrisEdge(edges);
            CopyExposedRows(surface, 1, edges, old);
            old.CopyFrom(edges);
            movie.FlipPages();
            StepOpeningEllipse();
        }
        return FinishEffect(surface, delay, 0x2C000A);
    }

    /// <summary>
    /// The corner slide: the picture slides in along a line that sweeps the screen from one of the four corners (the first operand, 1 to 4).
    /// </summary>
    /// <returns>1, or 0 after reporting 0x2D000A (the keyboard stopped it) or 0x2D000C (no surface), or 0 with no report for an operand outside 1 to 4</returns>
    // orig: sub_94BA1 exe 0x8DCB1 asm (checked against the disassembly); tests: TransitionEffectTests
    // C: the operand is the first word, the delay the second; the operand 1 to 4 becomes the wipe direction 2 to 5; any other operand returns 0
    // after the surface and the page copies, with no report and the kept surface not given back; the loop runs while either extent, before the
    // step, is below 520, so the vertical one (steps of 9) decides: 58 steps
    public int CornerSlide()
    {
        var movie = Player;
        var state = _state;
        var edges = new EdgeTable();
        var old = new EdgeTable();
        var choice = Operand(1);
        var delay = Operand(2);
        state.ExtentX = 0;
        state.ExtentY = 0;
        var stepY = VerticalStep(Step);
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(0x2D000C);
        }
        if (CornerDirection(choice) is not { } direction)
        {
            return 0;
        }
        movie.State.LastTick = movie.State.Ticks;
        while ((short)(state.ExtentX + Step) < (short)(Step + 0x208) || (short)(state.ExtentY + stepY) < (short)(stepY + 0x208))
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, 0x2D000A);
            }
            state.ExtentX += Step;
            state.ExtentY += stepY;
            BuildSlideEdge(direction, edges);
            CopyExposedSpans(surface, direction, edges, old);
            old.CopyFrom(edges);
            movie.FlipPages();
            UpdateWipeRectangle(direction);
        }
        return FinishEffect(surface, delay, 0x2D000A);
    }

    /// <summary>
    /// The horizontal blinds: the picture appears in as many horizontal bands as the first operand says, each growing by one row a step until the
    /// bands meet.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x32000A (the keyboard stopped it) or 0x32000C (no surface)</returns>
    // orig: sub_94E9C exe 0x8DFAC asm (checked against the disassembly); tests: TransitionEffectTests
    // C: the kept surface is made before the tables; the table of the new edges starts with row i at (i * (200 / count), same) and the table of the old
    // edges at -1; both have count + 1 rows, the last of the new one ending at row 199 (0xC7); a count of 0 divides by zero; the loop runs while the
    // first band's bottom edge is above the second band's top edge; the tables are not freed at the end (the original leaks them)
    // DIVERGENCE: the tables are allocated at count + 1 rows, so a count of 65535 (an allocation of 0 bytes) reports the allocation failure 0x320005
    public int HorizontalBlinds() => Blinds(true);

    /// <summary>
    /// The vertical blinds: as the horizontal blinds, in vertical bands of the screen's width, each growing by three columns a step.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x33000A (the keyboard stopped it) or 0x33000C (no surface)</returns>
    // orig: sub_9513C exe 0x8E24C asm (checked against the disassembly); tests: TransitionEffectTests
    // C: as the horizontal blinds with 320 columns in place of 200 rows, the last edge 319 (0x13F), the step 3 and the band copy 0x0A
    public int VerticalBlinds() => Blinds(false);

    // The two blinds effects, which differ in the axis (rows or columns), the step, the last coordinate, the band direction and the error number.
    private int Blinds(bool horizontal)
    {
        var movie = Player;
        var errors = horizontal ? 0x320000u : 0x330000u;
        var extent = horizontal ? Screen320.Height : Screen320.Width;
        var last = (short)(extent - 1);
        short grow = horizontal ? (short)1 : (short)3;
        byte bands = horizontal ? (byte)0x0B : (byte)0x0A;
        var count = Operand(1);
        var delay = Operand(2);
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(errors | 0xC);
        }
        var rows = (ushort)(count + 1);
        if (rows == 0)
        {
            return movie.ReportError(errors | 5);
        }
        var edges = new EdgeTable(rows);
        var old = new EdgeTable(rows);
        var size = (ushort)(extent / count);
        ushort position = 0;
        for (ushort row = 0; rows > row; row++)
        {
            edges.Set(row, (short)position, (short)position);
            position += size;
            old.Set(row, -1, -1);
        }
        edges.SetRight(count, last);
        movie.State.LastTick = movie.State.Ticks;
        while (edges.Right(0) < edges.Left(1))
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, errors | 0xA);
            }
            for (ushort row = 0; rows > row; row++)
            {
                edges.Set(row, (short)(edges.Left(row) - grow), (short)(edges.Right(row) + grow));
            }
            edges.Set(0, 0, edges.Right(0));
            edges.SetRight(count, last);
            CopyBands(bands, surface, VideoPages.Hidden, edges, old, count);
            movie.FlipPages();
            CopyBands(bands, VideoPages.Visible, VideoPages.Hidden, edges, old, count);
            old.CopyFrom(edges, rows);
        }
        _video.CopySurface(surface, VideoPages.Hidden);
        movie.FlipPages();
        _video.ReleaseSurface(surface);
        return movie.FinishTimed(delay, errors | 0xA);
    }

    /// <summary>
    /// The corner rectangle: the picture appears in a rectangle that grows from one of the four corners (the first operand, 1 to 4) by 8 columns and
    /// 5 rows a step until it is as wide as the screen.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x34000A (the keyboard stopped it) or 0x34000C (no surface), or 0 with no report for an operand outside 1 to 4</returns>
    // orig: sub_953DC exe 0x8E4EC asm (checked against the disassembly; the two rectangles start as copies of DS:34DC and DS:34E4); tests: TransitionEffectTests
    // C: the operand 1 to 4 becomes the direction 2 to 5, as in the corner slide, and any other operand returns 0 after the surface and the page
    // copies, with no report and the surface not given back; the rectangle's four edges are limited to the screen before each step; the loop runs
    // while the width plus the step is below the step plus 320, the height not being looked at
    public int CornerRectangle()
    {
        var movie = Player;
        var old = ScreenRect.AllUnset;
        var choice = Operand(1);
        var delay = Operand(2);
        short width = 0;
        short height = 0;
        const short stepX = 8;
        var stepY = VerticalStep(stepX);
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(0x34000C);
        }
        if (CornerDirection(choice) is not { } direction)
        {
            return 0;
        }
        movie.State.LastTick = movie.State.Ticks;
        while ((short)(width + stepX) < (short)(stepX + Screen320.Width))
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, 0x34000A);
            }
            width += stepX;
            height += stepY;
            short left = 0;
            short top = 0;
            short right = 0;
            short bottom = 0;
            switch (direction)
            {
                case 2:
                    right = width;
                    bottom = height;
                    break;
                case 3:
                    left = (short)(Screen320.Width - width);
                    right = Screen320.LastColumn;
                    bottom = height;
                    break;
                case 4:
                    top = (short)(Screen320.Height - height);
                    right = width;
                    bottom = Screen320.LastRow;
                    break;
                case 5:
                    left = (short)(Screen320.Width - width);
                    top = (short)(Screen320.Height - height);
                    right = Screen320.LastColumn;
                    bottom = Screen320.LastRow;
                    break;
            }
            Clamp(ref left, Screen320.LastColumn);
            Clamp(ref top, Screen320.LastRow);
            Clamp(ref right, Screen320.LastColumn);
            Clamp(ref bottom, Screen320.LastRow);
            var area = new ScreenRect(left, top, right, bottom);
            CopyExposedCorner(direction, surface, VideoPages.Hidden, area, old);
            movie.FlipPages();
            CopyExposedCorner(direction, VideoPages.Visible, VideoPages.Hidden, area, old);
            old = area;
        }
        return FinishEffect(surface, delay, 0x34000A);
    }

    /// <summary>
    /// The row wipe: the picture appears from the top edge (operand 1) or the bottom edge (operand 2) downward or upward, 15 rows a step.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x2E000A (the keyboard stopped it) or 0x2E000C (no surface), or 0 with no report for an operand other than 1 and 2</returns>
    // orig: sub_956AE exe 0x8E7BE asm (checked against the disassembly); tests: TransitionEffectTests
    // C: the direction code is 6 for the top and 7 for the bottom; the first operand is the edge and the second the delay; any other edge returns 0
    // after the surface and the page copies, with no report and the surface not given back; the row is the size from the top and 200 less the size
    // from the bottom, limited to 0..200; the loop runs while the size plus the step is below the step plus 200
    public int RowWipe() => WipeFromOneEdge(0x2E0000, 6, Screen320.Height);

    /// <summary>
    /// The column wipe: as the row wipe, from the left edge (operand 1) or the right edge (operand 2), 15 columns a step.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x2F000A (the keyboard stopped it) or 0x2F000C (no surface), or 0 with no report for an operand other than 1 and 2</returns>
    // orig: sub_95891 exe 0x8E9A1 asm (checked against the disassembly); tests: TransitionEffectTests
    // C: the direction code is 8 for the left and 9 for the right, the position limited to 0..320, the loop running while the size plus the step is
    // below the step plus 320
    public int ColumnWipe() => WipeFromOneEdge(0x2F0000, 8, Screen320.Width);

    /// <summary>
    /// The rows meeting: the picture appears from the top and the bottom edges at once, 15 rows a step, until the bands have crossed 100 rows.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x30000A (the keyboard stopped it) or 0x30000C (no surface)</returns>
    // orig: sub_95A74 exe 0x8EB84 asm (checked against the disassembly); tests: TransitionEffectTests
    // C: the first operand is the delay; the loop runs while the size, before the step, is below 100, so there are 7 steps and the last positions
    // are row 105 from the top and row 95 from the bottom
    public int RowsMeet() => WipeFromBothEdges(0x300000, 6, Screen320.Height, 100);

    /// <summary>
    /// The columns meeting: as the rows meeting, from the left and the right edges, 15 columns a step, until the bands have crossed 160 columns.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x31000A (the keyboard stopped it) or 0x31000C (no surface)</returns>
    // orig: sub_95C60 exe 0x8ED70 asm (checked against the disassembly); tests: TransitionEffectTests
    // C: the loop runs while the size, before the step, is below 160, so there are 11 steps and the last positions are column 165 from the left
    // and column 155 from the right
    public int ColumnsMeet() => WipeFromBothEdges(0x310000, 8, Screen320.Width, 0xA0);

    // The row and column wipes from the edge the script chooses: the code of the top or left edge is firstCode, of the bottom or right edge
    // firstCode + 1.
    private int WipeFromOneEdge(uint errors, byte firstCode, int extent)
    {
        var movie = Player;
        var state = _state;
        var choice = Operand(1);
        var delay = Operand(2);
        state.Size = 0;
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(errors | 0xC);
        }
        byte code;
        switch (choice)
        {
            case 1: code = firstCode; break;
            case 2: code = (byte)(firstCode + 1); break;
            default: return 0;
        }
        short last = -1;
        movie.State.LastTick = movie.State.Ticks;
        while ((short)(state.Size + Step) < (short)(Step + extent))
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, errors | 0xA);
            }
            state.Size += Step;
            var position = code == firstCode ? state.Size : (short)(extent - state.Size);
            Clamp(ref position, extent);
            CopyBand(code, surface, VideoPages.Hidden, position, last);
            movie.FlipPages();
            CopyBand(code, VideoPages.Visible, VideoPages.Hidden, position, last);
            last = position;
        }
        return FinishEffect(surface, delay, errors | 0xA);
    }

    // The row and column wipes from both edges at once: the first band from the top or left edge, the second from the bottom or right edge.
    private int WipeFromBothEdges(uint errors, byte firstCode, int extent, int limit)
    {
        var movie = Player;
        var state = _state;
        var delay = Operand(1);
        state.Size = 0;
        var surface = KeepPicture();
        if (surface == -1)
        {
            return movie.ReportError(errors | 0xC);
        }
        short lastFirst = -1;
        short lastSecond = -1;
        movie.State.LastTick = movie.State.Ticks;
        while ((short)(state.Size + Step) < (short)(limit + Step))
        {
            if (movie.Poll() == 0)
            {
                return StopEffect(surface, errors | 0xA);
            }
            state.Size += Step;
            var first = state.Size;
            Clamp(ref first, extent);
            var second = (short)(extent - state.Size);
            Clamp(ref second, extent);
            CopyBand(firstCode, surface, VideoPages.Hidden, first, lastFirst);
            CopyBand((byte)(firstCode + 1), surface, VideoPages.Hidden, second, lastSecond);
            movie.FlipPages();
            CopyBand(firstCode, VideoPages.Visible, VideoPages.Hidden, first, lastFirst);
            CopyBand((byte)(firstCode + 1), VideoPages.Visible, VideoPages.Hidden, second, lastSecond);
            lastFirst = first;
            lastSecond = second;
        }
        return FinishEffect(surface, delay, errors | 0xA);
    }

    // One band copy: rows for the codes 6 and 7, columns for 8 and 9.
    private void CopyBand(byte code, int source, int destination, short position, short last)
    {
        if (code is 6 or 7)
        {
            CopyRowBand(code, source, destination, position, last);
        }
        else
        {
            CopyColumnBand(code, source, destination, position, last);
        }
    }

    /// <summary>The wipe direction (2 to 5) of a corner effect's operand (the corner, 1 to 4); null for any other operand, for which the effect draws nothing.</summary>
    private static byte? CornerDirection(int choice) => choice is >= 1 and <= 4 ? (byte)(choice + 1) : null;
}
