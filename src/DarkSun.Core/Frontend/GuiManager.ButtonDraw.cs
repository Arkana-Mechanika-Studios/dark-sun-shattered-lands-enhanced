namespace DarkSun.Core.Frontend;

// The draw of a button found by its id: the pair of calls the overlays make to redraw a button of their window (find the control, draw it).
public sealed partial class GuiManager
{
    /// <summary>Draws a button of a window's controls in a mode, as the overlays redraw their buttons: the control is found by its tag and id and drawn.</summary>
    /// <param name="controls">The controls of the window the button belongs to.</param>
    /// <param name="id">The button's id.</param>
    /// <param name="mode">The draw mode (0 normal, 1 pressed, 2 the hover mode).</param>
    /// <returns>The draw's answer (0, or -1 when the frame could not be drawn); -1 for a window that has no such button.</returns>
    // the pair sub_3A5F6 (GuiControls.DrawButton) called on the result of sub_357AE (GuiControls.Find) with the tag 'NTUB' (0x4E545542, "BUTN" in
    // memory), as sub_8B01D calls them for its two buttons; the draw context, the colours and the control under the pointer are the manager's
    // DIVERGENCE: the original passes the control of a failed lookup (a null) to the draw; a window without the button answers -1 here and draws nothing
    public int DrawButton(GuiControls controls, int id, int mode)
    {
        ArgumentNullException.ThrowIfNull(controls);
        return controls.Find(GuiControlTag.Button, id) is { } button ? controls.DrawButton(button, mode, ControlUnderPointer, Draw) : -1;
    }
}
