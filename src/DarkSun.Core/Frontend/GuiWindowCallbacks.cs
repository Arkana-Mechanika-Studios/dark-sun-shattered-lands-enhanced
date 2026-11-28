namespace DarkSun.Core.Frontend;

/// <summary>The setters of a window's three callback slots.</summary>
public static class GuiWindowCallbacks
{
    /// <summary>Stores the window's message callback (the slot at +0xF5); a null window changes nothing. Returns 0.</summary>
    // orig: window_set_callback sub_36BA7 exe 0x2BFA7 matched; tests: GuiWindowCallbackTests
    public static int SetMessageCallback(GuiOpenWindow? window, Func<GuiMessage, int>? callback)
    {
        if (window is not null)
        {
            window.MessageCallback = callback;
        }
        return 0;
    }

    /// <summary>Stores the window's after-controls callback (the slot at +0xF9); a null window changes nothing. Returns 0.</summary>
    // orig: window_set_callback sub_36BD7 exe 0x2BFD7 matched; tests: GuiWindowCallbackTests
    public static int SetAfterControlsCallback(GuiOpenWindow? window, Func<GuiOpenWindow, int>? callback)
    {
        if (window is not null)
        {
            window.AfterControlsCallback = callback;
        }
        return 0;
    }

    /// <summary>Stores the window's before-controls callback (the slot at +0xFD); a null window changes nothing. Returns 0.</summary>
    // orig: window_set_callback sub_36C07 exe 0x2C007 matched; tests: GuiWindowCallbackTests
    public static int SetBeforeControlsCallback(GuiOpenWindow? window, Func<GuiOpenWindow, int>? callback)
    {
        if (window is not null)
        {
            window.BeforeControlsCallback = callback;
        }
        return 0;
    }
}
