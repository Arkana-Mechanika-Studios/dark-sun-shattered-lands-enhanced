namespace DarkSun.Core.Frontend;

// Changing what a button of the window shows: its label and its icon. Both redraw the button in the hover mode.
public sealed partial class GuiOpenWindow
{
    /// <summary>The window flags (word +0x9E) that mean the window is shown: 8 or 0x10; a changed button is redrawn only then.</summary>
    public const int ShownFlags = 0x18;

    private const int ButtonDrawMode = 2;
    private const ushort RedrawStates = 8 | 0x10;

    /// <summary>
    /// Sets a button's label: the new text is copied over the old label, as many characters as the old label has (the label never grows or shrinks, since its length byte is not changed),
    /// and the button is drawn again when the window's state flags 8 or 0x10 are set.
    /// </summary>
    /// <param name="id">the button's id</param>
    /// <param name="text">the new label, one char per original byte; a longer text is cut to the old length</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="underMouse">the control under the mouse (the dword DS:A14F), or null</param>
    /// <param name="errors">the GUI error state a missing button is reported to</param>
    /// <returns>0, or -1 when the window has no such button or the button could not be drawn (the drawing context is then left set to the window)</returns>
    // orig: button_set_label sub_3A9CA exe 0x2FDCA asm; tests: GuiButtonSetterTests
    // C: the context is saved, the clip list loaded from the window and the origin set to the window's before the button is looked up, so a missing button (code 0x10, the text "BUTN" and the
    // id as an unsigned word, as GuiErrorState.ReportMissingButton) leaves the context set. The text is copied (strcpy) to a local buffer of 80-odd bytes and the first n bytes of that buffer
    // go to the label, n being the label's length byte: a text longer than n loses its end, a shorter one leaves its terminator in the label and, behind it, the local buffer's old bytes
    // (stack residue). The draw is made when (flags & 8) or (flags & 0x10) is set (the low flag bits of the window are its state: 8 shown, 0x10 the active window); its answer, when it
    // is not 0, is -1 and nothing is restored.
    // DIVERGENCE: the bytes behind the terminator of a shorter text are NUL here (the label has the old length padded with NUL; the label is a C string for every reader). A text longer than
    // the local buffer overruns it in the original.
    public int SetButtonLabel(int id, string text, GuiDrawServices draw, GuiControlRecord? underMouse, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(errors);
        var saved = new SavedDrawContext();
        draw.Context.Save(saved);
        draw.Context.LoadClip(Clip);
        draw.Context.SetOrigin(X, Y);
        if (Controls.Button(id) is not { } button)
        {
            errors.ReportMissingButton(id);
            return -1;
        }
        var length = Math.Min(button.Label.Length, 255);
        var copied = text.Length > length ? text[..length] : text;
        var nul = copied.IndexOf((char)0);
        if (nul >= 0)
        {
            copied = copied[..nul];
        }
        button = Controls.Update(button, b => b with { Label = copied.PadRight(length, (char)0) });
        if ((Flags & RedrawStates) != 0 && Controls.DrawButton(button, ButtonDrawMode, underMouse, draw) != 0)
        {
            return -1;
        }
        draw.Context.Restore(saved);
        return 0;
    }

    /// <summary>
    /// Sets a button's icon: the ICON resource is loaded, passed through the recolour gate and stored in the button with its id, and the button is drawn again. An id of 0 does nothing.
    /// </summary>
    /// <param name="id">the button's id</param>
    /// <param name="icon">the id of the ICON resource</param>
    /// <param name="resources">the resource loader and recolour gate</param>
    /// <param name="draw">the drawing context, cursor, colours and shape and text drawing</param>
    /// <param name="underMouse">the control under the mouse (the dword DS:A14F), or null</param>
    /// <param name="errors">the GUI error state a missing button or icon is reported to</param>
    /// <returns>0 (also for the icon id 0), -1 when the window has no such button, the icon did not load or the gate refused it, otherwise the answer of the button's drawing</returns>
    // orig: button_set_icon sub_3AB5C exe 0x2FF5C asm; tests: GuiButtonSetterTests
    // C: the button is looked up first (a missing button: code 0x10 and "BUTN" with the id as an unsigned word), then the id 0 is tested (a word). An icon that did not load leaves the text
    // "ICON" and the id as an unsigned word without an error code. The button's old icon is freed and the new one and its id stored; the icon's position (IconX, IconY) is not worked out
    // again, so the icon is drawn where the old one was. The drawing is the button draw in mode 2, whose answer is the result (a window below the shown state draws nothing and answers 0).
    // DIVERGENCE: the old icon's memory is the runtime's (replaced.csv sub_3FB3C).
    public int SetButtonIcon(int id, int icon, IGuiResources resources, GuiDrawServices draw, GuiControlRecord? underMouse, GuiErrorState errors)
    {
        ArgumentNullException.ThrowIfNull(resources);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(errors);
        if (Controls.Button(id) is not { } button)
        {
            errors.ReportMissingButton(id);
            return -1;
        }
        var iconId = (ushort)icon;
        if (iconId == 0)
        {
            return 0;
        }
        var bitmap = resources.LoadBitmap(GuiControlTag.Icon, iconId);
        if (bitmap is null)
        {
            errors.Message = $"{GuiControlTag.Icon} {iconId}";
            return -1;
        }
        if (resources.Prepare(bitmap) != 0)
        {
            return -1;
        }
        button = Controls.Update(button, b => b with { Icon = bitmap, IconId = iconId });
        return Controls.DrawButton(button, ButtonDrawMode, underMouse, draw);
    }
}
