namespace DarkSun.Core.Frontend;

/// <summary>
/// The GUI's run loop: the first call starts the GUI (the pointer is read, the cursor put under it and drawn), and in the polling mode messages are fetched and dispatched until a
/// handler ends the run.
/// </summary>
/// <param name="services">the GUI's shared services: the flag word, the cursor, the pointer state and the error state</param>
/// <param name="dispatcher">the dispatcher the messages go to</param>
/// <param name="source">the message source the modal wait polls (the poll sub_35C75, <see cref="GuiPoll"/>, behind the host's waiting)</param>
/// <param name="pointerPosition">the host's mouse position (replaced.csv: sub_411AE is the host's mouse read)</param>
// orig: gui_run sub_3595C exe 0x2AD5C matched; the flag bits are DS:9E18 bit 0x10 (started) and 0x20 (stop); the callees are sub_411AE (the host's mouse position, replaced),
// sub_3964D (GuiCursor.Draw), sub_35B4C (GuiModal.Run) and sub_35A17 (GuiDispatcher.DispatchAndPresent); the font and context pair sub_358F3 / sub_3591B around the work is the
// per-renderer font selection (replaced.csv); tests: GuiRunTests
public sealed class GuiRun(GuiManagerServices services, GuiDispatcher dispatcher, IGuiMessageSource source, Func<(int X, int Y)> pointerPosition)
{
    /// <summary>The mode that only starts the GUI.</summary>
    public const int StartOnly = 2;

    /// <summary>The mode that starts the GUI and runs the message loop.</summary>
    public const int Loop = 1;

    /// <summary>The error code of a mode that is neither.</summary>
    // UNCERTAIN: the meaning of 0x15; the routine stores it at DS:9DDA
    public const int BadModeCode = 0x15;

    private const ushort StartedFlag = 0x10;
    private const ushort StopFlag = 0x20;

    private readonly GuiManagerServices _s = services ?? throw new ArgumentNullException(nameof(services));
    private readonly GuiDispatcher _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    private readonly IGuiMessageSource _source = source ?? throw new ArgumentNullException(nameof(source));
    private readonly Func<(int X, int Y)> _pointerPosition = pointerPosition ?? throw new ArgumentNullException(nameof(pointerPosition));

    /// <summary>
    /// Starts the GUI the first time (the flag bit 0x10 is clear): the pointer position becomes the mouse position and the cursor's, the press state is cleared, the cursor is
    /// drawn and the bit is set. Then, by mode: 2 returns 0; 1 polls a message (<see cref="GuiModal.Run"/> with no window) and dispatches it until the poll's answer is not 0, a
    /// close message comes (returns 0), the dispatcher answers nonzero (returns 0) or the stop bit 0x20 is set (the bit is cleared and 0 returned); any other mode sets the error
    /// code 0x15 and returns -1.
    /// </summary>
    /// <param name="mode">1, 2 or an error</param>
    /// <returns>0, the modal wait's nonzero answer, or -1 for a bad mode</returns>
    // orig: sub_3595C exe 0x2AD5C matched: the start; a0 == 2 returns 0; a0 == 1 loops on sub_35B4C(0, out): a nonzero answer is returned; otherwise kind 1 returns 0, and the dispatcher
    // (sub_35A17) answering nonzero returns the poll's answer (0); a zero answer returns to the loop unless the stop bit is set
    // C: the answer returned after the dispatcher's nonzero answer is the poll's (a0), which is 0 there, not the dispatcher's
    public int Run(int mode)
    {
        if ((_s.Interaction.Flags & StartedFlag) == 0)
        {
            var (x, y) = _pointerPosition();
            _s.Cursor.MouseX = (short)x;
            _s.Cursor.MouseY = (short)y;
            _s.Cursor.X = _s.Cursor.MouseX;
            _s.Cursor.Y = _s.Cursor.MouseY;
            _s.Pointer.PressState = GuiPointerState.Idle;
            _s.Cursor.Draw();
            _s.Interaction.Flags |= StartedFlag;
        }
        if (mode == StartOnly)
        {
            return 0;
        }
        if (mode != Loop)
        {
            _s.Errors.Code = BadModeCode;
            return -1;
        }
        while (true)
        {
            var answer = GuiModal.Run(_source, null, out var message);
            if (answer != 0)
            {
                return answer;
            }
            if (message.Event == GuiEvent.Close)
            {
                return 0;
            }
            if (_dispatcher.DispatchAndPresent(message, _s.Display) != 0)
            {
                return answer;
            }
            if ((_s.Interaction.Flags & StopFlag) != 0)
            {
                _s.Interaction.Flags = (ushort)(_s.Interaction.Flags & ~StopFlag);
                return 0;
            }
        }
    }
}
