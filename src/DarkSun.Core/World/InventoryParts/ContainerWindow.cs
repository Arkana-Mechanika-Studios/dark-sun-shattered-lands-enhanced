using DarkSun.Core.Frontend;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>A window's message handler: the message's words (the kind, the control, the action, and the rest of the 24-byte record); the handler's answer.</summary>
public delegate int WindowMessageHandler(ReadOnlySpan<short> message);

/// <summary>The message handler of the six-cell container window (window 0x34BD).</summary>
// orig: overlay 158 sub_65DD8 exe 0x5BB18 (named symbolic assembly, read against it; the jump table at overlay link 0C01, six entries: 0BF7 0BC6 0BEE 0BEE
// 0B98 0B7B); tests: InterfaceWindowTests
public sealed class ContainerWindow(GameWorld world)
{
    /// <summary>The control whose actions close the container or arm it to be closed (the window's exit area).</summary>
    public const int ExitControl = 0x3391;

    /// <summary>The control that closes the container from the details window's message.</summary>
    public const int CloseControl = ScreenIds.CloseControl;

    private const int WindowClosing = 1;
    private const int DetailsMessage = 2;
    private const int ExitMessage = 5;
    private const int DefaultMessage = 6;
    private const int MessageKinds = 6;

    /// <summary>The world whose container this is.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>
    /// The handler messages of kind 6 are passed on to: the interface's common callback (the far entry 4272:0020 of overlay 176, which is sub_79E43).
    /// </summary>
    // DIVERGENCE: sub_79E43 (the HUD and main-window callback) is not ported; the host that has one attaches it here
    public WindowMessageHandler? DefaultHandler { get; set; }

    /// <summary>
    /// Handles a message of the container window. Kind 1 (the window is going away) closes the container and answers -1. Kind 2 closes the item details
    /// when a control is named, and the container when the control is 0x4396. Kind 5 on the control 0x3391: an action of 0x20 or 0x80 closes the container
    /// once it has been armed, and 0x40 arms it. Kind 6 goes to the default handler. Every kind but 1 then answers 0; so does any other kind, which does
    /// nothing else.
    /// </summary>
    // orig: sub_65DD8 exe 0x5BB18: the kind (arg 1) minus one, above 5 unsigned (kinds 0 and 7 up): the end; kind 1 sub_65E7D and AX = -1; kind 2: the
    // details window DS:40DF open and the control (arg 2) nonzero: sub_92316; the control 0x4396: sub_65E7D; kind 5: the control 0x3391 with the action
    // (arg 3) 0x20 or 0x80 and DS:05EA nonzero: sub_65E7D, and the action 0x40: DS:05EA = 1; kind 6: the 24-byte message to 4272:0020; the end: sub_29325
    // and AX = 0
    // sub_29325 flushes the keyboard queue (sub_3FCAD) after every message but the closing one, the unhandled kinds and the ignored events included (the differential
    // oracle, contracts/differential/inventory-creation-v1-23: 6,726 cases); the host gives it as FlushInput. The host's event queue is not touched
    // C: the kind is tested as an unsigned word after the decrement, so 0 is far above the table
    public int Callback(ReadOnlySpan<short> message)
    {
        var kind = message[0];
        if ((ushort)(kind - 1) >= MessageKinds)
        {
            FlushInput?.Invoke();
            return 0;
        }
        var control = (ushort)message[1];
        var action = (ushort)message[2];
        var state = World.Inventory.State;
        switch (kind)
        {
            case WindowClosing:
                World.Containers.Close();
                return -1;
            case DetailsMessage:
                if (World.ItemUse.DetailsOpen && control != 0)
                {
                    World.ItemUse.CloseDetails();
                }
                if (control == CloseControl)
                {
                    World.Containers.Close();
                }
                break;
            case ExitMessage when control == ExitControl:
                if ((action == GuiPointerAction.Release || action == GuiPointerAction.RightRelease) && state.SixCellState != 0)
                {
                    World.Containers.Close();
                }
                if (action == GuiPointerAction.Press)
                {
                    state.SixCellState = 1;
                }
                break;
            case DefaultMessage:
                DefaultHandler?.Invoke(message);
                break;
        }
        FlushInput?.Invoke();
        return 0;
    }

    /// <summary>Empties the keyboard queue (sub_29325, <c>InputQueue.FlushInput</c>); the host's, null for none.</summary>
    // orig: sub_29325 (InputQueue.FlushInput)
    public Action? FlushInput { get; set; }
}
