namespace DarkSun.Content.Graphics;

/// <summary>A width x height grid of colour indices with a coverage mask (uncovered pixels are transparent).</summary>
public sealed class IndexedImage
{
    public IndexedImage(int width, int height)
    {
        Width = width;
        Height = height;
        Pixels = new byte[width * height];
        Covered = new bool[width * height];
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }
    public bool[] Covered { get; }

    public void Draw(BitmapSpan span)
    {
        var start = span.Row * Width + span.Column;
        span.Pixels.CopyTo(Pixels, start);
        Covered.AsSpan(start, span.Pixels.Length).Fill(true);
    }
}
