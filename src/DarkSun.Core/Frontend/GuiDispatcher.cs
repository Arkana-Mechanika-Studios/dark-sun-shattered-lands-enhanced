namespace DarkSun.Core.Frontend;

/// <summary>
/// The GUI's message dispatcher and its three global callback slots: the global handler, the idle callback and the scene callback. A message goes to the
/// window that last matched a shortcut, else to the global handler.
/// </summary>
/// <param name="windows">the open windows (their count decides whether a window can take the message)</param>
/// <param name="target">the window of the last matched shortcut (DS:A127), which takes the message first</param>
// the globals DS:A11B, DS:A11F and DS:A123 (state_4356_A11B_dwo_N_60bf4c, state_4356_A11F_dwo_N_4ee572, state_4356_A123_dwo_N_391e75) and the dispatch of
// sub_35A4A exe 0x2AE4A (below)
public sealed class GuiDispatcher(GuiWindowList windows, GuiKeyTarget target)
{
    private readonly GuiWindowList _windows = windows ?? throw new ArgumentNullException(nameof(windows));
    private readonly GuiKeyTarget _target = target ?? throw new ArgumentNullException(nameof(target));

    /// <summary>The global handler (DS:A11B): the callback that takes a message no window callback handles; new windows start with it as their message callback.</summary>
    public Func<GuiMessage, int>? GlobalHandler { get; private set; }

    /// <summary>The idle callback (DS:A11F): called by the dispatcher for message kind 3 while no message is waiting; null removes it.</summary>
    public Func<GuiMessage, int>? IdleCallback { get; private set; }

    /// <summary>The scene callback (DS:A123): set by the region and scene setup code and cleared with null.</summary>
    // UNCERTAIN: nothing ported reads this slot; its signature and its caller are not traced, so it holds the callback as given
    public object? SceneCallback { get; private set; }

    /// <summary>Stores the global handler.</summary>
    // orig: gui_set_global_handler sub_3572A exe 0x2AB2A matched; tests: GuiDispatcherTests
    public void SetGlobalHandler(Func<GuiMessage, int>? handler) => GlobalHandler = handler;

    /// <summary>Stores the idle callback.</summary>
    // orig: gui_set_idle_callback sub_35742 exe 0x2AB42 matched; tests: GuiDispatcherTests
    public void SetIdleCallback(Func<GuiMessage, int>? callback) => IdleCallback = callback;

    /// <summary>Stores the scene callback.</summary>
    // orig: gui_set_scene_callback sub_3575A exe 0x2AB5A matched; tests: GuiDispatcherTests
    public void SetSceneCallback(object? callback) => SceneCallback = callback;

    /// <summary>
    /// Hands a message to the callback that takes it and returns the callback's answer. Kind 3 goes to the idle callback (0 with none) and kind 1 answers -1
    /// without calling anything. With no open window every other message goes to the global handler as kind 3 (0 with none). Otherwise the message goes to
    /// the key target window's message callback; with no target or no callback there the target is cleared and the global handler gets the message as it is
    /// (0 with none). The callback gets its own copy of the message.
    /// </summary>
    // orig: gui_dispatch sub_35A4A exe 0x2AE4A asm; tests: GuiDispatcherTests
    // DIVERGENCE: the original saves the text context (sub_358F3) before each callback and restores it (sub_3591B) after; both are replaced by the renderers
    // (replaced.csv), which pass their drawing state explicitly
    // C: the message is passed by value, so the forced kind 3 is seen by the global handler only; a window callback that answers 0 ends the dispatch with 0
    // without trying the global handler; a kind 3 message answers the idle callback's result as it is, zero included
    public int Dispatch(GuiMessage message)
    {
        if (message.Event == GuiEvent.Idle)
        {
            return IdleCallback is null ? 0 : IdleCallback(message);
        }
        if (message.Event == GuiEvent.Close)
        {
            return -1;
        }
        if (_windows.Windows.Count == 0)
        {
            return GlobalHandler is null ? 0 : GlobalHandler(message.WithWord(0, 3));
        }
        if (_target.Window?.MessageCallback is { } callback)
        {
            return callback(message);
        }
        _target.Window = null;
        return GlobalHandler is null ? 0 : GlobalHandler(message);
    }

    /// <summary>
    /// Hands a message to the callback that takes it (<see cref="Dispatch"/>), then exchanges the display, and returns the callback's answer.
    /// </summary>
    /// <param name="message">the 24-byte message, passed by value</param>
    /// <param name="display">the display the pending exchange is made on</param>
    // orig: gui_dispatch wrapper sub_35A17 exe 0x2AE17 matched: v = sub_35A4A(message), then sub_3F3B7 (the display exchange), then v; tests: GuiDispatcherTests
    // DIVERGENCE: the display exchange sub_3F3B7 is the host's present (GuiInteraction.cs, replaced.csv rows sub_284FD and sub_71403)
    public int DispatchAndPresent(GuiMessage message, IGuiDisplay display)
    {
        ArgumentNullException.ThrowIfNull(display);
        var answer = Dispatch(message);
        display.Present();
        return answer;
    }
}
