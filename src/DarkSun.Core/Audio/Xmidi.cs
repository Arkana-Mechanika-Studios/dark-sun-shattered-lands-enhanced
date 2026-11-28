namespace DarkSun.Core.Audio;

/// <summary>One event of an XMIDI sequence.</summary>
/// <param name="Delay">ticks after the previous event (XMIDI counts 120 ticks a second)</param>
/// <param name="Status">the status byte (command and channel)</param>
/// <param name="Data1">the first data byte (the note, the controller, the program)</param>
/// <param name="Data2">the second data byte (the velocity, the controller value)</param>
/// <param name="Duration">for a note on, the ticks until its note off; else 0</param>
/// <param name="Message">for a system exclusive event (status 0xF0 or 0xF7), the bytes it sends: 0xF0, its data and the closing 0xF7 (an 0xF7 event's bytes as they stand); else null</param>
public readonly record struct XmidiEvent(int Delay, byte Status, byte Data1, byte Data2, int Duration, byte[]? Message = null)
{
    /// <summary>The XMIDI controller that opens a loop (FOR): the value is the repeat count, 0 for unending.</summary>
    public const int ForLoop = 116;

    /// <summary>The XMIDI controller that closes a loop (NEXT / BREAK): a value of 64 or more repeats (or branches), less breaks.</summary>
    public const int NextLoop = 117;

    /// <summary>The XMIDI controller that marks a branch point: the value is the marker a branch request names.</summary>
    public const int BranchMarker = 120;

    /// <summary>The XMIDI indirect prefix: its value names the control-table entry that the next callback controller reports instead of its own value.</summary>
    public const int IndirectControl = 115;

    /// <summary>The XMIDI controller that selects a patch bank for the FM device's timbre loader (a General MIDI synthesizer is not sent it).</summary>
    public const int PatchBankSelect = 114;

    /// <summary>The value of a NEXT / BREAK controller from which the loop repeats (or branches); below it the loop is left.</summary>
    public const int RepeatThreshold = 64;

    /// <summary>The XMIDI controller that triggers the game-installed callback (not a sound; ignored here).</summary>
    public const int Callback = 119;

    /// <summary>The event is a controller change of that controller.</summary>
    public bool IsController(int controller) => (Status & 0xF0) == 0xB0 && Data1 == controller;
}

/// <summary>One sequence of an XMIDI file.</summary>
/// <param name="Events">the events in order; the end of the track is the end of the list</param>
public sealed record XmidiSequence(IReadOnlyList<XmidiEvent> Events)
{
    /// <summary>The index of the event after the branch marker with a value, or -1.</summary>
    public int MarkerAfter(int marker)
    {
        for (var i = 0; i < Events.Count; i++)
        {
            if (Events[i].IsController(XmidiEvent.BranchMarker) && Events[i].Data2 == marker)
            {
                return i + 1;
            }
        }
        return -1;
    }

    /// <summary>The number of branch markers.</summary>
    public int MarkerCount => Events.Count(e => e.IsController(XmidiEvent.BranchMarker));

    /// <summary>The ticks from the first event to the last, counting loops once.</summary>
    public int Ticks => Events.Sum(e => e.Delay);
}

/// <summary>
/// Reads XMIDI (the IFF form Miles Design's sequencer plays: FORM XDIR, then CAT XMID holding a FORM XMID per sequence, each with a TIMB list and an EVNT track): the game's
/// GSEQ, LSEQ, PSEQ and CSEQ chunks.
/// </summary>
/// <remarks>
/// Event bytes: a byte below 0x80 is a delay (consecutive delay bytes add up); 0x9n note on carries its duration as a variable-length number after the velocity (there is no note
/// off); 0x8n, 0xAn, 0xBn and 0xEn have two data bytes, 0xCn and 0xDn one; 0xFF is a meta event (type, variable-length size, data), of which only the end of track (0x2F)
/// matters; 0xF0 and 0xF7 are system exclusive events (a variable-length size, then the bytes that follow the status). The tempo meta event is read and dropped: the ticks are
/// fixed at 120 a second.
/// </remarks>
// orig: the sequences are the AIL sequencer's input (AIL_init_sequence / AIL_start_sequence, ISoundDevice.StartSequence); the format is Miles Design's XMIDI as the installed
// chunks hold it (checked on the 23 GSEQ chunks of RESOURCE.GFF: one EVNT track each, the controllers 7, 91, 1, 115, 116, 117, 119 and 120, a note on or two per event)
// C: XMIDI delays are fixed at 120 a second and the tempo meta event is informational (the 23 files carry between 0 and 23 of them with values from 0.44 to 0.94 seconds a
// quarter note); this rests on the format, not on matched code (a native timing of one track would confirm it)
public static class Xmidi
{
    /// <summary>Reads a file's sequences.</summary>
    /// <returns>the sequences in file order; empty when the bytes are not XMIDI</returns>
    public static IReadOnlyList<XmidiSequence> Parse(ReadOnlySpan<byte> file)
    {
        var sequences = new List<XmidiSequence>();
        try
        {
            Walk(file, sequences);
        }
        catch (ArgumentOutOfRangeException)
        {
            // a truncated chunk: the sequences read so far stand
        }
        return sequences;
    }

