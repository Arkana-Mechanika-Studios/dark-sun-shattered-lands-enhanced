namespace DarkSun.Host.Sdl;

/// <summary>The stack's loop on the input a window queued, shared by the windows that drive a GUI stack of their own.</summary>
internal static class GuiInputPump
{
    /// <summary>Runs the stack's loop for the queued input: one message at a time, each followed by the display exchange (at most 64 passes).</summary>
    public static void Run(Presentation.Gui.GuiStack stack)
    {
        for (var pass = 0; pass < 64 && !stack.Input.IsEmpty; pass++)
        {
            stack.Step();
        }
    }
}
