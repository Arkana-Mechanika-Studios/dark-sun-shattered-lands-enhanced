using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

// The effect screen's window message callback (overlay 187).
public sealed partial class EffectScreen
{
    /// <summary>The first portrait control (0x2C24); a control from it up to the second of the screen buttons is a portrait or a screen button.</summary>
    public const int FirstPortrait = HudText.FirstPortraitControl;

    private const int EffectsButton = 0x2C2A;

    /// <summary>
    /// The window's message callback. A close request closes the screen, ends the dialog loop and answers -1. A key goes to the interface's main callback. A control message on a
    /// portrait goes to the portrait callback, on any other control but the effect screen's own button to the party strip's callback; the effect screen's own button
    /// does nothing. Every path but the close request ends with the input flushed and the answer 0.
    /// </summary>
    /// <param name="message">the GUI message: the event in word 0 and the control in word 1</param>
    /// <param name="hud">the interface's common callbacks</param>
    /// <param name="flush">empties the input queue</param>
    // orig: sub_86A0D exe 0x7EBED (symbolic assembly read against the disassembly; the jump table at overlay offset 0x669: the controls 0x2C24..0x2C27 to 4272:003E, 0x2C28 and 0x2C29 to
    // 4272:0043, 0x2C2A to the end): event 1 runs sub_8698A (Close), clears DS:11DA and answers -1; event 2 and event 6 push the closer 42D6:0025 (Close) and the message and call the
    // callback; event 6 always 4272:0020, event 2 by the control less 0x2C24 (unsigned: above 6 is 4272:0043); the end is sub_29325 and the answer 0
    // UNCERTAIN: that 42D6:0025 is the screen's closer sub_8698A (read from the stub table of the overlay)
    public int Message(GuiMessage message, IHudCallbacks hud, Action flush)
    {
        ArgumentNullException.ThrowIfNull(hud);
        ArgumentNullException.ThrowIfNull(flush);
        switch (message.Event)
        {
            case GuiEvent.Close:
                Close();
                World.Screens.ModalLoopRunning = false;
                return -1;
            case GuiEvent.Key:
                hud.Main(message, Close);
                break;
            case GuiEvent.Control:
                var index = (ushort)(message.ControlId - FirstPortrait);
                if (index < PartyRoster.Size)
                {
                    hud.Portrait(message, Close);
                }
                else if (message.ControlId != EffectsButton)
                {
                    hud.Strip(message, Close);
                }
                break;
        }
        flush();
        return 0;
    }
}