    private static void Walk(ReadOnlySpan<byte> bytes, List<XmidiSequence> sequences)
    {
        var at = 0;
        while (at + 8 <= bytes.Length)
        {
            var id = bytes.Slice(at, 4);
            var size = (int)((uint)bytes[at + 4] << 24 | (uint)bytes[at + 5] << 16 | (uint)bytes[at + 6] << 8 | bytes[at + 7]);
            var body = at + 8;
            if (size < 0 || body + size > bytes.Length)
            {
                size = bytes.Length - body;
            }
            if (id.SequenceEqual("FORM"u8) || id.SequenceEqual("CAT "u8))
            {
                var form = bytes.Slice(body, size);
                if (form.Length >= 4)
                {
                    if (id.SequenceEqual("FORM"u8) && form[..4].SequenceEqual("XMID"u8))
                    {
                        sequences.Add(Track(form[4..]));
                    }
                    else
                    {
                        Walk(form[4..], sequences);
                    }
                }
            }
            at = body + size + (size & 1);
        }
    }

    private static XmidiSequence Track(ReadOnlySpan<byte> chunks)
    {
        var at = 0;
        while (at + 8 <= chunks.Length)
        {
            var size = (int)((uint)chunks[at + 4] << 24 | (uint)chunks[at + 5] << 16 | (uint)chunks[at + 6] << 8 | chunks[at + 7]);
            var body = at + 8;
            if (size < 0 || body + size > chunks.Length)
            {
                size = chunks.Length - body;
            }
            if (chunks.Slice(at, 4).SequenceEqual("EVNT"u8))
            {
                return new XmidiSequence(Events(chunks.Slice(body, size)));
            }
            at = body + size + (size & 1);
        }
        return new XmidiSequence([]);
    }

    private static List<XmidiEvent> Events(ReadOnlySpan<byte> data)
    {
        var events = new List<XmidiEvent>();
        var at = 0;
        var delay = 0;
        while (at < data.Length)
        {
            var status = data[at++];
            if (status < 0x80)
            {
                delay += status;
                continue;
            }
            switch (status & 0xF0)
            {
                case 0x90:
                    var note = data[at];
                    var velocity = data[at + 1];
                    at += 2;
                    events.Add(new XmidiEvent(delay, status, note, velocity, Variable(data, ref at)));
                    break;
                case 0x80 or 0xA0 or 0xB0 or 0xE0:
                    events.Add(new XmidiEvent(delay, status, data[at], data[at + 1], 0));
                    at += 2;
                    break;
                case 0xC0 or 0xD0:
                    events.Add(new XmidiEvent(delay, status, data[at], 0, 0));
                    at++;
                    break;
                default:
                    if (status == 0xFF)
                    {
                        var type = data[at++];
                        var size = Variable(data, ref at);
                        at += size;
                        if (type == 0x2F)
                        {
                            return events;
                        }
                        continue;
                    }
                    if (status is 0xF0 or 0xF7)
                    {
                        // C: none of the game's sequences (GSEQ, LSEQ, PSEQ, CSEQ of RESOURCE.GFF and CINE.GFF) holds one; the MT-32's setup and reverb messages come from
                        // its driver (DarkSun.Host.Sdl Mt32Driver), not from the files
                        var length = Variable(data, ref at);
                        var body = data.Slice(at, length);
                        at += length;
                        byte[] message = status == 0xF0 ? [0xF0, .. body] : body.ToArray();
                        events.Add(new XmidiEvent(delay, 0xF0, 0, 0, 0, message));
                        break;
                    }
                    // an unknown status: the rest of the track is dropped
                    return events;
            }
            delay = 0;
        }
        return events;
    }

    private static int Variable(ReadOnlySpan<byte> data, ref int at)
    {
        var value = 0;
        while (true)
        {
            var b = data[at++];
            value = value << 7 | (b & 0x7F);
            if ((b & 0x80) == 0)
            {
                return value;
            }
        }
    }
}
