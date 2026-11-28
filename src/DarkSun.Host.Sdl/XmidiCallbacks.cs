namespace DarkSun.Host.Sdl;

/// <summary>
/// The timeline of an XMIDI music sequence as the cinematic player's clock needs it: the times (in milliseconds from the sequence's start) at which the sequence fires a callback with
/// the value 0x7F, and the sequence's length. Every such callback adds one to the tick counter 3931:02C5, so a movie runs at the pace of the music it plays over.
/// </summary>
// orig: the sequence trigger callback sub_41675 (exe 0x36A73, registered by sub_41642 through sub_447AA, the AIL "register trigger callback" thunk): its first argument is compared with
// 0x7F, and for 0x7F it stores the word at 3931:02C9 and increments the counter 3931:02C5 (bytes at exe 0x36A8F..0x36AAB). The recorded cinematics and sound (ail-driver.json, native-clock.json): of the
// controllers 110..120 only 119 calls the callback, with the controller's value, except that a controller 115 just before it substitutes the entry of the driver's control table
// it names (0 unless the game set one); an XMIDI delay unit is 1/120 second whatever the tempo meta events say (delay 120 took 18..19 BIOS ticks), 9.58747 value-127 callbacks a second
// C: the control table is taken as all zeros, so a 115 before a 119 never paces a movie; entry 0 is a track number, never 0x7F
internal static class XmidiCallbacks
{
    /// <summary>The timeline of a sequence: callback times and total length, in milliseconds.</summary>
    internal sealed record Timeline(double[] Callbacks, double Length);

    private const double UnitsPerSecond = 120;
    private const int TriggerController = 119;
    private const int IndirectController = 115;
    private const int TickValue = 0x7F;

    /// <summary>The callback times and the length of the first sequence of an XMIDI file ("FORM XDIR", "CAT XMID", "FORM XMID", "EVNT").</summary>
    /// <returns>the timeline, or null when the bytes hold no EVNT chunk</returns>
    public static Timeline? Read(ReadOnlySpan<byte> file)
    {
        var events = FindEvents(file);
        if (events.IsEmpty)
        {
            return null;
        }
        var callbacks = new List<double>();
        var indirect = false;
        long time = 0;
        var at = 0;
        while (at < events.Length)
        {
            var first = events[at];
            if (first < 0x80)
            {
                // a delay byte; consecutive delay bytes add up
                time += first;
                at++;
                continue;
            }
            at++;
            if (first == 0xFF)
            {
                if (at >= events.Length)
                {
                    break;
                }
                var type = events[at++];
                var length = ReadVariable(events, ref at);
                at += length;
                if (type == 0x2F)
                {
                    break;
                }
                continue;
            }
            if (first == 0xF0 || first == 0xF7)
            {
                at += ReadVariable(events, ref at);
                continue;
            }
            switch (first & 0xF0)
            {
                case 0xC0:
                case 0xD0:
                    at++;
                    break;
                case 0x90:
                    // a note: number, velocity, and the length of the note as a variable number
                    at += 2;
                    ReadVariable(events, ref at);
                    break;
                default:
                    if (first >> 4 == 0xB && at + 1 < events.Length)
                    {
                        if (events[at] == IndirectController)
                        {
                            indirect = true;
                        }
                        else if (events[at] == TriggerController)
                        {
                            // the value is the table entry 115 named (all zeros here), else the controller's value
                            if (!indirect && events[at + 1] == TickValue)
                            {
                                callbacks.Add(time * 1000 / UnitsPerSecond);
                            }
                            indirect = false;
                        }
                    }
                    at += 2;
                    break;
            }
        }
        return new Timeline([.. callbacks], time * 1000 / UnitsPerSecond);
    }

    // the bytes of the first EVNT chunk inside the first "FORM XMID"
    private static ReadOnlySpan<byte> FindEvents(ReadOnlySpan<byte> file)
    {
        for (var at = 0; at + 8 <= file.Length; at++)
        {
            if (file[at] == 'E' && file[at + 1] == 'V' && file[at + 2] == 'N' && file[at + 3] == 'T')
            {
                var length = file[at + 4] << 24 | file[at + 5] << 16 | file[at + 6] << 8 | file[at + 7];
                var start = at + 8;
                return length < 0 || start + length > file.Length ? file[start..] : file.Slice(start, length);
            }
        }
        return default;
    }

    // a variable-length number: seven bits a byte, the high bit set on all but the last
    private static int ReadVariable(ReadOnlySpan<byte> bytes, ref int at)
    {
        var value = 0;
        while (at < bytes.Length)
        {
            var b = bytes[at++];
            value = value << 7 | (b & 0x7F);
            if ((b & 0x80) == 0)
            {
                break;
            }
        }
        return value;
    }
}
