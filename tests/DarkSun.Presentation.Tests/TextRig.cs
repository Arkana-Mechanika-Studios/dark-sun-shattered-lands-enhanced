using DarkSun.Content.Graphics;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// A glyph sink that behaves like the original's context-bound glyph draw as far as the cursor goes (a line feed for 0x0A, a carriage return for 0x0D, otherwise the
/// glyph's width added to x) and records what it was given and where the cursor stood.
/// </summary>
public sealed class RecordingGlyphs : IGlyphSink
{
    public TextEngine Engine { get; set; } = null!;

    public List<(char Character, int X, int Y)> Drawn { get; } = [];

    public int LineFeeds { get; private set; }

    public void Draw(ushort character)
    {
        var context = Engine.Context!;
        switch (character)
        {
            case 0x0A:
                LineFeeds++;
                Engine.LineFeed();
                return;
            case 0x0D:
                Engine.CarriageReturn();
                return;
        }
        Drawn.Add(((char)character, context.X, context.Y));
        context.X = (short)(context.X + context.Font!.Width((byte)character));
    }

    public string Text => new(Drawn.Select(d => d.Character).ToArray());
}

/// <summary>A small text rig: a page, a window surface on it, a font and a context drawing in the window.</summary>
public sealed class TextRig
{
    public const int WindowLeft = 10, WindowTop = 30;

    public TextRig(int windowWidth = 40, int windowHeight = 40, int letterWidth = 5, int spaceWidth = 3, int fontHeight = 8)
    {
        Surfaces = new GraphicsSurfaces(0x100, 0x4000);
        foreach (ushort page in new ushort[] { 0, 1 })
        {
            Surfaces.SetLeft(page, 0);
            Surfaces.SetTop(page, 0);
            Surfaces.SetRight(page, 319);
            Surfaces.SetBottom(page, 199);
        }
        Canvases = new SurfaceCanvases(Surfaces);
        Page = new IndexedCanvas(320, 200);
        Canvases.Attach(1, Page);
        Canvases.Attach(0, new IndexedCanvas(320, 200));
        for (var k = 0; k < Page.Pixels.Length; k++)
        {
            Page.Pixels[k] = (byte)(1 + k % 200);
            Page.Covered[k] = true;
        }
        Window = Surfaces.CreateSub(1, WindowLeft, WindowTop, (short)(WindowLeft + windowWidth - 1), (short)(WindowTop + windowHeight - 1));
        var glyphs = Enumerable.Range(0, 128).Select(c =>
        {
            var width = c < ' ' ? 0 : c == ' ' ? spaceWidth : letterWidth;           // the control characters have no width, so the zero ending a text adds none
            return new Glyph(width, Enumerable.Repeat((byte)c, width * fontHeight).ToArray());
        }).ToArray();
        var map = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
        Font = new Font(fontHeight, 5, 0, map, glyphs);
        Engine = new TextEngine(Surfaces, Canvases);
        Sink = new RecordingGlyphs { Engine = Engine };
        Engine.Glyphs = Sink;
        Context = new TextContext { Surface = Window, X = WindowLeft, Y = WindowTop, Font = Font };
        Engine.Context = Context;
    }

    public GraphicsSurfaces Surfaces { get; }

    public SurfaceCanvases Canvases { get; }

    public IndexedCanvas Page { get; }

    public ushort Window { get; }

    public Font Font { get; set; }

    public TextEngine Engine { get; }

    public RecordingGlyphs Sink { get; }

    public TextContext Context { get; }

    public int Allocated => Enumerable.Range(0, GraphicsSurfaces.SlotCount).Count(k => Surfaces.IsAllocated((ushort)k));

    public static byte[] Bytes(string text) => System.Text.Encoding.Latin1.GetBytes(text);
}
