using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The help line of the options window: what the pointer is over in the window's picture (the music and sound toggles and volumes, the difficulty, the
/// animations toggle and the three buttons below) is written into the main window's description line.
/// </summary>
// orig: overlay 188 sub_877F8 exe 0x7FAD8 (named symbolic assembly, read against the disassembly: its two shared tails are at link 07F9 = the text test and 081C =
// the return); tests: OptionsHelpTests
public sealed class OptionsHelp(HudText hud)
{
    // the data-segment offsets of the help texts, in the order the original tests them
    private const int DefaultHelp = 0x2371;
    private const int MusicToggle = 0x2391;
    private const int MusicVolume = 0x23A5;
    private const int SoundToggle = 0x23B2;
    private const int SoundVolume = 0x23C7;
    private const int Difficulty = 0x23DB;
    private const int Animations = 0x23EB;
    private const int About = 0x23FD;
    private const int GameMenu = 0x2403;
    private const int ReturnToGame = 0x240D;

    private const int ActionAt = 2;
    private const int PointerAt = 6;

    private readonly HudText _hud = hud ?? throw new ArgumentNullException(nameof(hud));

    /// <summary>
    /// Handles a message of the options window's help callback: for the actions 2, 4 and 8 the help text of the control under the pointer (the default text
    /// when there is none) is written into the description line of the main window; any other action is ignored.
    /// </summary>
    /// <param name="message">the message: the action in word 2, the pointer's x and y in words 6 and 7</param>
    /// <returns>0 always</returns>
    // orig: sub_877F8 exe 0x7FAD8: the action in the word at +0xA of the frame; the pointer less the main window's origin (DS:11A4, +0x96 and +0x98); the
    // text found by the tests of HelpOffset; sub_7914D (HudText.DrawDescription) on the main window and the control 0x2C06 with the text, or with the default
    // text at DS:2371 (empty) when none was found
    // C: the pointer less the origin is a 16-bit word, and the range tests are signed word compares.
    // UNCERTAIN: DS:11A4 is HudText.Window, the main window; the callback uses it for both the origin and the description line.
    // DIVERGENCE: the original dereferences DS:11A4 without a check; a missing main window throws InvalidOperationException.
    public int Hover(ReadOnlySpan<short> message)
    {
        if (message[ActionAt] is not (2 or 4 or 8))
        {
            return 0;
        }
        var window = _hud.Window ?? throw new InvalidOperationException("The main window is not set (DS:11A4 is null).");
        var data = _hud.World.InterfaceData ?? throw new InvalidOperationException("The interface data is not loaded (LoadExecutableTables).");
        var dx = (short)(message[PointerAt] - window.Left);
        var dy = (short)(message[PointerAt + 1] - window.Top);
        _hud.DrawDescription(window, HudText.DescriptionControl, data.Text(HelpOffset(dx, dy)));
        return 0;
    }

    // the data offset of the text for a pointer position relative to the window at DS:11A4: columns 0x28 .. 0xAB, then rows of 16 pixels, each holding one or two
    // controls (a toggle and its volume split at x 0x41, the difficulty, or the animations toggle and the three buttons at x 0x41, 0x54, 0x6D and 0x8B)
    // UNCERTAIN: which control each rectangle is, read from the texts ([HelpMusicToggle], [HelpMusicVolume], [HelpEffectsToggle], [HelpEffectsVolume], GAME
    // DIFFICULTY, [HelpAnimations], ABOUT, GAME MENU, [HelpReturnToGame]); the rectangles are the original's literals, not read from the window's controls
    private static int HelpOffset(short dx, short dy)
    {
        if (dx < 0x28 || dx >= 0xAC)
        {
            return DefaultHelp;
        }
        if (dy is >= 0x18 and < 0x28)
        {
            return dx < 0x41 ? MusicToggle : MusicVolume;
        }
        if (dy is >= 0x2B and < 0x3B)
        {
            return dx < 0x41 ? SoundToggle : SoundVolume;
        }
        if (dy is >= 0x3E and < 0x4E)
        {
            return Difficulty;
        }
        if (dy is >= 0x4E and < 0x5E)
        {
            if (dx < 0x41)
            {
                return Animations;
            }
            if (dx < 0x54)
            {
                return About;
            }
            if (dx is >= 0x6D and < 0x89)
            {
                return GameMenu;
            }
            if (dx >= 0x8B)
            {
                return ReturnToGame;
            }
        }
        return DefaultHelp;
    }
}
