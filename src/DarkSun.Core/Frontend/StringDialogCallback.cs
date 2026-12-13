using DarkSun.Core.World;

namespace DarkSun.Core.Frontend;

/// <summary>What the string dialog's window does for its callback: the input mode, the text window's own handler, and the redraws.</summary>
// orig: the window of the string dialog (3E5F:0008) and the primitives sub_29D26 (InterfaceModes.Apply: the input mode), sub_3D874 exe 0x32C74 (far 2D87:0004, the edit
// control's redraw), sub_364D8 exe 0x2B8D8 (the window's redraw) and sub_284FD exe 0x1D8FD (the display refresh); the handler is the dword 3E5F:0004 and the overlay
// routine at 0x0020 it names
public interface IStringDialogWindow
{
    /// <summary>The input mode of the GUI changes (the string dialog asks for mode 1: the text colours of a window with an edit field).</summary>
    void SetInputMode(int mode);

    /// <summary>Whether the text window installed a handler of its own that the dialog hands the messages it does not answer to.</summary>
    // orig: the dword 3E5F:0004 is not 0; UNCERTAIN: what the dword names is read from the test and the call that follows
    bool HasForwardHandler { get; }

    /// <summary>The message goes to the text window's handler (the 12 words by value).</summary>
    // orig: the near call at the overlay offset 0x0020 with the message copied onto the stack (0x18 bytes)
    void Forward(GuiMessage message);

    /// <summary>The edit control is drawn again.</summary>
    void RedrawEdit(int control);

    /// <summary>The window is drawn again: its frame and its controls.</summary>
    void RedrawWindow();

    /// <summary>The display is refreshed (force 1 draws at once).</summary>
    void Refresh(int force);
}

/// <summary>The callback of the string dialog's window: the line is accepted by escape, enter, space or the edit control, and everything else edits it.</summary>
// orig: overlay 185: sub_857B7 exe 0x7D717 (named symbolic assembly, read against it; the shared tail of the overlay at link 0BBE is the redraw); the window is the
// dialog of the ReadText opcode (GameWorld.OpenDialog with DialogKind.String); tests: StringDialogCallbackTests
public sealed class StringDialogCallback(Action accept, IStringDialogWindow window)
{
    /// <summary>The callback of a world's dialog: accepting the line sets <see cref="GameWorld.StringReady"/>.</summary>
    public StringDialogCallback(GameWorld world, IStringDialogWindow window)
        : this(() => (world ?? throw new ArgumentNullException(nameof(world))).StringReady = true, window)
    {
    }

    /// <summary>The edit control of the dialog.</summary>
    public const int EditControl = 0x1194;

    /// <summary>The control that only redraws.</summary>
    public const int RedrawControl = 0x300C;

    /// <summary>The key words that accept the line: escape, enter and space.</summary>
    public static ReadOnlySpan<int> AcceptKeys => [BiosKey.Escape, BiosKey.Enter, BiosKey.Space];

    private const int InputMode = 1;

    /// <summary>
    /// Handles a message of the dialog's window. A key of escape, enter or space, or a press of the edit control, accepts the line (the word DS:11B4 is set) and
    /// returns at once; a press with control 0 is not for the dialog; the control 0x300C sets the input mode; every other key or control sets the input mode and
    /// goes on to the text window's handler when it has one. Only those last two end with the edit control, the window and the display redrawn; any other event
    /// does nothing.
    /// </summary>
    /// <param name="message">the GUI message: the event in word 0, the control in word 1 and the BIOS key in word 6</param>
    /// <returns>0</returns>
    // orig: sub_857B7 exe 0x7D717 (message): the event 2 (a control): 0 returns at once; 0x1194 sets DS:11B4 = 1; 0x300C sets the input mode 1 (sub_29D26); any other control
    // sets the mode and, when the dword 3E5F:0004 is not 0, passes the message on; the event 6 (a key): 0x011B, 0x1C0D or 0x3920 sets DS:11B4 = 1, any other sets the mode and
    // passes the message on; the tail is sub_3D874 (the window, 0x1194), sub_364D8 (the window) and sub_284FD (1)
    // orig: the accept (L_0025) and any event but 2 and 6 jump to the overlay's link 0BBE, which is the routine's own `xor ax, ax; pop bp; retf` (L_00D7), not a
    // redraw: only the input-mode paths reach the tail (checked by the generated-input differential, contracts/differential/callbacks-v1)
    // C: the control id and the key word are compared as 16-bit words
    // DIVERGENCE: the window and the text window's handler are IStringDialogWindow's
    public int Handle(GuiMessage message)
    {
        switch (message.Event)
        {
            case GuiEvent.Control:
                switch (message.ControlId)
                {
                    case 0:
                        return 0;
                    case EditControl:
                        accept();
                        return 0;
                    case RedrawControl:
                        window.SetInputMode(InputMode);
                        break;
                    default:
                        Edit(message);
                        break;
                }
                break;
            case GuiEvent.Key:
                if (AcceptKeys.Contains(message.KeyWord))
                {
                    accept();
                    return 0;
                }
                Edit(message);
                break;
            default:
                return 0;
        }
        window.RedrawEdit(EditControl);
        window.RedrawWindow();
        window.Refresh(1);
        return 0;
    }

    private void Edit(GuiMessage message)
    {
        window.SetInputMode(InputMode);
        if (window.HasForwardHandler)
        {
            window.Forward(message);
        }
    }
}
