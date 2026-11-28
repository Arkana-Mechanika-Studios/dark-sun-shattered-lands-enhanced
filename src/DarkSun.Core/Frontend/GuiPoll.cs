using System.Buffers.Binary;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The GUI's message poll: the next input record of the queue turned into a GUI message. A key goes to the text box that has the keyboard or is looked up in the active
/// window's menus, accelerators and button hotkeys and becomes a control message; a mouse packet is resolved by the pointer routines to a control; the highlight's blink message
/// moves the highlight; the idle record (an empty queue) is the idle message.
/// </summary>
/// <param name="manager">the GUI manager, whose menu lookup and mouse handler the poll calls</param>
/// <param name="services">the GUI's shared services</param>
/// <param name="dispatcher">the dispatcher, whose global handler a kind 15 record goes to</param>
/// <param name="queue">the input queue</param>
// orig: gui_poll_message sub_35C75 exe 0x2B075 (symbolic assembly, read against the disassembly: the near code after the final return is part of the function and the far calls
// are 2705:139F sub_383EF exe 0x2D7EF, 2BC4:000E sub_3BC4E exe 0x3104E, 2A1D:0BF8 sub_3ADC8 exe 0x301C8, 28D1:0004 sub_38D14 exe 0x2E114, 2BF9:0D53 sub_3CCE3 exe 0x320E3 and
// 2FC2:02EE sub_3FF0E exe 0x3530E); tests: GuiPollTests
public sealed class GuiPoll(GuiManager manager, GuiManagerServices services, GuiDispatcher dispatcher, InputQueue queue)
{
    /// <summary>The message kind of the poll when it found nothing to report: the idle message.</summary>
    public const int Idle = GuiEvent.Idle;

    // the record kinds of the queue
    private const short NoRecord = 0;
    private const short KeyRecord = 1;
    private const short MouseRecord = 2;
    private const short IdleRecord = 3;
    private const short HighlightRecord = 4;
    private const short GlobalRecord = 0xF;

    private const ushort MenuModeFlag = 2;
    private const ushort HighlightMessage = 0xCC;
    private const int RecordWords = 7;
    private const int RecordBytes = RecordWords * 2;
    private const int RecordFirstWord = 3;

    private readonly GuiManager _manager = manager ?? throw new ArgumentNullException(nameof(manager));
    private readonly GuiManagerServices _s = services ?? throw new ArgumentNullException(nameof(services));
    private readonly GuiDispatcher _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    private readonly InputQueue _queue = queue ?? throw new ArgumentNullException(nameof(queue));

    /// <summary>
    /// Polls once. Records are taken off the queue until one makes a message: the message is written to <paramref name="message"/> and the result is 0 (or the global handler's answer
    /// for the records of kind 15, the pointer routines' failure for none, or -1 when a text box's key failed).
    /// </summary>
    /// <param name="filter">the window the poll is for: a key or a click is looked up only in that window; null for any</param>
    /// <param name="message">the message: word 0 its kind (2 a control or command in word 1, 3 idle, 6 a key not taken by a lookup, 1 the global record), the raw seven words of the
    /// record from word 3</param>
    /// <returns>0, -1, or the global handler's answer</returns>
    // orig: sub_35C75 exe 0x2B075 asm: the output starts as kind 2 with words 1, 2 and the dword at +0x14 zero; each pass takes a record (sub_3FFAC), copies its 14 bytes to +6 and
    // goes by the record's kind: 0 the idle message (kind 3, the copy again); 1 a key; 3 returns; 15 the global record; 4 the highlight message; 2 a mouse packet; any other kind is
    // dropped and the next record taken
    // C: the key record: with bit 2 of the GUI flags and the Escape key the staged record is appended (sub_3FF0E) and the next taken; with a highlight on and (no filter or the
    // highlight's target is the filter) and a box, the box's key handler takes the key (answer -1 ends the poll with -1; a pending command makes the message {word 1 the command, the
    // box's window in the dword}, otherwise the next record is taken); without it the active window (when no highlight is on and no filter or it is the filter) is searched by its
    // menus, its accelerators (flag 0x80) and its button hotkeys (flag 0x40), a hit ending the poll with word 1 set; otherwise the key target is cleared and the kind is 6. The
    // highlight record needs its third word to be 0xCC and takes the fourth: 0 removes the highlight, 1 draws its caret (the answer of that draw is the poll's), another value ends the
    // poll with 0 and the kind unchanged; the mouse packet's answer goes to word 1 (0 takes the next record) and the pointer routines' toggle word to word 2.
    // C: words are unsigned 16-bit; the answers -1 are 0xFFFF in the words
    // UNCERTAIN: the record the idle message copies: the original copies its stack buffer, which the queue did not write, so it holds stale stack bytes; zeros here
    // DIVERGENCE: the dwords of the message at +0x14 (the window of a box or the window under the pointer) are the window's id, as the other notifications carry (a far pointer in the original).
    // The output is never null. A queue that is not installed answers -1 for every record in the original, which then loops without end; here it throws.
    public int Poll(GuiOpenWindow? filter, out GuiMessage message)
    {
        var words = new ushort[GuiMessage.Words];
        words[0] = GuiEvent.Control;
        var record = new byte[24];
        while (true)
        {
            Array.Clear(record);
            var kind = _queue.Dequeue(record);
            if (!_queue.Installed)
            {
                throw new InvalidOperationException("The input queue is not installed; the original's poll would loop for ever.");
            }
            Copy(record, words);
            switch (kind)
            {
                case NoRecord:
                    words[0] = GuiEvent.Idle;
                    Copy(record, words);
                    return Done(words, out message, 0);
                case KeyRecord:
                    if (Key(filter, words, record, out var keyAnswer))
                    {
                        return Done(words, out message, keyAnswer);
                    }
                    continue;
                case IdleRecord:
                    return Done(words, out message, 0);
                case GlobalRecord:
                    return Done(words, out message, Global(words));
                case HighlightRecord:
                    if (RecordWord(record, 2) == HighlightMessage)
                    {
                        var state = RecordWord(record, 3);
                        var highlight = _s.Highlight;
                        if (state == 0)
                        {
                            return Done(words, out message, highlight.Remove(highlight.Box));
                        }
                        if (state == 1)
                        {
                            return Done(words, out message, highlight.DrawCaret(highlight.Box, _s.Cursor.Page, _s.Draw.Context, _s.Draw.Shapes, _s.Draw.Colors, _s.Errors));
                        }
                        return Done(words, out message, 0);
                    }
                    continue;
                case MouseRecord:
                    var packet = new ushort[RecordWords];
                    for (var k = 0; k < RecordWords; k++)
                    {
                        packet[k] = RecordWord(record, k);
                    }
                    words[1] = (ushort)_manager.HandleMouse(packet);
                    if (words[1] == 0)
                    {
                        continue;
                    }
                    words[2] = (ushort)_s.Interaction.ButtonToggleResult;
                    return Done(words, out message, 0);
            }
        }
    }

