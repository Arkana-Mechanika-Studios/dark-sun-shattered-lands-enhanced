using DarkSun.Core.Frontend;

namespace DarkSun.Presentation;

/// <summary>The colours the interface paints with in each input mode: the GUI colour slots and the colour the font's body (colour 0x14) is shown in.</summary>
public static class InterfaceModes
{
    private const byte BodyColour = 0x14;

    // slots 7, 8, 3, 2, 0 and 1 are the same in the modes 1 to 6; slots 5, 4, 6 and 9 and the font colour are the mode's
    private static readonly (short Slot, short Colour)[] Common = [(7, 0), (8, 0x34), (3, 0x1D), (2, 0x18), (0, 0x12), (1, 0x14)];

    // mode 1..6: the colours of slots 5, 4, 6 and 9, then the font colour
    private static readonly short[][] Modes =
    [
        [0x2D, 0x4D, 0x16, 0x2F, 0x11],
        [0x13, 0x4D, 0x17, 0x10, 0x1A],
        [0xFE, 0x11, 0x11, 0x11, 0x19],
        [0x1B, 0x2F, 0x19, 0x4D, 0x11],
        [0x11, 0x4D, 0x16, 0x4D, 0x1D],
        [0x81, 0x4D, 0xBB, 0x2F, 0x96],
    ];

    /// <summary>Sets the GUI colours and the font colour for an input mode; a mode outside 0..6 changes nothing.</summary>
    /// <param name="mode">the input mode</param>
    /// <param name="colours">the GUI colour slots</param>
    /// <param name="text">the text context whose font is remapped (the UI font)</param>
    // orig: sub_29D26 exe 0x1F126 matched (mode): mode 0 sets slot 5 to 0xFE and nothing else; modes 1..6 set slots 7, 8, 3, 2, 0, 1 (0, 0x34, 0x1D, 0x18, 0x12, 0x14) and slots 5, 4, 6, 9 to the mode's colours
    // through sub_356B8 (GuiColors.Set), then gfx_remap_font_color (0x14, the mode's font colour)
    // DIVERGENCE: the remap changes the font of the given context only, as the %C handler of the text formatter does (the original changes the one FONT resource)
    // UNVERIFIED: no original case; ported from the matched C
    public static void Apply(int mode, GuiColors colours, TextContext text)
    {
        ArgumentNullException.ThrowIfNull(colours);
        ArgumentNullException.ThrowIfNull(text);
        if (mode == 0)
        {
            colours.Set(5, 0xFE);
            return;
        }
        if (mode is < 1 or > 6)
        {
            return;
        }
        foreach (var (slot, colour) in Common)
        {
            colours.Set(slot, colour);
        }
        var row = Modes[mode - 1];
        colours.Set(5, row[0]);
        colours.Set(4, row[1]);
        colours.Set(6, row[2]);
        colours.Set(9, row[3]);
        text.Font = text.Font!.Remap(BodyColour, (byte)row[4]);
    }
}
