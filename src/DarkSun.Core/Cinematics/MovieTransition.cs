namespace DarkSun.Core.Cinematics;

/// <summary>
/// The transitions of the player module of the script (opcodes 0x3C..0x40): the pixel dissolve, the block dissolve, the fade of a range of palette
/// colours to one colour and the cross-fade of the whole palette to a loaded one. Each reads its operands from the script words after the script
/// position, does its work in steps and waits out its tick budget.
/// </summary>
// orig: overlay 203, the module of the player's own transitions; tests: MovieTransitionTests
public sealed class MovieTransition
{
    private readonly Movie _movie;
    private readonly ITransitionVideo _video;
    private readonly IMovieHost _host;

    /// <summary>The transitions over a player, the video they copy pixels in and the machine around it.</summary>
    public MovieTransition(Movie movie, ITransitionVideo video, IMovieHost host)
    {
        _movie = movie;
        _video = video;
        _host = host;
    }

    private ushort Operand(int index) => _movie.Operand(index);

    /// <summary>A handler that does nothing and answers 1.</summary>
    /// <returns>1</returns>
    // orig: sub_97DF4 exe 0x91414 matched (one of the four routines that share the constant-success body; opcode 0x3E); tests: MovieTransitionTests
    public static int Succeed() => 1;

    /// <summary>
    /// The pixel dissolve: copies the 320 x 200 pixels of the hidden page to the visible page one at a time in the order of a 17-bit shift register,
    /// then flips the pages and waits out the budget of the operand.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x12000A when the keyboard stops it</returns>
    // orig: sub_97990 exe 0x90FB0 asm (checked against the disassembly; sub_1C418 and sub_1C2F4 are GetPixel and PutPixel); tests: MovieTransitionTests
    // C: the register starts at 1 and each step shifts it right, folding in the taps 0x12000 when a 1 came out; the row is the register shifted
    // right by 9 as a signed word, the column its low nine bits, so a position beyond 200 rows or 320 columns takes a step and copies nothing; the
    // loop ends when the register is back at 1 or 75000 (0x124F8) pixels have been copied, which the 64000 of the screen never reach; the
    // keyboard is polled before every step; the tick count is taken at the start
    public int Dissolve()
    {
        var state = _movie.State;
        var finished = false;
        uint copied = 0;
        uint register = 1;
        state.LastTick = state.Ticks;
        var budget = Operand(1);
        while (!finished && copied < 0x124F8)
        {
            if (_movie.Poll() == 0)
            {
                return _movie.ReportError(0x12000A);
            }
            var row = (short)(register >> 9);
            var column = (short)((ushort)register & 0x1FF);
            if (row < Screen320.Height && column < Screen320.Width)
            {
                var colour = _video.GetPixel(VideoPages.Hidden, column, row);
                _video.PutPixel(VideoPages.Visible, column, row, colour);
                copied++;
            }
            register = (register & 1) != 0 ? register >> 1 ^ 0x12000 : register >> 1;
            if (register == 1)
            {
                finished = true;
            }
        }
        _movie.FlipPages();
        return _movie.FinishTimed(budget, 0x12000A);
    }

