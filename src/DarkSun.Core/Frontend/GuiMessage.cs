namespace DarkSun.Core.Frontend;

/// <summary>The event words (word 0) of a GUI message, as the front-end windows' callbacks and the modal poll see them.</summary>
// orig: the maintainers' notes (not published) ("GUI callbacks receive all twelve words by value, with event in word0, control ID in word1 and BIOS key in word6")
// UNCERTAIN: the meaning of events 4 and 5 (the modal poll returns on them; the title callback and the game-over callback ignore them)
public static class GuiEvent
{
    /// <summary>The window is asked to close.</summary>
    public const int Close = 1;

    /// <summary>A control was activated (the button released over it): word 1 is its id.</summary>
    public const int Control = 2;

    /// <summary>An event the modal poll returns on, ending the wait (see <see cref="GuiModal"/>); nothing sends it here yet, so what it stands for is not established.</summary>
    public const int Four = 4;

    /// <summary>
    /// The pointer notification of a control (word 1 is the control, word 2 the status mask or a <see cref="GuiPointerAction"/>): the window menus and the quick-spell window
    /// handle it, and the modal poll returns on it like on <see cref="Four"/>. The name is the event's number; <see cref="GuiNotifications.NotifyEvent"/> is the same word.
    /// </summary>
    public const int Five = 5;

    /// <summary>A key: word 6 is the BIOS key word (scan code high, character low).</summary>
    public const int Key = 6;

    /// <summary>The poll found nothing to report (an empty queue): the idle message.</summary>
    public const int Idle = 3;
}

/// <summary>
/// The 12-word (24-byte) GUI message. The original passes it **by value** on the stack to every window callback and to the dispatcher, and the
/// modal poll writes it into a 24-byte output buffer; a pointer to a message is not this ABI. Event in word 0, control id in word 1, BIOS key in word 6.
/// </summary>
// orig: sub_35C75 exe 0x2B075 (gui_poll_message: the next message into a buffer), sub_35A17 exe 0x2AE17 (the dispatcher: 0x18 bytes pushed with F_SPUSH_ to
// the window callback); the layout seen in the captured modal output [2, 2099, 0, 2, 14, 0, 159, 99, 19322, 4, 0, 0]
public readonly struct GuiMessage : IEquatable<GuiMessage>
{
    /// <summary>The number of words.</summary>
    public const int Words = 12;

    /// <summary>The word that holds the event (a <see cref="GuiEvent"/>).</summary>
    public const int EventIndex = 0;

    /// <summary>The word that holds the id of the control an event is about.</summary>
    public const int ControlIdIndex = 1;

    /// <summary>The word that holds the BIOS key word of a key event.</summary>
    public const int KeyWordIndex = 6;

    private readonly ushort[]? _words;

    /// <summary>A message from up to twelve words (the rest are 0).</summary>
    public GuiMessage(ReadOnlySpan<ushort> words)
    {
        if (words.Length > Words)
        {
            throw new ArgumentException($"A GUI message has {Words} words.", nameof(words));
        }
        _words = new ushort[Words];
        words.CopyTo(_words);
    }

    /// <summary>A message whose words are given as ints (truncated to 16 bits, as the stack holds them).</summary>
    public static GuiMessage Of(params int[] words) => new(words.Select(w => unchecked((ushort)w)).ToArray());

    /// <summary>Word n.</summary>
    public ushort this[int n] => (uint)n < Words ? _words?[n] ?? 0 : throw new ArgumentOutOfRangeException(nameof(n));

    /// <summary>Word 0: the event.</summary>
    public int Event => this[EventIndex];

    /// <summary>Word 1: the control id.</summary>
    public int ControlId => this[ControlIdIndex];

    /// <summary>Word 6: the BIOS key.</summary>
    public int KeyWord => this[KeyWordIndex];

    /// <summary>The message with one word replaced (the poll's lookups write the control id or command into a request's word 1).</summary>
    public GuiMessage WithWord(int n, ushort value)
    {
        var words = ToArray();
        words[(uint)n < Words ? n : throw new ArgumentOutOfRangeException(nameof(n))] = value;
        return new GuiMessage(words);
    }

    /// <summary>The twelve words.</summary>
    public ushort[] ToArray() => _words is null ? new ushort[Words] : (ushort[])_words.Clone();

    /// <summary>A control activation as the original's poll reports it for a button released at a point.</summary>
    // orig: the captured output [2, id, 0, 2, 14, 0, x, y, ...]: words 3 and 4 are the packet's own (2: the release's mouse code, 14 UNCERTAIN)
    public static GuiMessage ControlPressed(int id, int x = 0, int y = 0) => Of(GuiEvent.Control, id, 0, 2, 14, 0, x, y);

    /// <summary>A key event.</summary>
    public static GuiMessage KeyPressed(int biosKey) => Of(GuiEvent.Key, 0, 0, 0, 0, 0, biosKey);

    /// <summary>A close request.</summary>
    public static GuiMessage CloseRequest() => Of(GuiEvent.Close);

    /// <inheritdoc />
    public bool Equals(GuiMessage other) => ToArray().AsSpan().SequenceEqual(other.ToArray());

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GuiMessage other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var word in ToArray())
        {
            hash.Add(word);
        }
        return hash.ToHashCode();
    }

    /// <inheritdoc />
    public override string ToString() => "[" + string.Join(", ", ToArray()) + "]";

    /// <summary>Whether two messages hold the same words.</summary>
    public static bool operator ==(GuiMessage a, GuiMessage b) => a.Equals(b);

    /// <summary>Whether two messages differ.</summary>
    public static bool operator !=(GuiMessage a, GuiMessage b) => !a.Equals(b);
}
