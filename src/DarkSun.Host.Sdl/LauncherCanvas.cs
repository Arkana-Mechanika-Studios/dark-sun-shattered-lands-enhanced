namespace DarkSun.Host.Sdl;

/// <summary>A rectangle in pixels.</summary>
internal readonly record struct LauncherRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    /// <summary>Whether the two share a pixel.</summary>
    public bool Intersects(LauncherRect other) => Width > 0 && Height > 0 && other.Width > 0 && other.Height > 0
        && X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;

    /// <summary>Whether <paramref name="other"/> lies wholly inside.</summary>
    public bool Holds(LauncherRect other) => other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;

    public LauncherRect Inset(int by) => new(X + by, Y + by, Math.Max(0, Width - 2 * by), Math.Max(0, Height - 2 * by));

    public LauncherRect Offset(int dx, int dy) => new(X + dx, Y + dy, Width, Height);
}

/// <summary>An ARGB picture (the launcher's art).</summary>
internal sealed class LauncherImage(int width, int height, uint[] argb)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    public uint At(int x, int y) => argb[y * Width + x];
}

/// <summary>Colour arithmetic on 0xAARRGGBB words.</summary>
internal static class LauncherColours
{
    /// <summary><paramref name="under"/> with <paramref name="over"/> laid on it at <paramref name="alpha"/> (0..255).</summary>
    public static uint Mix(uint under, uint over, int alpha)
    {
        var a = (uint)Math.Clamp(alpha, 0, 255);
        var inv = 255u - a;
        var r = (((under >> 16) & 0xFF) * inv + ((over >> 16) & 0xFF) * a + 127) / 255;
        var g = (((under >> 8) & 0xFF) * inv + ((over >> 8) & 0xFF) * a + 127) / 255;
        var b = ((under & 0xFF) * inv + (over & 0xFF) * a + 127) / 255;
        return 0xFF000000 | r << 16 | g << 8 | b;
    }

    /// <summary>A colour moved towards white (positive) or black (negative) by <paramref name="amount"/> (0..1).</summary>
    public static uint Shade(uint colour, double amount) => Mix(colour, amount >= 0 ? 0xFFFFFFu : 0x000000u, (int)Math.Round(Math.Abs(amount) * 255));

    /// <summary>The colour a fraction <paramref name="t"/> (0..1) of the way from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static uint Lerp(uint from, uint to, double t) => Mix(from, to, (int)Math.Round(Math.Clamp(t, 0, 1) * 255));
}