    /// <summary>
    /// The block dissolve: divides the screen into blocks of the size of the first two operands and copies them, one block at a time in the order
    /// of a 15-bit shift register, from a kept copy of the hidden page to the hidden page, flipping and copying the block to the other page after each;
    /// then shows the whole kept picture and waits out the budget of the third operand.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x13000A (the keyboard stopped it) or 0x13000C (no surface)</returns>
    // orig: sub_97ADF exe 0x910FF asm (checked against the disassembly; the block copy is sub_985AD, CopyArea); tests: MovieTransitionTests
    // C: the blocks are 320 / width columns by 200 / height rows (unsigned word divisions: an operand of 0 is a divide error); the tables of block
    // origins are the multiples of the width and of the height; the register starts at 1, folds in the taps 0x6000, takes its column from the low
    // eight bits and its row from the bits above, and a position beyond the tables takes a step and copies nothing; the loop ends when the register
    // is back at 1; the keyboard is polled before every block
    // DIVERGENCE: the tables cannot fail to allocate (the original reports 0x130005); a surface error leaves nothing to give back
    public int BlockDissolve()
    {
        var state = _movie.State;
        var finished = false;
        uint register = 1;
        state.LastTick = state.Ticks;
        var width = Operand(1);
        var height = Operand(2);
        var budget = Operand(3);
        var surface = _video.CreateSurface(new ScreenRect(0, 0, Screen320.LastColumn, Screen320.LastRow));
        if (surface == -1)
        {
            return _movie.ReportError(0x13000C);
        }
        var columns = (ushort)(Screen320.Width / width);
        var rows = (ushort)(Screen320.Height / height);
        var columnOrigin = new ushort[columns];
        var rowOrigin = new ushort[rows];
        ushort origin = 0;
        for (var i = 0; i < columns; i++)
        {
            columnOrigin[i] = origin;
            origin += width;
        }
        origin = 0;
        for (var i = 0; i < rows; i++)
        {
            rowOrigin[i] = origin;
            origin += height;
        }
        _video.CopySurface(VideoPages.Hidden, surface);
        _video.CopySurface(VideoPages.Visible, VideoPages.Hidden);
        while (!finished)
        {
            if (_movie.Poll() == 0)
            {
                _video.ReleaseSurface(surface);
                return _movie.ReportError(0x13000A);
            }
            var column = (ushort)((ushort)register & 0xFF);
            var row = (ushort)(register >> 8);
            if (column < columns && row < rows)
            {
                CopyArea(surface, VideoPages.Hidden, (short)columnOrigin[column], (short)rowOrigin[row], (short)width, (short)height);
                _movie.FlipPages();
                CopyArea(VideoPages.Visible, VideoPages.Hidden, (short)columnOrigin[column], (short)rowOrigin[row], (short)width, (short)height);
            }
            register = (register & 1) != 0 ? register >> 1 ^ 0x6000 : register >> 1;
            if (register == 1)
            {
                finished = true;
            }
        }
        _video.CopySurface(surface, VideoPages.Hidden);
        _movie.FlipPages();
        _video.ReleaseSurface(surface);
        return _movie.FinishTimed(budget, 0x12000A);
    }

    /// <summary>
    /// Copies an area from one surface to the same place on another; when the area is not inside either surface the whole surface is copied.
    /// </summary>
    /// <param name="source">the surface to copy from</param>
    /// <param name="destination">the surface to copy to</param>
    /// <param name="x">the left edge</param>
    /// <param name="y">the top edge</param>
    /// <param name="width">the width</param>
    /// <param name="height">the height</param>
    // orig: sub_985AD exe 0x91BCD matched; tests: MovieTransitionTests
    // C: the edges are x + width - 1 and y + height - 1 in 16 bits; when either sub-surface cannot be made the whole surface is copied and the one
    // that was made is not given back (the original leaks its slot)
    public void CopyArea(int source, int destination, short x, short y, short width, short height)
    {
        var area = new ScreenRect(x, y, (short)(x + width - 1), (short)(y + height - 1));
        var from = _video.CreateSubSurface(source, area);
        var to = _video.CreateSubSurface(destination, area);
        if (from == -1 || to == -1)
        {
            _video.CopySurface(source, destination);
        }
        else
        {
            _video.CopySurface(from, to);
            _video.ReleaseSurface(to);
            _video.ReleaseSurface(from);
        }
    }

