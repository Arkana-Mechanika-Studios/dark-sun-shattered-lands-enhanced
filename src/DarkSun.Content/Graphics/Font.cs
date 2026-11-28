using System.Buffers.Binary;
using DarkSun.Content.Gff;

namespace DarkSun.Content.Graphics;

/// <summary>One glyph: its width and width x height palette indices, row by row.</summary>
public sealed record Glyph(int Width, byte[] Pixels);

/// <summary>
/// A FONT resource (RESOURCE.GFF FONT/100): glyph count, height, background colour, remap count, a 256-entry colour
/// map, u16 glyph offsets at 0x108 relative to the resource start, and the glyphs (u16 width, then width x height
/// palette indices). the maintainers' notes (not published) ("Font and text") describes it.
/// </summary>
// orig: the UI font FONT/100, loaded at exe 0x2A803 (sub_3531B exe 0x2A71B asm); the height word at +2 is read by sub_38473 exe 0x2D873 matched; tests: FontTests
public sealed record Font(int Height, ushort BackgroundColor, int RemapCount, byte[] ColorMap, IReadOnlyList<Glyph> Glyphs)
{
    /// <summary>
    /// The FONT resource as loaded (null for a font built from its typed parts, whose resource <see cref="Resource"/> lays out the way the loader
    /// found it): the bytes the unchecked glyph lookup reads past the glyph table.
    /// </summary>
    public byte[]? Image { get; init; }

    /// <summary>
    /// The bytes past the record the unchecked glyph lookup can reach (see <see cref="FontNeighbourhood"/>): the game's FONT/100 and the authored test fonts
    /// are the same record type with the same explicit neighbourhood; only the data differs.
    /// </summary>
    public FontNeighbourhood Neighbourhood { get; init; } = FontNeighbourhood.Unknown;

    public static readonly GffTag FontType = GffTag.Parse("FONT");
    public const int UiFontId = 100;
    public const int ColorMapSize = 256;
    private const int GlyphTable = 0x108;

    /// <summary>A mapped colour of FF is transparent once any entry is remapped.</summary>
    public const byte Transparent = 0xFF;

