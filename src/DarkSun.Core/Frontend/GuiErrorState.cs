namespace DarkSun.Core.Frontend;

/// <summary>
/// The GUI's last error: a code and a message text. The GUI routines record a failure here (a missing control, a resource that did not load) and the
/// caller collects it once with <see cref="Take"/>, which also resets it.
/// </summary>
// orig: the word DS:9DDA (state_4356_9DDA_wor_N_432deb) and the message buffer DS:9DDC; the reset text is the string at DS:3BE1
// UNCERTAIN: the routines that set the code and the message (the GUI's error reporters, such as find_control's missing-control report) are not ported; the
// setters here are for them and for tests. The buffer's size is not known, so the message is not cut.
public sealed class GuiErrorState
{
    /// <summary>The text the message is reset to: the empty string (the byte at DS:3BE1 of the program image is 0).</summary>
    public const string DefaultMessage = "";

    /// <summary>The error code of a control that the window does not have (the value the lookups store at DS:9DDA).</summary>
    public const int MissingControlCode = 0x10;

    /// <summary>The last error code (DS:9DDA); 0 when there is none.</summary>
    public int Code { get; set; }

    /// <summary>The last error message (DS:9DDC).</summary>
    public string Message { get; set; } = DefaultMessage;

    /// <summary>Records that a window has no button with an id: the code <see cref="MissingControlCode"/> and the text "BUTN" and the id as an unsigned word.</summary>
    /// <param name="id">the button id the caller asked for</param>
    // orig: the failure branch of button_get_state sub_3AAE6 exe 0x2FEE6 matched (and of button_set_label sub_3A9CA exe 0x2FDCA, button_set_icon sub_3AB5C exe 0x2FF5C): the
    // code 0x10 into DS:9DDA, then sprintf(DS:9DDC, "BUTN %u", id) with the format string at DS:3C73
    // C: "%u" prints the low 16 bits of the id as an unsigned number.
    public void ReportMissingButton(int id)
    {
        Code = MissingControlCode;
        Message = $"BUTN {(ushort)id}";
    }

    /// <summary>
    /// Hands out the last error and clears it: the code and the message are returned, then the code is set to 0 and the message to the default text.
    /// </summary>
    /// <param name="code">the error code</param>
    /// <param name="message">the error message</param>
    // orig: sub_35772 exe 0x2AB72 matched; tests: GuiErrorStateTests
    // C: the original writes the code through the caller's near pointer, copies the buffer to the caller's with strcpy, then clears the code and copies the
    // default text over the buffer; the C# returns both and resets the state. The routine returns nothing.
    public void Take(out int code, out string message)
    {
        code = Code;
        message = Message;
        Code = 0;
        Message = DefaultMessage;
    }
}
