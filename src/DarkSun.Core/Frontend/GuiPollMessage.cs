namespace DarkSun.Core.Frontend;

/// <summary>The next message of a window: the shape of <see cref="GuiPoll.Poll"/>, which a modal loop of a screen's opener runs.</summary>
/// <param name="filter">the window the poll is for, or null for any</param>
/// <param name="message">the message polled</param>
/// <returns>0, -1, or the global handler's answer</returns>
// orig: sub_35C75 exe 0x2B075 (gui_poll_message, window far, output far)
public delegate int GuiPollMessage(GuiOpenWindow? filter, out GuiMessage message);
