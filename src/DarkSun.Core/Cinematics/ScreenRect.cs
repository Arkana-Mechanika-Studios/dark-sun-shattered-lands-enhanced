namespace DarkSun.Core.Cinematics;

/// <summary>
/// A screen rectangle by its four inclusive edges, as the transition effects keep them: signed 16-bit words on the 320 x 200 screen, where -1 in any
/// word means "not set".
/// </summary>
// orig: four consecutive words (left, top, right, bottom): the current wipe rectangle DS:34B4..34BA, the previous one DS:34F4..34FA, and the eight-byte
// rectangle the copy routines take by value; tests: TransitionTests
public readonly record struct ScreenRect(short Left, short Top, short Right, short Bottom)
{
    /// <summary>The value of a word that has not been set.</summary>
    public const short Unset = -1;

    /// <summary>A rectangle none of whose words is set: the starting value of the previous-rectangle words the effects keep.</summary>
    // orig: the four words of -1 at DS:34BC, 34C4, 34CC, 34D4, 34DC and 34E4 that the effects copy as their starting rectangles (read from the
    // player's DSUN.EXE; nothing in the ported code writes them)
    public static ScreenRect AllUnset => new(Unset, Unset, Unset, Unset);

    /// <summary>Whether any of the four words is not set.</summary>
    // orig: the four compares with -1 in sub_971C1 and sub_96E49 (they test the words in the order left, top, right, bottom, without side effects)
    public bool IsUnset => Left == Unset || Top == Unset || Right == Unset || Bottom == Unset;
}
