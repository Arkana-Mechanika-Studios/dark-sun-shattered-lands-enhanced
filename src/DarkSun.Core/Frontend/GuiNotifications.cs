namespace DarkSun.Core.Frontend;

/// <summary>The event a widget control sends to the handler stored in its record.</summary>
public static class GuiNotifications
{
    /// <summary>The event word (word 0) of a control notification.</summary>
    public const int NotifyEvent = GuiEvent.Five;

    /// <summary>The number of words of the structure copied into a notification (words 3..9).</summary>
    public const int DataWords = 7;

    /// <summary>
    /// Tells an AFPM control's handler about a state change: when the control's status word (+0x58) has one of the mask's bits set (as a positive 16-bit
    /// number, so a mask that only hits bit 15 does not fire) and the control has a handler (the dword at +0x62), the handler is called with the 12-word
    /// message [5, control id, mask, seven words of the caller's structure, the two words of the extra dword].
    /// </summary>
    /// <param name="tag">the control kind the caller believes it has; anything but "APFM" does nothing</param>
    /// <param name="control">the control record, or null (nothing happens)</param>
    /// <param name="extra">the 32-bit value passed through as words 10 and 11</param>
    /// <param name="mask">the status bits the caller reports; also word 2</param>
    /// <param name="data">up to seven words copied into words 3..9 (a 14-byte structure by value); missing words are 0</param>
    /// <param name="handler">the managed handler the control's +0x62 field designates; the field itself is a far pointer in the original</param>
    /// <returns>whether the handler was called (the original returns nothing)</returns>
    // orig: sub_39220 exe 0x2E620 asm; tests: GuiNotificationTests
    // C: (status & mask) is tested with TEST and JLE, so the result must be above zero as a signed word. The handler's result is discarded.
    // DIVERGENCE: the original brackets the call with sub_3591B / sub_358F3 (leave and re-enter the GUI drawing state); the host owns that state
    // (replaced.csv: per-renderer font selection). A control whose +0x62 field is set but whose handler the host did not supply is skipped.
    public static bool Send(string tag, GuiControlRecord? control, uint extra, ushort mask, ReadOnlySpan<ushort> data, Action<GuiMessage>? handler)
    {
        if (tag != GuiControlTag.Apfm || control is null || control.UserData == 0)
        {
            return false;
        }
        if ((short)(control.Status & mask) <= 0)
        {
            return false;
        }
        if (data.Length > DataWords)
        {
            throw new ArgumentException($"A notification copies {DataWords} words of data.", nameof(data));
        }
        if (handler is null)
        {
            return false;
        }
        var words = new ushort[GuiMessage.Words];
        words[0] = NotifyEvent;
        words[1] = (ushort)control.Id;
        words[2] = mask;
        data.CopyTo(words.AsSpan(3));
        words[10] = (ushort)extra;
        words[11] = (ushort)(extra >> 16);
        handler(new GuiMessage(words));
        return true;
    }
}
