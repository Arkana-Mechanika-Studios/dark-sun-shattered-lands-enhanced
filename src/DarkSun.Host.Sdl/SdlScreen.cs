using DarkSun.Content.Graphics;
using DarkSun.Core.Cinematics;
using DarkSun.Presentation;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The VGA palette registers (the DAC): 256 colours of three 6-bit components, as the palette code of the original writes and reads them.
/// </summary>
// orig: the DAC entry routines sub_1C28C exe 0x1168C (write) and sub_1C2CF exe 0x116CF (read), the fades' and the cinematics' palette access (IFadePalette, IMovieHost.ReadPaletteEntry /
// WritePaletteEntry / WritePalette); tests: SdlScreenTests
// DIVERGENCE: the DAC keeps six bits per component, so a value is masked to 0..63 as the hardware does; the retrace wait is a host callback (none by default: the host paces itself).
internal sealed class VgaDac(Action? waitRetrace = null) : IFadePalette
{
    private readonly byte[] _colors = new byte[Palette.Size];

    /// <summary>The 768 DAC bytes (red, green, blue per colour, six bits each).</summary>
    public ReadOnlySpan<byte> Colors => _colors;

    /// <summary>Changes whenever a colour is written; the screen converts its palette again only then.</summary>
    public int Version { get; private set; }

    /// <summary>The six-bit components of a colour.</summary>
    public (byte Red, byte Green, byte Blue) Read(int index)
    {
        var at = (index & 0xFF) * 3;
        return (_colors[at], _colors[at + 1], _colors[at + 2]);
    }

    /// <summary>Sets a colour; components are taken modulo 64.</summary>
    public void Write(int index, byte red, byte green, byte blue)
    {
        var at = (index & 0xFF) * 3;
        _colors[at] = (byte)(red & 0x3F);
        _colors[at + 1] = (byte)(green & 0x3F);
        _colors[at + 2] = (byte)(blue & 0x3F);
        Version++;
    }

    /// <summary>Sets a run of colours from consecutive red, green, blue triples.</summary>
    public void WriteRange(ReadOnlySpan<byte> triples, int first, int count)
    {
        for (var k = 0; k < count && first + k < Palette.Colors; k++)
        {
            Write(first + k, triples[3 * k], triples[3 * k + 1], triples[3 * k + 2]);
        }
    }

    /// <summary>Waits for the vertical retrace.</summary>
    public void WaitRetrace() => waitRetrace?.Invoke();
}

/// <summary>
/// Presents a screen page (a 320 x 200 canvas of palette indices) through the VGA palette in an SDL window, scaled to the window as <see cref="SdlDisplay"/> scales.
/// </summary>
// orig: the visible page is the display memory of mode 13h and the palette the DAC; the host's present of the shown page stands for the page flip sub_1F014 (replaced.csv).
// The 6-bit to 8-bit expansion is the one the captures compare with (IndexedCanvas.Expand, a tool of the maintainers (not published)); tests: SdlScreenTests
// DIVERGENCE: every pixel of the page is shown, covered or not (display memory has no coverage mask; an unwritten pixel is colour index 0).
internal sealed class SdlScreen(SdlDisplay display, VgaDac dac)
{
    /// <summary>The screen's width in pixels.</summary>
    public const int Width = Screen320.Width;

    /// <summary>The screen's height in pixels.</summary>
    public const int Height = Screen320.Height;

    private readonly uint[] _argb = new uint[Width * Height];
    private readonly uint[] _table = new uint[Palette.Colors];
    private int _tableVersion = -1;

    /// <summary>The last presented screen as 0xFFRRGGBB words.</summary>
    public uint[] Argb => _argb;

    /// <summary>The 256 palette colours as 0xFFRRGGBB words (the DAC's six-bit components expanded to eight bits).</summary>
    public static void ConvertPalette(ReadOnlySpan<byte> dac, Span<uint> table)
    {
        for (var k = 0; k < Palette.Colors; k++)
        {
            table[k] = 0xFF00_0000u
                | (uint)IndexedCanvas.Expand((byte)(dac[3 * k] & 0x3F)) << 16
                | (uint)IndexedCanvas.Expand((byte)(dac[3 * k + 1] & 0x3F)) << 8
                | IndexedCanvas.Expand((byte)(dac[3 * k + 2] & 0x3F));
        }
    }

    /// <summary>The page's pixels as 0xFFRRGGBB words through a palette table (<see cref="ConvertPalette"/>).</summary>
    public static void ConvertPage(IndexedCanvas page, ReadOnlySpan<uint> table, Span<uint> argb)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Width != Width || page.Height != Height)
        {
            throw new ArgumentException($"A screen page is {Width} x {Height}.", nameof(page));
        }
        for (var i = 0; i < argb.Length; i++)
        {
            argb[i] = table[page.Pixels[i]];
        }
    }

    /// <summary>Called with every page presented, after it is shown (a replay's screen witness, ScreenWitness in the host tests); none by default.</summary>
    internal Action<IndexedCanvas>? Observer { get; set; }

    /// <summary>Converts the page through the current palette and presents it in the window.</summary>
    public void Present(IndexedCanvas page)
    {
        if (_tableVersion != dac.Version)
        {
            ConvertPalette(dac.Colors, _table);
            _tableVersion = dac.Version;
        }
        ConvertPage(page, _table, _argb);
        display.Show(_argb);
        Observer?.Invoke(page);
    }
}
