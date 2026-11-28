using DarkSun.Core.Frontend;
using DarkSun.Presentation.Gui;

namespace DarkSun.Host.Sdl;

/// <summary>
/// What the in-game interface (the frame, the panels, the name plates, the command bar, the combat bubbles) gives the world window, which owns the main loop: the window calls these hooks
/// where the original's main loop reaches the interface, and the interface builds itself on the session's stack (<c>GuiInterface</c>, the interface part of the wiring).
/// </summary>
// orig: the interface is drawn by the scene's redraw after the view (sub_2956E and the panel painters), its command bar is a window on the GUI stack (sub_6B8E7) whose callbacks reach the
// loop as messages, and the idle pump 0x1CA61 refreshes it; the host wires them here
// What the window expects of an implementation: Draw is called every frame after the world has been drawn on the page and before the overlays (the character screens, the automap, the
// save menu) are put over it; Handle is called for every message the stack polled, before the window routes it, and returns true when the interface took it (the window then neither
// routes nor dispatches it); Covers tells the scene's mouse handler that a screen point belongs to the interface, so a click there does not walk the party (a point inside an open stack
// window, the command bar included, is already declined by the window list and need not be covered); Tick is the idle pass.
// What GuiInterface (the interface work) must provide, exactly: (1) Draw(stack): paint the frame, panels, name plates and combat bubbles onto stack's page with stack.Drawing only (never a
// second surface, never Present); it must be idempotent per frame since the window may redraw twice (the scroll and the overlays). (2) Handle(message): the window passes every GuiMessage
// the stack polled (events 6 = key, mouse events as GuiPoll yields them) BEFORE its own routing; return true only for messages the interface consumed, else false so the world's hot keys
// and clicks still run. The command bar's button callbacks arrive here as messages. (3) Covers(x, y): true for screen points of the frame / panels that are NOT inside an open stack window
// (open windows are already excluded by the window list); a covered point never walks the party and never changes the input mode. (4) Tick(): the idle pump 0x1CA61's interface share
// (refreshing the bars and bubbles); called once per window idle step, never blocking. The window sets WorldWindow.Interface; null means no interface (the bare world, as today).
internal interface IWorldInterface
{
    /// <summary>Draws the interface onto the stack's page over the world just drawn there.</summary>
    void Draw(GuiStack stack);

    /// <summary>Takes a polled message first; true when it was the interface's.</summary>
    bool Handle(GuiMessage message);

    /// <summary>Whether a screen point lies on the interface (the frame, a panel), not on the world view.</summary>
    bool Covers(int x, int y);

    /// <summary>One idle pass.</summary>
    void Tick();

    /// <summary>The pointer moved to a screen point (the frame panel lights while the pointer is on it).</summary>
    void PointerMoved(int x, int y)
    {
    }

    /// <summary>A mouse button was pressed at a screen point; true when the interface (the frame panel) took it.</summary>
    bool Press(int x, int y, bool right) => false;

    /// <summary>The look mode's click on an object, once the sight and the reach are checked: opens the object's action menu; true when the interface took it.</summary>
    bool OpenObject(int handle) => false;

    /// <summary>Puts up a message in the message window over the scene and returns when it is dismissed.</summary>
    void Message(string text)
    {
    }
}