/// <summary>An opaque ARGB picture the launcher draws into; every drawing blends onto it.</summary>
// DIVERGENCE: not in the original (the DOS game had no launcher); the drawing helpers are adapted from the same studio's earlier launcher (GPL-3.0)
internal sealed class LauncherCanvas(int width, int height, uint[]? pixels = null)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    public uint[] Pixels { get; } = pixels ?? new uint[width * height];

    public void Clear(uint colour) => Array.Fill(Pixels, colour | 0xFF000000);

    public void Fill(LauncherRect r, uint colour)
    {
        var c = Clip(r);
        for (var y = c.Y; y < c.Bottom; y++)
        {
            Pixels.AsSpan(y * Width + c.X, c.Width).Fill(colour | 0xFF000000);
        }
    }

    /// <summary>Fills <paramref name="r"/> with a colour for each pixel (x, y relative to the rectangle).</summary>
    public void Paint(LauncherRect r, Func<int, int, uint> colourAt)
    {
        var c = Clip(r);
        for (var y = c.Y; y < c.Bottom; y++)
        {
            var row = y * Width;
            for (var x = c.X; x < c.Right; x++)
            {
                Pixels[row + x] = colourAt(x - r.X, y - r.Y) | 0xFF000000;
            }
        }
    }

    /// <summary>Blends <paramref name="colour"/> at <paramref name="alpha"/> (0..255) onto one pixel.</summary>
    public void Blend(int x, int y, uint colour, int alpha)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || alpha <= 0)
        {
            return;
        }
        ref var p = ref Pixels[y * Width + x];
        p = alpha >= 255 ? colour | 0xFF000000 : LauncherColours.Mix(p, colour, alpha);
    }

    /// <summary>Blends a colour onto a rectangle at <paramref name="alpha"/> (0..255).</summary>
    public void Tint(LauncherRect r, uint colour, int alpha)
    {
        var c = Clip(r);
        for (var y = c.Y; y < c.Bottom; y++)
        {
            for (var x = c.X; x < c.Right; x++)
            {
                Blend(x, y, colour, alpha);
            }
        }
    }

    /// <summary>A horizontal line one pixel thick.</summary>
    public void HLine(int x, int y, int length, uint colour, int alpha = 255)
    {
        for (var i = 0; i < length; i++)
        {
            Blend(x + i, y, colour, alpha);
        }
    }

    /// <summary>
    /// A rounded rectangle, antialiased: filled (<paramref name="thickness"/> 0, each pixel's colour from <paramref name="colourAt"/> given its row in the rectangle) or as an outline
    /// <paramref name="thickness"/> pixels wide inside the shape; <paramref name="opacity"/> 0..255 for the whole shape.
    /// </summary>
    public void Round(LauncherRect r, int radius, Func<int, uint> colourAt, int thickness = 0, int opacity = 255)
    {
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        var c = Clip(r);
        double halfW = r.Width / 2.0, halfH = r.Height / 2.0;
        double cx = r.X + halfW, cy = r.Y + halfH;
        for (var y = c.Y; y < c.Bottom; y++)
        {
            var colour = colourAt(y - r.Y);
            for (var x = c.X; x < c.Right; x++)
            {
                // the signed distance (pixels, negative inside) of the pixel's centre from the rounded rectangle
                double qx = Math.Abs(x + 0.5 - cx) - (halfW - radius);
                double qy = Math.Abs(y + 0.5 - cy) - (halfH - radius);
                var distance = Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0)) + Math.Min(Math.Max(qx, qy), 0) - radius;
                var coverage = thickness == 0
                    ? 0.5 - distance
                    : Math.Min(0.5 - distance, distance + thickness + 0.5);
                var alpha = (int)(Math.Clamp(coverage, 0, 1) * opacity);
                if (alpha > 0)
                {
                    Blend(x, y, colour, alpha);
                }
            }
        }
    }

    /// <summary>A rounded rectangle in one colour.</summary>
    public void Round(LauncherRect r, int radius, uint colour, int thickness = 0, int opacity = 255) => Round(r, radius, _ => colour, thickness, opacity);

    /// <summary>A soft shadow under a rounded rectangle: layers of dark, each a little larger and fainter.</summary>
    public void Shadow(LauncherRect r, int radius, int spread, int dy, int strength)
    {
        for (var i = spread; i >= 1; i--)
        {
            var grow = new LauncherRect(r.X - i, r.Y - i + dy, r.Width + 2 * i, r.Height + 2 * i);
            Round(grow, radius + i, 0x000000, 0, Math.Max(1, strength / spread * (spread - i + 1) / 2));
        }
    }

    /// <summary>Draws a picture scaled into <paramref name="target"/> (bilinear) at <paramref name="opacity"/> (0..1); <paramref name="source"/> picks a part of it (null: all).</summary>
    public void Image(LauncherImage image, LauncherRect target, double opacity = 1, LauncherRect? source = null)
    {
        var s = source ?? new LauncherRect(0, 0, image.Width, image.Height);
        if (target.Width <= 0 || target.Height <= 0 || s.Width <= 0 || s.Height <= 0)
        {
            return;
        }
        var c = Clip(target);
        var sx = (double)s.Width / target.Width;
        var sy = (double)s.Height / target.Height;
        for (var y = c.Y; y < c.Bottom; y++)
        {
            var fy = Math.Clamp((y - target.Y + 0.5) * sy - 0.5, 0, s.Height - 1) + s.Y;
            var y0 = (int)fy;
            var y1 = Math.Min(y0 + 1, s.Bottom - 1);
            var ty = fy - y0;
            for (var x = c.X; x < c.Right; x++)
            {
                var fx = Math.Clamp((x - target.X + 0.5) * sx - 0.5, 0, s.Width - 1) + s.X;
                var x0 = (int)fx;
                var x1 = Math.Min(x0 + 1, s.Right - 1);
                var tx = fx - x0;
                var (a, r, g, b) = Bilinear(image, x0, x1, y0, y1, tx, ty);
                Blend(x, y, (uint)r << 16 | (uint)g << 8 | (uint)b, (int)Math.Round(a * opacity));
            }
        }
    }

    /// <summary>
    /// Draws a sliced picture into <paramref name="target"/>: its corners keep their shape, its edges and middle stretch. A top and bottom border of 0 make a plate in three
    /// slices (the ends keep their shape, the middle stretches across).
    /// </summary>
    public void NineSlice(LauncherImage image, (int Left, int Top, int Right, int Bottom) slice, LauncherRect target)
    {
        var (l, t, r, b) = slice;
        l = Math.Min(l, target.Width / 2);
        r = Math.Min(r, target.Width / 2);
        var tt = t == 0 && b == 0 ? 0 : Math.Min(t, target.Height / 2);
        var bb = t == 0 && b == 0 ? 0 : Math.Min(b, target.Height / 2);
        int[] sourceX = [0, slice.Left, image.Width - slice.Right, image.Width];
        int[] sourceY = [0, slice.Top, image.Height - slice.Bottom, image.Height];
        int[] targetX = [target.X, target.X + l, target.Right - r, target.Right];
        int[] targetY = [target.Y, target.Y + tt, target.Bottom - bb, target.Bottom];
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                var from = new LauncherRect(sourceX[column], sourceY[row], sourceX[column + 1] - sourceX[column], sourceY[row + 1] - sourceY[row]);
                var to = new LauncherRect(targetX[column], targetY[row], targetX[column + 1] - targetX[column], targetY[row + 1] - targetY[row]);
                Image(image, to, 1, from);
            }
        }
    }

    // premultiplied, so transparent pixels do not darken the edges
    private static (int A, int R, int G, int B) Bilinear(LauncherImage image, int x0, int x1, int y0, int y1, double tx, double ty)
    {
        double a = 0, r = 0, g = 0, b = 0;
        void Add(uint p, double w)
        {
            var pa = (p >> 24) * w;
            a += pa;
            r += ((p >> 16) & 0xFF) * pa;
            g += ((p >> 8) & 0xFF) * pa;
            b += (p & 0xFF) * pa;
        }
        Add(image.At(x0, y0), (1 - tx) * (1 - ty));
        Add(image.At(x1, y0), tx * (1 - ty));
        Add(image.At(x0, y1), (1 - tx) * ty);
        Add(image.At(x1, y1), tx * ty);
        return a <= 0 ? (0, 0, 0, 0) : ((int)Math.Round(a), (int)Math.Round(r / a), (int)Math.Round(g / a), (int)Math.Round(b / a));
    }

    private LauncherRect Clip(LauncherRect r)
    {
        var x = Math.Max(0, r.X);
        var y = Math.Max(0, r.Y);
        var right = Math.Min(Width, r.Right);
        var bottom = Math.Min(Height, r.Bottom);
        return new LauncherRect(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
    }
}
