using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>The lines of the character sheet that name a character's classes: the names alone, and the names with the level of each.</summary>
// orig: overlay 167: sub_6DE45 exe 0x643F5 (matched C) with its far-to-near thunk sub_6E687 exe 0x64C37 (named symbolic assembly), sub_6DE67 exe 0x64417 (matched C)
// with its thunk sub_6E6A1 exe 0x64C51 (named symbolic assembly); the thunks forward their stack words to the near function and add nothing; tests: CharacterSheetTests
public sealed class SheetClasses
{
    private const int NameTable = 0xED2;
    private const int NameCount = 20;
    private const int OneClass = 0xE51;
    private const int TwoClasses = 0xE41;
    private const int ThreeClasses = 0xE2A;
    private const int FirstClass = 33;
    private const int FirstLevel = 36;

    private readonly PartsData _data;
    private readonly ClassLine _line;

    /// <summary>The sheet's class lines over the executable's texts.</summary>
    public SheetClasses(PartsData data)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _line = new ClassLine(data);
    }

    /// <summary>Whether the window of class colours is open: each class then takes its own colour, else every one the sheet's text colour.</summary>
    // orig: the far pointer 40DE:0000 (nonzero: sub_7BA19 colours the names); UNCERTAIN: what it points at is only read from the colour tests, as in ClassLine
    public bool Coloured { get; set; }

    /// <summary>Writes the names of the classes of a character with slashes between them, each in the colour of its class.</summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="character">the character record (71 bytes): the class ids at +33..+35</param>
    /// <param name="x">the left edge of the line, in window coordinates</param>
    /// <param name="y">the top of the line</param>
    // orig: sub_6DE45 exe 0x643F5 (window, record, x, y): sub_7B881 (ClassLine.Draw) with the sheet's text colour DS:326E and the table of class names DS:0ED2; its
    // far-to-near thunk is sub_6E687 exe 0x64C37 (the four stack words forwarded to the near function at overlay offset 0x11A5)
    // UNCERTAIN: the extent of the name table is not stated by the original; the 20 entries are the name texts and the labels after them
    public void Names(IWindowCanvas window, ReadOnlySpan<byte> character, int x, int y) =>
        _line.Draw(window, character, x, y, _data.Texts(NameTable, NameCount), Coloured);

    /// <summary>
    /// Writes the levels of the classes of a character: the level of the first class, and with a slash before each the levels of the second and third, in the
    /// colour of the class they belong to. Nothing is written for a character whose first class is none.
    /// </summary>
    /// <param name="window">the window drawn into</param>
    /// <param name="character">the character record: the class ids at +33..+35 and their levels at +36..+38</param>
    /// <param name="x">the left edge of the line, in window coordinates</param>
    /// <param name="y">the top of the line</param>
    // orig: sub_6DE67 exe 0x64417 (window, record, x, y); its far-to-near thunk is sub_6E6A1 exe 0x64C51 (the five stack words forwarded to the near function at overlay
    // offset 0x11C7). The first class byte (+33) of 0 ends it; the colour of each class is sub_7BA19 when the colour window DS:40DE:0000 is set, else the text colour
    // DS:326E; the format is DS:0E51 for one class, DS:0E41 for two and DS:0E2A for three ("%C%C%C%d", then "%C/%C%d" for each further class), the arguments 0, 0xFF,
    // 0xFE, the first colour, 0x14, the shade DS:3270, the first level, then for each further class 0xFE, the text colour, 0xFE, its colour, its level
    // C: the class ids and the levels are signed bytes passed as ints
    public void Levels(IWindowCanvas window, ReadOnlySpan<byte> character, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(window);
        var first = (sbyte)character[FirstClass];
        if (first == 0)
        {
            return;
        }
        var text = window.TextColor;
        int Colour(int id) => Coloured ? ClassColours.Of(id, text) : text;
        var firstColour = Colour(first);
        var second = (sbyte)character[FirstClass + 1];
        if (second == 0)
        {
            window.FormatText(x, y, _data.Text(OneClass), 0, GuiColor.Transparent, GuiColor.Font, firstColour, GuiColor.FontShade, window.ShadeColor, Level(character, 0));
            return;
        }
        var secondColour = Colour(second);
        var third = (sbyte)character[FirstClass + 2];
        if (third == 0)
        {
            window.FormatText(x, y, _data.Text(TwoClasses), 0, GuiColor.Transparent, GuiColor.Font, firstColour, GuiColor.FontShade, window.ShadeColor, Level(character, 0),
                GuiColor.Font, text, GuiColor.Font, secondColour, Level(character, 1));
            return;
        }
        window.FormatText(x, y, _data.Text(ThreeClasses), 0, GuiColor.Transparent, GuiColor.Font, firstColour, GuiColor.FontShade, window.ShadeColor, Level(character, 0),
            GuiColor.Font, text, GuiColor.Font, secondColour, Level(character, 1), GuiColor.Font, text, GuiColor.Font, Colour(third), Level(character, 2));
    }

    private static int Level(ReadOnlySpan<byte> character, int index) => (sbyte)character[FirstLevel + index];
}
