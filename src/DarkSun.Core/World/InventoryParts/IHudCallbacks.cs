using DarkSun.Core.Frontend;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The three common callbacks of the interface (overlay 176) that the windows of the screens forward their messages to: the main one, the one for an empty party slot and the one for
/// the party strip. Each takes the message and the function that closes the window the message came from.
/// </summary>
// orig: the far entries 4272:0020 (sub_79E43 exe 0x71153), 4272:003E (sub_79821 exe 0x70B31) and 4272:0043 (sub_7929B exe 0x705AB); every caller pushes the far address of its own closer
// before the 24-byte message, so the callbacks find it as the word after the message ([bp + 0x1E])
public interface IHudCallbacks
{
    /// <summary>The main callback: keys and the window controls every screen shares.</summary>
    /// <param name="message">the GUI message</param>
    /// <param name="close">closes the window the message came from, or null when the caller has none to give</param>
    /// <returns>the callback's answer</returns>
    int Main(GuiMessage message, Action? close);

    /// <summary>The callback for a click on a portrait: a right click opens the menu of the slot (an empty one offers a new or an existing character, a member its own choices).</summary>
    /// <param name="message">the GUI message</param>
    /// <param name="close">closes the window the message came from, or null</param>
    /// <returns>the callback's answer</returns>
    int Portrait(GuiMessage message, Action? close);

    /// <summary>The callback for the party strip: the portraits, the selection frames and the buttons that switch screens.</summary>
    /// <param name="message">the GUI message</param>
    /// <param name="close">closes the window the message came from, or null</param>
    /// <returns>the callback's answer</returns>
    int Strip(GuiMessage message, Action? close);
}