    // the key record; true when the poll ends with the answer
    private bool Key(GuiOpenWindow? filter, ushort[] words, byte[] record, out int answer)
    {
        answer = 0;
        var key = RecordWord(record, 3);
        var highlight = _s.Highlight;
        if ((_s.Interaction.Flags & MenuModeFlag) != 0 && key == BiosKey.Escape)
        {
            _queue.AppendStaged();
            return false;
        }
        if (highlight.Mode != 0 && (filter is null || ReferenceEquals(highlight.Target, filter)) && highlight.Box is { } box)
        {
            if (box.HandleKey(key, _s.Font, _s.Draw, highlight, _s.Cursor.Page, _s.Errors) == -1)
            {
                answer = -1;
                return true;
            }
            if (highlight.PendingCommand == 0)
            {
                return false;
            }
            words[1] = highlight.PendingCommand;
            SetWindow(words, box.Window);
            return true;
        }
        var window = _s.Windows.Active;
        if (highlight.Mode == 0 && window is not null && (filter is null || ReferenceEquals(window, filter)))
        {
            var request = new GuiMessage(words);
            GuiMessage found;
            if (_manager.FindWindowMenuHotkey(window, request, out found)
                || ((window.Flags & GuiOpenWindow.AcceleratorsFlag) != 0 && GuiShortcuts.FindAccelerator(window, request, _s.KeyTarget, out found))
                || ((window.Flags & GuiOpenWindow.HotkeysFlag) != 0 && GuiShortcuts.FindButtonHotkey(window, request, _s.KeyTarget, out found)))
            {
                found.ToArray().CopyTo(words, 0);
                return true;
            }
        }
        _s.KeyTarget.Window = null;
        words[0] = GuiEvent.Key;
        return true;
    }

    // the global record: the message becomes a close message carrying the window under the pointer and goes to the global handler with the text context saved around it
    private int Global(ushort[] words)
    {
        words[0] = GuiEvent.Close;
        SetWindow(words, _s.Interaction.HitWindow);
        return _dispatcher.GlobalHandler is { } handler ? handler(new GuiMessage(words)) : 0;
    }

    // the dword at +0x14 of the message
    private static void SetWindow(ushort[] words, GuiOpenWindow? window)
    {
        var id = window?.Id ?? 0;
        words[10] = (ushort)id;
        words[11] = (ushort)(id >> 16);
    }

    // the first seven words of the record into the message from word 3
    private static void Copy(byte[] record, ushort[] words)
    {
        for (var k = 0; k < RecordWords; k++)
        {
            words[RecordFirstWord + k] = RecordWord(record, k);
        }
    }

    private static ushort RecordWord(byte[] record, int index) => BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(2 * index));

    private static int Done(ushort[] words, out GuiMessage message, int answer)
    {
        message = new GuiMessage(words);
        return answer;
    }
}