    /// <summary>
    /// The palette fade: moves the colours of a range one step a pass toward a target colour (the three target values, six bits after dropping the
    /// two low bits of the operands) until all have reached it, then waits out the budget.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x15000A when the keyboard stops it</returns>
    // orig: sub_97DFC exe 0x9141C asm (checked against the disassembly; sub_1C2A7 and sub_1C28C are ReadPaletteEntry and WritePaletteEntry);
    // tests: MovieTransitionTests
    // C: operands in order: first colour, last colour, red, green, blue, budget; both colours are limited to 255 and swapped when the last is below
    // the first; a component is compared as a byte with the target as a word, so a target of 256 or more (an operand of 1024 or more) is never
    // reached and the colour counts up through the wrap until the keyboard stops it; the original's empty 1000-count delay after each colour is
    // not reproduced
    // DIVERGENCE: the buffer of the 256 colours cannot fail to allocate (the original reports 0x150005)
    public int PaletteFade()
    {
        var state = _movie.State;
        state.LastTick = state.Ticks;
        var first = Operand(1);
        var last = Operand(2);
        var red = Operand(3);
        var green = Operand(4);
        var blue = Operand(5);
        var budget = Operand(6);
        if (first > 0xFF)
        {
            first = 0xFF;
        }
        if (last > 0xFF)
        {
            last = 0xFF;
        }
        if (last < first)
        {
            (first, last) = (last, first);
        }
        red >>= 2;
        green >>= 2;
        blue >>= 2;
        var colours = ReadPalette();
        var finished = false;
        while (!finished)
        {
            if (_movie.Poll() == 0)
            {
                return _movie.ReportError(0x15000A);
            }
            for (var index = first; index <= last; index++)
            {
                colours[index * 3] = Approach(colours[index * 3], red);
                colours[index * 3 + 1] = Approach(colours[index * 3 + 1], green);
                colours[index * 3 + 2] = Approach(colours[index * 3 + 2], blue);
                _host.WritePaletteEntry(index, colours[index * 3], colours[index * 3 + 1], colours[index * 3 + 2]);
            }
            finished = true;
            for (var index = first; index <= last; index++)
            {
                if (colours[index * 3] != red || colours[index * 3 + 1] != green || colours[index * 3 + 2] != blue)
                {
                    finished = false;
                    break;
                }
            }
        }
        return _movie.FinishTimed(budget, 0x12000A);
    }

    // One step of a colour value toward a target: down when above it, up (wrapping a byte) when below.
    private static byte Approach(byte value, ushort target)
    {
        if (value == target)
        {
            return value;
        }
        return value > target ? (byte)(value - 1) : (byte)(value + 1);
    }

    // The 256 colours of the VGA palette as 768 bytes.
    private byte[] ReadPalette()
    {
        var colours = new byte[0x300];
        for (var index = 0; index < 256; index++)
        {
            var (red, green, blue) = _host.ReadPaletteEntry(index);
            colours[index * 3] = red;
            colours[index * 3 + 1] = green;
            colours[index * 3 + 2] = blue;
        }
        return colours;
    }

    /// <summary>
    /// The palette cross-fade: loads the "PAL " resource of the first operand and moves every colour of the VGA palette half way to it each pass
    /// until the palette equals it, then waits out the budget of the second operand.
    /// </summary>
    /// <returns>1, or 0 after reporting 0x37000F (no palette of 768 bytes) or 0x37000A (the keyboard stopped it)</returns>
    // orig: sub_9816D exe 0x9178D asm (checked against the disassembly; vm_resource_get is IMovieHost.ReadPalette); tests: MovieTransitionTests
    // C: a component that differs moves to the mean of itself and the target (rounded down); when that mean equals either of them it takes the
    // target, so the last step is exact; the empty 1000-count delay after each colour is not reproduced
    // DIVERGENCE: the buffer of the 256 colours cannot fail to allocate (the original reports 0x370005)
    public int PaletteCrossFade()
    {
        var state = _movie.State;
        state.LastTick = state.Ticks;
        var id = Operand(1);
        var budget = Operand(2);
        var target = _host.ReadPalette(id);
        if (target is null || target.Length != 0x300)
        {
            return _movie.ReportError(0x37000F);
        }
        var colours = ReadPalette();
        var finished = false;
        while (!finished)
        {
            if (_movie.Poll() == 0)
            {
                return _movie.ReportError(0x37000A);
            }
            for (var index = 0; index < 256; index++)
            {
                for (var component = 0; component < 3; component++)
                {
                    var at = index * 3 + component;
                    if (colours[at] != target[at])
                    {
                        var mean = (target[at] + colours[at]) >> 1;
                        colours[at] = colours[at] == mean || target[at] == mean ? target[at] : (byte)mean;
                    }
                }
                _host.WritePaletteEntry(index, colours[index * 3], colours[index * 3 + 1], colours[index * 3 + 2]);
            }
            finished = colours.AsSpan().SequenceEqual(target);
        }
        return _movie.FinishTimed(budget, 0x12000A);
    }
}
