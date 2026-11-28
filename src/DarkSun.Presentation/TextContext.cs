using DarkSun.Content.Graphics;

namespace DarkSun.Presentation;

/// <summary>A far pointer into a text buffer: the buffer and an offset in it.</summary>
/// <param name="Buffer">the bytes the pointer points into (null for a null pointer)</param>
/// <param name="Offset">the offset of the pointed-to byte</param>
// orig: the far pointers at +16 and +20 of the text context
public readonly record struct TextPointer(byte[]? Buffer, int Offset)
{
    /// <summary>The byte <paramref name="index"/> bytes past the pointer; 0 outside the buffer.</summary>
    // DIVERGENCE: the original reads whatever memory lies before or after the buffer; a zero ends a text, so a text that is not terminated ends at the buffer's end
    public byte At(int index)
    {
        var position = Offset + index;
        return Buffer is not null && (uint)position < (uint)Buffer.Length ? Buffer[position] : (byte)0;
    }

    /// <summary>Whether the byte <paramref name="index"/> bytes past the pointer lies inside the buffer.</summary>
    public bool Contains(int index) => Buffer is not null && (uint)(Offset + index) < (uint)Buffer.Length;
}

/// <summary>
/// A text context: the state the original's text routines draw with, a 26-byte record of the surface drawn on, the cursor, the font, the delay between
/// characters, a callback for a full surface, the text to wrap and the alignment of the wrapped lines.
/// </summary>
// orig: GfxText context, 26 bytes: surface +0, cursor x +2 and y +4, far FONT pointer +6, character delay +10, far overflow
// callback +12, source text pointer +16, output pointer +20 (the formatter's text buffer cursor), alignment +24
// UNCERTAIN: the document calls +20 "an unresolved four-byte field"; it is the cursor the formatter's buffer modes write through (exe 0x14D2C copies +16 into it, exe 0x14A12 appends at it)
public sealed class TextContext
{
    /// <summary>The surface handle the text is drawn on (+0).</summary>
    public ushort Surface { get; set; }

    /// <summary>The cursor's x in pixels (+2).</summary>
    public short X { get; set; }

    /// <summary>The cursor's y in pixels, the top of the line (+4).</summary>
    public short Y { get; set; }

    /// <summary>The font (+6).</summary>
    // DIVERGENCE: the original points at the FONT resource, so a colour remap changes the font for every context that points at it; here the remap changes the font of this context only
    public Font? Font { get; set; }

    /// <summary>The number of vertical retraces to wait after each character (+10).</summary>
    public ushort Delay { get; set; }

    /// <summary>
    /// Called when a line feed finds the surface full (+12); a zero answer abandons the line feed, any other lets it go on. Null for no callback.
    /// </summary>
    public Func<bool>? Overflow { get; set; }

    /// <summary>The text the wrapped drawing reads, and the buffer the formatter's text mode starts writing at (+16).</summary>
    public TextPointer Source { get; set; }

    /// <summary>The cursor of the formatter's text modes: where the next character is written (+20).</summary>
    public TextPointer Output { get; set; }

    /// <summary>How wrapped lines are placed (+24): a <see cref="TextAlignment"/> (only the low two bits are used).</summary>
    public ushort Alignment { get; set; }
}

/// <summary>How wrapped lines are placed: the values of <see cref="TextContext.Alignment"/>'s low two bits.</summary>
public enum TextAlignment : ushort
{
    /// <summary>Lines start at the left edge.</summary>
    Left = 0,

    /// <summary>Lines end at the right edge.</summary>
    Right = 1,

    /// <summary>Lines are centred.</summary>
    Centred = 2,

    /// <summary>Lines fill the width, the gaps between words widened.</summary>
    Justified = 3,
}
