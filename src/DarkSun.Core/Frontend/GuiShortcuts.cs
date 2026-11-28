namespace DarkSun.Core.Frontend;

/// <summary>The key lookups of a window: a button's hotkey and an accelerator table's keys.</summary>
public static class GuiShortcuts
{

    /// <summary>
    /// Looks for a button of the window whose hotkey is the pressed key (both upper-cased). The window must have its hotkey flag; the buttons are visited in
    /// order and the first match wins. A match writes the button's id into word 1 of the request and records the window as the key target.
    /// </summary>
    /// <param name="window">the window to search</param>
    /// <param name="request">the poll's message; the key is the low byte of word 6</param>
    /// <param name="target">where the matched window is recorded (DS:B1B224)</param>
    /// <param name="result">the request with the button's id in word 1 when a button matched, otherwise the request as given</param>
    /// <returns>whether a button matched</returns>
    // orig: sub_3ADC8 exe 0x301C8 asm; tests: GuiShortcutTests
    // C: the case fold is "byte from a to z minus 0x20" on both sides; a hotkey byte of 0 never matches (it is skipped before the fold), and a key byte
    // of 0 therefore matches nothing. The entry count is an unsigned word. The word written is the one at +0x5A of the control record (read from the assembly:
    // mov ax, es:[bx+5Ah] through the record pointer at the entry's +0), independent of the entry's dword id at +8; RecordId holds it, and a record that does not
    // give it has the low word of its Id (the same number for the buttons the window creation builds).
    // tests: the differential gui-v1-wave2-20 case gui_shortcut_button-012920 (entry id and record word differ)
    public static bool FindButtonHotkey(GuiOpenWindow window, GuiMessage request, GuiKeyTarget target, out GuiMessage result)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(target);
        result = request;
        var key = Fold((byte)request[6]);
        if ((window.Flags & GuiOpenWindow.HotkeysFlag) == 0)
        {
            return false;
        }
        foreach (var control in window.Controls.All)
        {
            if (control.Tag != GuiControlTag.Button || control.Hotkey == 0 || Fold(control.Hotkey) != key)
            {
                continue;
            }
            result = request.WithWord(1, control.RecordId ?? (ushort)control.Id);
            target.Window = window;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Looks for the pressed key in the accelerator tables of the window. The window must have its accelerator flag; the tables are visited in order and so
    /// are their entries; the first entry whose key equals the low byte of the request's word 6 (not case-folded) writes its command into word 1 and records
    /// the window as the key target.
    /// </summary>
    /// <param name="window">the window to search</param>
    /// <param name="request">the poll's message; the key is the low byte of word 6</param>
    /// <param name="target">where the matched window is recorded (DS:B1B224)</param>
    /// <param name="result">the request with the command in word 1 when an entry matched, otherwise the request as given</param>
    /// <returns>whether an entry matched</returns>
    // orig: sub_3BC4E exe 0x3104E matched; tests: GuiShortcutTests
    // C: the entry's key is an unsigned word compared with (word 6 & 0xFF), so a key above 255 never matches; the table's entry count and the number of
    // tables are the sizes of the lists here. The value stored is the entry's signed value word.
    public static bool FindAccelerator(GuiOpenWindow window, GuiMessage request, GuiKeyTarget target, out GuiMessage result)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(target);
        result = request;
        if ((window.Flags & GuiOpenWindow.AcceleratorsFlag) == 0)
        {
            return false;
        }
        var key = request[6] & 0xFF;
        foreach (var table in window.Accelerators)
        {
            foreach (var entry in table.Entries)
            {
                if (entry.Key != key)
                {
                    continue;
                }
                result = request.WithWord(1, (ushort)entry.Command);
                target.Window = window;
                return true;
            }
        }
        return false;
    }

    // a to z become upper case, any other byte is unchanged
    private static byte Fold(byte character) => character is >= 0x61 and <= 0x7A ? (byte)(character - 0x20) : character;
}
