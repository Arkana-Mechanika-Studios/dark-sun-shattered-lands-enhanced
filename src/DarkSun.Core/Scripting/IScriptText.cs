namespace DarkSun.Core.Scripting;

/// <summary>The text window scripts talk through: printing, prompts and its picture.</summary>
// orig: overlay stubs in segment 4251 (the text window code is overlaid)
public interface IScriptText
{
    /// <summary>Whether the text "END" would show something: the gathered text is not empty. With nothing gathered the original's END does nothing at all
    /// (the world is not suspended and nothing waits).</summary>
    // orig: sub_84F23 command 2 (exe 0x7CE83): "END" with strlen(buffer) == 0 skips the branch, sub_27B2A included
    bool EndShowsText => true;

    /// <summary>Prints a zero-terminated text.</summary>
    /// <param name="mode">PrintText's first parameter, low byte</param>
    // orig: far 4251:004D
    // UNCERTAIN: what mode selects (window, colour or wrapping) is not traced yet
    void Print(ReadOnlySpan<byte> text, int mode);

    // orig: far 4251:0052
    void PrintValue(int value, int mode);

    // orig: far 4251:0057
    void NewLine();

    /// <summary>Waits for the player to continue.</summary>
    // orig: far 4251:0020
    void Continue();

    /// <summary>Asks yes or no; the answer's low byte becomes the accumulator.</summary>
    // orig: far 4251:002A
    int YesNo();

    // orig: far 4251:009D
    void ShowPicture(int picture);

    // orig: far 4251:0061
    void ClearPicture();

    /// <summary>Sets a menu line: 0 the title, then the enabled items from 1.</summary>
    // orig: far 4251:0048
    void MenuLine(int line, ReadOnlySpan<byte> text);

    /// <summary>The player's choice from the menu: the low byte is the item number from 1.</summary>
    // orig: far 4251:0025
    int MenuChoice();

    /// <summary>
    /// Asks the player to type a line (the ReadText opcode) and returns what was typed, without a terminator.
    /// </summary>
    // orig: the input dialog sub_74975 exe 0x6B5E5 (overlay 22), which fills the buffer 3548:004B with up to 79 characters
    // DIVERGENCE: a window with no way to ask the player does not read a line: it stops the script
    byte[] ReadLine() => throw new ScriptUnsupportedException("This text window cannot ask the player to type a line.");
}
