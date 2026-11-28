using DarkSun.Core.Frontend;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The answer of the popup button menu (overlay 154): a title and up to three labelled buttons, each with the hotkey that is the first character of its label,
/// and a cancel button. This type holds the words the menu's callback works on and the callback itself; the window and the loop around it are not part of it.
/// </summary>
// orig: overlay 154: sub_5FB98 exe 0x55258 (matched C, the callback of the button menu sub_5F861 exe 0x54F21); the words are DS:493C, 493D and 493E (the hotkeys),
// DS:493A (the cancel refusal) and DS:4943 (the answer); tests: PopupButtonMenuTests
public sealed class PopupButtonMenu
{
    /// <summary>The answer of a menu nobody has answered yet.</summary>
    public const short Pending = -1;

    /// <summary>The answer of the cancel button.</summary>
    public const short Cancelled = 0;

    /// <summary>The cancel button's control (0x2844).</summary>
    public const int CancelControl = 10308;

    /// <summary>The controls of the three answer buttons in the larger window (0x36B1..0x36B3) and in the smaller one (0x36B5..0x36B7).</summary>
    // orig: the case labels 14001..14003 and 14005..14007 of sub_5FB98; the two windows are the resources sub_5F6F0 picks (0x36B0 and 0x36B1)
    public const int FirstLargeButton = 14001;
    public const int FirstSmallButton = 14005;

    /// <summary>The buttons an answer can name.</summary>
    public const int Buttons = 3;

    private const int CaseBit = 0x20;

    /// <summary>The hotkey of each answer button: a character code, 0 for a button without one.</summary>
    // orig: DS:493C, 493D, 493E (set from the first character of the three labels by sub_5F861)
    public byte[] Hotkeys { get; } = new byte[Buttons];

    /// <summary>Whether the cancel button is refused: Escape then does not answer.</summary>
    // orig: DS:493A (sub_5F861 stores 0 when its cancel argument is nonzero, else 1)
    public bool CancelRefused { get; set; }

    /// <summary>
    /// What the player answered: 1 to 3 for a button, 0 for the cancel button, <see cref="Pending"/> while nothing has. The menu's loop reads it after
    /// the callback.
    /// </summary>
    // orig: DS:4943
    public short Answer { get; set; } = Pending;

    /// <summary>
    /// The menu's callback. A key word is matched against the three hotkeys, ignoring case, in order, and then against Escape (when the cancel button is not
    /// refused); a control click names the answer by its control. The callback answers -1 (the wait is over) for a key that answered, otherwise 0.
    /// </summary>
    /// <param name="message">The GUI message: the event in word 0, the control in word 1 and the BIOS key in word 6.</param>
    // orig: sub_5FB98 exe 0x55258 (matched): event 6 sets DS:4943 to 1, 2 or 3 for the first hotkey whose byte (OR 0x20) equals the key's low byte (OR 0x20), else
    // 0 for Escape (0x011B) when DS:493A is 0, else -1, and returns -1 unless it set -1; event 2 sets DS:4943 from the control (10308 -> 0, 14001 and 14005 -> 1,
    // 14002 and 14006 -> 2, 14003 and 14007 -> 3, any other -> -1) and returns 0; any other event returns 0 and changes nothing
    // C: the hotkeys are chars: one of 0x80 or more is sign-extended before the OR, so it never equals the key's low byte (0..255); a hotkey of 0 is skipped
    // C: a click on another control sets the answer to -1, so it clears an answer a key had given
    public int Callback(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Key:
                Answer = AnswerOfKey(message.KeyWord);
                return Answer == Pending ? 0 : -1;
            case GuiEvent.Control:
                Answer = AnswerOfControl(message.ControlId);
                return 0;
            default:
                return 0;
        }
    }

    private short AnswerOfKey(int key)
    {
        var typed = (key & 0xFF) | CaseBit;
        for (var button = 0; button < Buttons; button++)
        {
            if (Hotkeys[button] != 0 && ((sbyte)Hotkeys[button] | CaseBit) == typed)
            {
                return (short)(button + 1);
            }
        }
        return (ushort)key == BiosKey.Escape && !CancelRefused ? Cancelled : Pending;
    }

    private static short AnswerOfControl(int control) => control switch
    {
        CancelControl => Cancelled,
        FirstLargeButton or FirstSmallButton => 1,
        FirstLargeButton + 1 or FirstSmallButton + 1 => 2,
        FirstLargeButton + 2 or FirstSmallButton + 2 => 3,
        _ => Pending,
    };
}
