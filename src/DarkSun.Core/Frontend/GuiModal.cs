namespace DarkSun.Core.Frontend;

/// <summary>Where a modal wait gets its messages: the host's event queue translated to the original's message words, blocking until one is there.</summary>
public interface IGuiMessageSource
{
    /// <summary>The next message for the window (the host pumps its events and draws while it waits).</summary>
    // orig: the message part of sub_35C75 exe 0x2B075 (gui_poll_message): the queued mouse packets and keys, with the button hits resolved to control ids
    GuiMessage Next();
}

/// <summary>The modal wait of a window.</summary>
// orig: modal_window_poll sub_35B4C exe 0x2AF4C (window far, output far); matching asm the unpublished byte-exact C reconstruction; the callers
// are the game-over service sub_862E9 and the other blocking windows
public static class GuiModal
{
    /// <summary>
    /// Waits for a message that ends the wait. Each message is stored in the output; one that carries a control id (word 1) or a second word (word 2), or is
    /// of kind 1, 4 or 5, ends the wait with 0 (the caller reads the output); any other goes to the window's callback by value, and a nonzero answer of
    /// the callback ends the wait with that value. A window with no callback therefore ignores a key: keys (kind 6, control 0) keep polling.
    /// </summary>
    /// <param name="callback">the window's callback, or null (the game-over window has none)</param>
    /// <param name="output">the last message polled</param>
    // orig: sub_35B4C exe 0x2AF4C: the loop calls sub_35C75 (the next message into the output), tests output +2 (word 1), +4 (word 2) and +0 (kinds 5, 1, 4) and
    // returns 0; else the 24-byte message goes to the dispatcher sub_35A17 (exe 0x2AE17), whose nonzero result is returned
    // (GuiDispatcher.Dispatch reproduces the routing of the dispatcher sub_35A4A that sub_35A17 calls; this loop's callback stands for it)
    // DIVERGENCE: the original first calls the global idle callback (DS:A11F) while no message is waiting and polls the system between messages (sub_3BF5E,
    // 2FC2:0308); the host's message source does that waiting
    public static int Run(IGuiMessageSource source, Func<GuiMessage, int>? callback, out GuiMessage output)
    {
        ArgumentNullException.ThrowIfNull(source);
        while (true)
        {
            output = source.Next();
            if (output[1] != 0 || output[2] != 0 || output[0] is GuiEvent.Five or GuiEvent.Close or GuiEvent.Four)
            {
                return 0;
            }
            var answer = callback?.Invoke(output) ?? 0;
            if (answer != 0)
            {
                return answer;
            }
        }
    }
}

/// <summary>The button flash of the front-end windows.</summary>
public static class GuiFlash
{
    /// <summary>
    /// Presses and releases a button a number of times: for each pass the button's state 4 then 5, each followed by a redraw-and-wait.
    /// </summary>
    // orig: the loops of the title callback sub_80180 exe 0x77C60 (three passes: sub_3A8EA(window, id, 4), sub_284FD(1), sub_3A8EA(window, id, 5), sub_284FD(1))
    public static void Press(GuiControls controls, int control, int passes, Action present)
    {
        ArgumentNullException.ThrowIfNull(controls);
        ArgumentNullException.ThrowIfNull(present);
        for (var pass = 0; pass < passes; pass++)
        {
            controls.SetState(control, 4);
            present();
            controls.SetState(control, 5);
            present();
        }
    }
}