    public static Font Read(ReadOnlySpan<byte> resource)
    {
        if (resource.Length < GlyphTable)
        {
            throw new InvalidDataException("A font has at least its 264-byte header.");
        }
        var count = BinaryPrimitives.ReadUInt16LittleEndian(resource);
        var height = BinaryPrimitives.ReadUInt16LittleEndian(resource[2..]);
        if (GlyphTable + 2 * count > resource.Length)
        {
            throw new InvalidDataException($"The table of {count} glyphs does not fit the font.");
        }
        var glyphs = new Glyph[count];
        for (var c = 0; c < count; c++)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(resource[(GlyphTable + 2 * c)..]);
            if (offset + 2 > resource.Length)
            {
                throw new InvalidDataException($"Glyph {c} starts outside the font.");
            }
            int width = BinaryPrimitives.ReadUInt16LittleEndian(resource[offset..]);
            if (offset + 2 + width * height > resource.Length)
            {
                throw new InvalidDataException($"Glyph {c} ends outside the font.");
            }
            glyphs[c] = new Glyph(width, resource.Slice(offset + 2, width * height).ToArray());
        }
        return new Font(height, BinaryPrimitives.ReadUInt16LittleEndian(resource[4..]),
            BinaryPrimitives.ReadUInt16LittleEndian(resource[6..]), resource.Slice(8, ColorMapSize).ToArray(), glyphs) { Image = resource.ToArray() };
    }

    /// <summary>A character's advance: its glyph width, looked up the way the original does (see <see cref="Lookup"/>).</summary>
    // orig: gfx_glyph_width sub_1F19E exe 0x1459E asm (checked against asm: les si,cs:[1052]; lds bx,es:[si+6]; si = 2 * character + bx; si = [si+0x108] + bx; width = [si]); tests: FontTests, FontMeasureTests; differential: unchecked-text
    // C: the original never compares the character with the glyph count; a character past the table reads the next words of the font's offset table
    // (the glyph data when the table is shorter than 256 entries) as an offset.
    public int Width(byte character) => Lookup(character);

    /// <summary>The advance of a zero-terminated text: the sum of its characters' glyph widths (16-bit sum).</summary>
    // orig: sub_38529 exe 0x2D929 matched; sub_3855D exe 0x2D95D matched (the same code twice); tests: FontMeasureTests; differential: unchecked-text
    // UNVERIFIED: the original measures with the active font (gfx_glyph_width exe 0x1459E); this is the font itself.
    // C: the original passes each character sign-extended (cbw), so a character of 0x80 or above indexes below the glyph table: the word at 0x108 + 2 * index
    // is read from the colour map (+8..+0x107), and the word at that offset is the width. With a zero colour map it is the word at +0, the glyph count.
    public int TextWidth(ReadOnlySpan<byte> text)
    {
        var width = 0;
        foreach (var character in text)
        {
            if (character == 0)
            {
                break;
            }
            width = (short)(width + Lookup((sbyte)character));
        }
        return width;
    }

    /// <summary>
    /// The width word of a character index (a signed 16-bit word in the original): the word at 0x108 + 2 * index of the resource is an offset and the
    /// word at that offset is the width. The arithmetic is 16-bit and unchecked, as in <see cref="UiFont.GlyphWidth"/>.
    /// </summary>
    // orig: gfx_glyph_width sub_1F19E exe 0x1459E asm; tests: FontTests, FontMeasureTests
    // DIVERGENCE: a read outside the resource and the owned Neighbourhood (the original reads whatever lies in the font's segment: the text context, the strings,
    // other allocations) answers 0. Differential unchecked-text: all 23,061 calls match, so none of its high-byte reads leaves the 0x308-byte resource image;
    // font-tail seeds the neighbourhood its lookups reach.
    private int Lookup(int index)
    {
        if (Image is null && Neighbourhood.Count == 0 && index >= 0 && index < Glyphs.Count)
        {
            return Glyphs[index].Width;
        }
        var resource = Image ?? Resource();
        return Neighbourhood.WordAt(resource, Neighbourhood.WordAt(resource, GlyphTable + 2 * index));
    }

    /// <summary>The FONT resource laid out from the typed parts: the header, the colour map, the glyph offset table, then each glyph (width word and pixels).</summary>
    // orig: the FONT resource layout, see Read; the loaded <see cref="Image"/> is returned when there is one
    public byte[] Resource()
    {
        if (Image is not null)
        {
            return Image;
        }
        var size = GlyphTable + 2 * Glyphs.Count + Glyphs.Sum(g => 2 + g.Pixels.Length);
        var resource = new byte[size];
        BinaryPrimitives.WriteUInt16LittleEndian(resource, (ushort)Glyphs.Count);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(2), (ushort)Height);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(4), BackgroundColor);
        BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(6), (ushort)RemapCount);
        ColorMap.AsSpan(0, Math.Min(ColorMap.Length, ColorMapSize)).CopyTo(resource.AsSpan(8));
        var at = GlyphTable + 2 * Glyphs.Count;
        for (var c = 0; c < Glyphs.Count; c++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(GlyphTable + 2 * c), (ushort)at);
            BinaryPrimitives.WriteUInt16LittleEndian(resource.AsSpan(at), (ushort)Glyphs[c].Width);
            Glyphs[c].Pixels.CopyTo(resource, at + 2);
            at += 2 + Glyphs[c].Pixels.Length;
        }
        return resource;
    }

    /// <summary>The widest glyph of the font (compared signed, starting from 0), or -1 for a font without glyphs.</summary>
    /// <param name="errorCode">9 when the font has no glyphs (the original leaves it in the GUI error word DS:9DDA), otherwise 0</param>
    // orig: sub_3848A exe 0x2D88A matched; tests: FontMeasureTests
    // C: the count is the font's own glyph count here; MaxGlyphWidth(short, ref int) is the original's entry with its count word.
    public int MaxGlyphWidth(out int errorCode)
    {
        errorCode = 0;
        return MaxGlyphWidth((short)Glyphs.Count, ref errorCode);
    }

    /// <summary>The widest of the first <paramref name="count"/> glyph widths of the font (signed compare, from 0), or -1 for a count of 0.</summary>
    /// <param name="count">the count word the caller supplies (signed: 32768 and above run no iteration and answer 0); it is not checked against the font</param>
    /// <param name="errorCode">the GUI error word DS:9DDA: set to 9 for a count of 0 and otherwise left as it was</param>
    // orig: sub_3848A exe 0x2D88A matched (if ((v2 = *a0) == 0) { err = 9; return -1; } for (i = 0; i < v2; i++) m = max(m, gfx_glyph_width(i))); tests: FontTailReplayTests, RegionsFontMenuReplayTests
    // C: each width is the unchecked lookup, so a count past the glyph table reads the offset-table words as glyph offsets (verification-followup real-font-maximum-256: 7).
    public int MaxGlyphWidth(short count, ref int errorCode)
    {
        if (count == 0)
        {
            errorCode = 9;
            return -1;
        }
        var widest = 0;
        for (var i = 0; i < count; i++)
        {
            widest = Math.Max(widest, (short)Lookup(i));
        }
        return widest;
    }

    /// <summary>The glyph a character draws, or null where the draw entry draws nothing (past the table, or width 0).</summary>
    // orig: gfx_draw_glyph sub_1F1C1 exe 0x145C1 asm (count and zero-width checks at exe 0x14692); tests: FontTests
    // DORMANT: CR and LF are handled by the text layout before this lookup (exe 0x1467F), not drawn.
    public Glyph? Drawn(byte character) =>
        character < Glyphs.Count && Glyphs[character].Width != 0 ? Glyphs[character] : null;

    /// <summary>The colour a glyph pixel paints, or null when it is transparent.</summary>
    // orig: gfx_draw_glyph sub_1F1C1 exe 0x145C1 asm (colour path at exe 0x14744); tests: FontTests
    public byte? Paint(byte pixel)
    {
        if (RemapCount == 0)
        {
            return pixel;
        }
        var mapped = ColorMap[pixel];
        return mapped == Transparent ? null : mapped;
    }

    /// <summary>The font with one colour remapped; the remap count follows entries leaving or returning to identity.</summary>
    // orig: gfx_remap_font_color sub_1F156 exe 0x14556 asm, checked against asm; tests: FontTests
    // C: the original takes word indices and writes the destination's low byte without a 0..255 check.
    public Font Remap(byte from, byte to)
    {
        var map = (byte[])ColorMap.Clone();
        var count = RemapCount;
        if (map[from] == from && to != from)
        {
            count++;
        }
        else if (map[from] != from && to == from)
        {
            count--;
        }
        map[from] = to;
        var image = Image is null ? null : (byte[])Image.Clone();
        if (image is not null)
        {
            image[8 + from] = to;
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(6), (ushort)count);
        }
        return this with { ColorMap = map, RemapCount = count, Image = image };
    }
}
