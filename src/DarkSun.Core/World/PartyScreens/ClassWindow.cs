using DarkSun.Core.Frontend;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The class selection window of the class picker (overlay 196): the window in which a party member picks the class to add, with its button messages
/// (ClassWindow.Message.cs) and its closing.
/// </summary>
// orig: overlay 196: sub_8E3CF exe 0x86C1F (matched C); the window pointer is 40B0:0004; tests: ClassWindowTests
// UNCERTAIN: "class selection window" is the verdict's name for it (the buttons 0x4396 to 0x439E turn into class numbers in the message callback sub_8E2EF)
public sealed partial class ClassWindow(GameWorld world)
{
    /// <summary>The world whose screen the window belongs to.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>Whether the window exists (its pointer is not null).</summary>
    // orig: 40B0:0004
    public bool IsOpen { get; set; }

    /// <summary>Whether another window is active, so that closing this one leaves the screen as it is.</summary>
    // orig: the active window pointer DS:11A4 is not null
    // DIVERGENCE: the rewrite's screens each know their own window and do not hold DS:11A4 (CommandBarWindow.Close), so the host that opens the class selection over an
    // active window sets this
    public bool ActiveWindowOpen { get; set; }

    /// <summary>The GUI dispatcher whose idle callback the window had set; none means the idle callback is not held.</summary>
    public GuiDispatcher? Dispatcher { get; set; }

    /// <summary>
    /// Closes the window: the idle callback is cleared, the window is taken away unless another window is active, and its pointer is cleared.
    /// </summary>
    // orig: sub_8E3CF exe 0x86C1F (matched C): the display hold (sub_2853B, replaced); sub_79C49 with the window callback 37BB:0012 (replaced: the callbacks are
    // dispatched directly); sub_35742 (GuiDispatcher.SetIdleCallback) with 0; when DS:11A4 is 0, sub_7BA9D (the per-frame redraw, replaced) and sub_6BC8F (window 40B0:0004,
    // 1); the pointer is cleared; sub_284FD (1) (replaced: the host's present)
    // C: sub_6BC8F answers 0 for a null window and does nothing, so a window that is not open is not closed again
    public void Close()
    {
        Dispatcher?.SetIdleCallback(null);
        if (!ActiveWindowOpen && IsOpen)
        {
            World.PartyPresentation.CloseClassWindow();
        }
        IsOpen = false;
    }
}
