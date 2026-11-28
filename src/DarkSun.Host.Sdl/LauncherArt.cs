using System.Globalization;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The launcher's fonts and art, embedded in the program (single-file publishes work).
/// <para>
/// Fonts: Cinzel Decorative (the title and headings) and Crimson Pro (the text), SIL Open Font License 1.1, unmodified (<c>Resources/launcher/fonts</c>, with their licence texts).
/// </para>
/// <para>
/// Art: every picture is optional; the launcher draws a stand-in in code for each one that is not embedded, so art drops in without a code change. A picture is
/// <c>Resources/launcher/art/NAME.png</c> (8-bit RGB or RGBA, not interlaced); a sliced one has <c>NAME.slice.txt</c> beside it with four numbers, "left top right bottom", the borders
/// in the picture's pixels (corners and ends keep their shape, the rest stretches; top and bottom 0 make a plate in three slices). The names, as in the studio's earlier
/// launcher: <c>background</c> (full window, 1280 x 720 or larger, any shape is covered), <c>card-left</c> and <c>card-settings</c> (the two cards, sliced), <c>plate-red</c>,
/// <c>plate-red-hover</c>, <c>plate-red-pressed</c> (the Play plate, sliced), <c>plate-small</c>, <c>plate-small-hover</c>, <c>plate-small-pressed</c> (buttons, tabs and rows,
/// sliced) and <c>plate-stone</c> (the path field, sliced). Never a picture from the game.
/// </para>
/// </summary>
// DIVERGENCE: not in the original (the DOS game had no launcher)
internal static class LauncherArt
{
    /// <summary>The face of the title and the play plate (Cinzel Decorative Black).</summary>
    public static LauncherTrueTypeFont Display => s_display.Value;

    /// <summary>The face of headings and the subtitle (Cinzel Decorative Bold).</summary>
    public static LauncherTrueTypeFont Heading => s_heading.Value;

    /// <summary>The subtitle's lighter face (Cinzel Decorative Regular).</summary>
    public static LauncherTrueTypeFont Light => s_light.Value;

    /// <summary>The text face (Crimson Pro Regular; also the fallback for characters another face lacks).</summary>
    public static LauncherTrueTypeFont Text => s_text.Value;

    /// <summary>Crimson Pro Italic (captions, notices).</summary>
    public static LauncherTrueTypeFont Italic => s_italic.Value;

    /// <summary>Crimson Pro SemiBold (labels and buttons).</summary>
    public static LauncherTrueTypeFont Strong => s_strong.Value;

    private static readonly Lazy<LauncherTrueTypeFont> s_display = new(() => Font("CinzelDecorative-Black.ttf"));
    private static readonly Lazy<LauncherTrueTypeFont> s_heading = new(() => Font("CinzelDecorative-Bold.ttf"));
    private static readonly Lazy<LauncherTrueTypeFont> s_light = new(() => Font("CinzelDecorative-Regular.ttf"));
    private static readonly Lazy<LauncherTrueTypeFont> s_text = new(() => Font("CrimsonPro-Regular.ttf"));
    private static readonly Lazy<LauncherTrueTypeFont> s_italic = new(() => Font("CrimsonPro-Italic.ttf"));
    private static readonly Lazy<LauncherTrueTypeFont> s_strong = new(() => Font("CrimsonPro-SemiBold.ttf"));

    private static readonly Dictionary<(LauncherTrueTypeFont, int), LauncherTextFace> s_faces = [];
    private static readonly Dictionary<string, LauncherImage?> s_pictures = [];

    /// <summary>A face of <paramref name="font"/> at <paramref name="pixels"/> per em, falling back to the text face for a character the font lacks.</summary>
    public static LauncherTextFace Face(LauncherTrueTypeFont font, int pixels)
    {
        lock (s_faces)
        {
            if (!s_faces.TryGetValue((font, pixels), out var face))
            {
                face = s_faces[(font, pixels)] = new LauncherTextFace(font, pixels, font == Text ? null : Face(Text, pixels));
            }
            return face;
        }
    }

    /// <summary>A picture of the launcher's art (<c>Resources/launcher/art/NAME.png</c>), or null: the launcher then draws its stand-in.</summary>
    public static LauncherImage? Picture(string name)
    {
        lock (s_pictures)
        {
            if (!s_pictures.TryGetValue(name, out var image))
            {
                try
                {
                    image = Resource("art." + name + ".png") is { } file ? LauncherPng.Read(file) : null;
                }
                catch (InvalidDataException)
                {
                    image = null;
                }
                s_pictures[name] = image;
            }
            return image;
        }
    }

    /// <summary>A sliced picture's borders ("left top right bottom" of <c>NAME.slice.txt</c>), or null when the picture is not sliced.</summary>
    public static (int Left, int Top, int Right, int Bottom)? Slice(string name)
    {
        if (Resource("art." + name + ".slice.txt") is not { } file)
        {
            return null;
        }
        return ParseSlice(System.Text.Encoding.ASCII.GetString(file));
    }

    /// <summary>Four whole numbers separated by white space, or null.</summary>
    internal static (int, int, int, int)? ParseSlice(string text)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4 || !parts.All(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            return null;
        }
        var n = parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        return (n[0], n[1], n[2], n[3]);
    }

    private static LauncherTrueTypeFont Font(string name) => new(Resource("fonts." + name) ?? throw new InvalidOperationException("the launcher font " + name + " is not embedded"));

    private static byte[]? Resource(string name)
    {
        using var stream = typeof(LauncherArt).Assembly.GetManifestResourceStream("DarkSun.Launcher." + name);
        if (stream is null)
        {
            return null;
        }
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
