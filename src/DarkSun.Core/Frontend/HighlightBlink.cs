using System.Buffers.Binary;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The blink of the text highlight: a counter that runs while a highlight is on, and each time it reaches the duration of the phase the highlight is in, the highlight
/// switches to the other phase and a redraw message is posted to the input queue.
/// </summary>
/// <param name="highlight">the highlight, whose mode is the phase (1 and 2) or off (0)</param>
/// <param name="queue">the input queue the redraw message is posted to</param>
// orig: sub_3D6AB exe 0x32AAB matched; the cells DS:A19F, DS:A1A1, DS:A1A5 and DS:A1A7 beside the highlight's mode DS:A1A3 (GuiEboxHighlight.Mode); the post is sub_3FE5A
// (InputQueue.Append); tests: HighlightBlinkTests
public sealed class HighlightBlink(GuiEboxHighlight highlight, InputQueue queue)
{
    /// <summary>The event kind of the message the blink posts.</summary>
    // orig: the word 4 the matched C stores first in its message
    public const short MessageKind = 4;

    /// <summary>The message's length in bytes: the seven words of the stack record the original posts.</summary>
    public const short MessageLength = 14;

    /// <summary>The message's third word.</summary>
    // UNCERTAIN: the meaning of 0xCC; the message is read by the poll, which is not ported
    public const short MessageSecond = 0xCC;

    private readonly GuiEboxHighlight _highlight = highlight ?? throw new ArgumentNullException(nameof(highlight));
    private readonly InputQueue _queue = queue ?? throw new ArgumentNullException(nameof(queue));

    /// <summary>How many ticks the first phase (mode 1) lasts.</summary>
    // orig: word DS:A19F (state_4356_A19F)
    // UNCERTAIN: the name; the code that sets the durations is not ported
    public short OnDuration { get; set; }

    /// <summary>How many ticks the second phase (mode 2) lasts.</summary>
    // orig: word DS:A1A1 (state_4356_A1A1)
    public short OffDuration { get; set; }

    /// <summary>The ticks counted in the phase so far.</summary>
    // orig: word DS:A1A5 (state_4356_A1A5)
    public ushort Counter { get; set; }

    /// <summary>While nonzero the blink does not run and the counter does not advance.</summary>
    // orig: word DS:A1A7 (state_4356_A1A7)
    // UNCERTAIN: the name
    public short Paused { get; set; }

    /// <summary>
    /// One tick. Nothing happens while the highlight is off or the blink is paused. Otherwise the counter goes up, and when it has reached the duration of the phase the
    /// counter is cleared, the mode becomes the other phase and a message {4, 14, 0xCC, 0 for the move to phase 2 or 1 for the move to phase 1} is posted.
    /// </summary>
    /// <returns>0 always</returns>
    // orig: sub_3D6AB exe 0x32AAB matched: DS:A1A3 or DS:A1A7 gate; DS:A1A5 is incremented; mode 1 compares the counter with DS:A19F, mode 2 with DS:A1A1 (unsigned compares of the
    // counter with the signed duration words); a mode that is neither passes both and posts the message with its fourth word unset
    // C: the comparison is unsigned, so a negative duration is a huge number the counter reaches only after wrapping
    // UNCERTAIN: the fourth word of the message for a mode other than 1 and 2 is stack garbage in the original; zero here. Words five to seven are never set (zero)
    // DIVERGENCE: a full queue refuses the message (InputQueue.Append answers -1 and sets its error word); the original ignores the answer, as does this
    public int Tick()
    {
        if (_highlight.Mode == 0 || Paused != 0)
        {
            return 0;
        }
        Counter++;
        short detail = 0;
        switch (_highlight.Mode)
        {
            case 1:
                if (Counter < (ushort)OnDuration)
                {
                    return 0;
                }
                Counter = 0;
                _highlight.Mode = 2;
                detail = 0;
                break;
            case 2:
                if (Counter < (ushort)OffDuration)
                {
                    return 0;
                }
                Counter = 0;
                _highlight.Mode = 1;
                detail = 1;
                break;
        }
        var message = new byte[MessageLength];
        BinaryPrimitives.WriteInt16LittleEndian(message, MessageKind);
        BinaryPrimitives.WriteInt16LittleEndian(message.AsSpan(2), MessageLength);
        BinaryPrimitives.WriteInt16LittleEndian(message.AsSpan(4), MessageSecond);
        BinaryPrimitives.WriteInt16LittleEndian(message.AsSpan(6), detail);
        _queue.Append(message);
        return 0;
    }
}
