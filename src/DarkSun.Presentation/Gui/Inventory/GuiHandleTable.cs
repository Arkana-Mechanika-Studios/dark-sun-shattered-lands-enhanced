using DarkSun.Core.Frontend;

namespace DarkSun.Presentation.Gui.Inventory;

/// <summary>
/// The functions the user fields of the AFPM controls designate. The original keeps a far pointer to the handler in the field at +0x62 of a control record; the rewrite keeps the exe
/// offset of the routine, and this table is what turns it back into the routine for the notifications of the window manager (<see cref="GuiManager.NotificationHandlers"/>).
/// </summary>
// orig: the dword at +0x62 of the AFPM control record, called by sub_39220 (GuiNotifications.Send) with the notification packet; the offsets are those of the routines (map.csv):
// sub_75F08 0x6CD48 (cells), sub_758B1 0x6C6F1 (inventory buttons), sub_8A8E0 0x82F20 (secondary cells), sub_78B2D 0x6FE3D (help line), sub_92390 exe 0x8B2B0 (item details),
// sub_91B15 0x8A8D5 (statistics items); tests: GuiCharacterScreensTests
// DIVERGENCE: the field holds the offset, not a far pointer; a handle nobody registered has no handler (the notification is dropped, as a null pointer would be)
public sealed class GuiHandleTable
{
    private readonly Dictionary<uint, Func<GuiMessage, int>> _handlers = [];

    /// <summary>Registers the routine a handle stands for (a second registration replaces the first: the newest screen's world owns the handle).</summary>
    /// <param name="handle">the exe offset of the routine</param>
    /// <param name="handler">the routine</param>
    public void Register(uint handle, Func<GuiMessage, int> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handlers[handle] = handler;
    }

    /// <summary>The routine a handle designates, or null.</summary>
    public Func<GuiMessage, int>? Find(uint handle) => _handlers.GetValueOrDefault(handle);

    /// <summary>The handler of a control for the window manager: the routine its user field designates.</summary>
    /// <param name="control">the control record</param>
    /// <returns>the notification handler, or null for a control with no (or an unknown) handle</returns>
    public Action<GuiMessage>? Resolve(GuiControlRecord control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.UserData != 0 && Find(control.UserData) is { } handler ? message => handler(message) : null;
    }
}
