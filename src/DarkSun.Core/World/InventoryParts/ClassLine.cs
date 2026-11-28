using DarkSun.Core.Frontend;

namespace DarkSun.Core.World.Inventory;

/// <summary>The line that names a character's classes, each in its own colour: "Fighter/Cleric".</summary>
// orig: overlay 176 sub_7B881 exe 0x72B91 (named symbolic assembly, read against it; the shared tails of the overlay are at link 2EC9 = two classes, 2F1F =
// one class, 2F55 = the end, and 2F59 = sub_7BA19); tests: InterfaceRowsTests
public sealed class ClassLine(PartsData data)
{
    /// <summary>The byte of the character record that holds the first class id (the other two follow).</summary>
    public const int FirstClassByte = 33;

    private const int OneClass = 0x1CEA;
    private const int TwoClasses = 0x1D79;
    private const int ThreeClasses = 0x1D62;

    private readonly PartsData _data = data ?? throw new ArgumentNullException(nameof(data));

    /// <summary>
    /// Writes the names of up to three classes with slashes between them, each in the colour of its class: the first class must exist, the second and the
    /// third are written only when set.
    /// </summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="character">the character record (71 bytes); bytes +33..+35 hold the class ids, 0 for none</param>
    /// <param name="x">the left edge of the line, in window coordinates</param>
    /// <param name="y">the top of the line</param>
    /// <param name="classNames">the class names by class id minus one</param>
    /// <param name="coloured">whether the window of colours DS:40DE is open: when it is not, every name takes the text colour</param>
    // orig: sub_7B881 exe 0x72B91: a first class byte (+33) of 0 ends it; each class colour is sub_7BA19 (the text colour DS:326E when the far pointer 40DE:0000
    // is null); window_format_text with the format DS:1CEA, 1D79 or 1D62 for one, two or three classes and the arguments 0, 0xFF, 0xFE, the first colour, 0x14,
    // the shade DS:3270, the first name, then for each further class 0xFE, the text colour, 0xFE, its colour, its name
    // C: the class ids are signed bytes and index the name table (id - 1) * 4 without a range check
    // UNCERTAIN: 40DE:0000 is taken to be a window the statistics screen opens; its meaning is only read from the colour tests
    public void Draw(IWindowCanvas window, ReadOnlySpan<byte> character, int x, int y, IReadOnlyList<string> classNames, bool coloured)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(classNames);
        var first = (sbyte)character[FirstClassByte];
        if (first == 0)
        {
            return;
        }
        var text = window.TextColor;
        int Colour(int id) => coloured ? ClassColours.Of(id, text) : text;
        var firstColour = Colour(first);
        var second = (sbyte)character[FirstClassByte + 1];
        if (second == 0)
        {
            window.FormatText(x, y, _data.Text(OneClass), 0, GuiColor.Transparent, GuiColor.Font, firstColour, GuiColor.FontShade, window.ShadeColor, classNames[first - 1]);
            return;
        }
        var secondColour = Colour(second);
        var third = (sbyte)character[FirstClassByte + 2];
        if (third == 0)
        {
            window.FormatText(x, y, _data.Text(TwoClasses), 0, GuiColor.Transparent, GuiColor.Font, firstColour, GuiColor.FontShade, window.ShadeColor, classNames[first - 1],
                GuiColor.Font, text, GuiColor.Font, secondColour, classNames[second - 1]);
            return;
        }
        window.FormatText(x, y, _data.Text(ThreeClasses), 0, GuiColor.Transparent, GuiColor.Font, firstColour, GuiColor.FontShade, window.ShadeColor, classNames[first - 1],
            GuiColor.Font, text, GuiColor.Font, secondColour, classNames[second - 1], GuiColor.Font, text, GuiColor.Font, Colour(third), classNames[third - 1]);
    }
}
