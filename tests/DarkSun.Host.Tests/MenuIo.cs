using DarkSun.Content.Gff;

namespace DarkSun.Host.Tests;

/// <summary>
/// The comparison of a file the C# game's menus wrote with the one the original's menus wrote at the same event (the recorded-session packets' menu-io.json): the numbered save chunk by
/// chunk, where the only differences allowed are the stack residue of the path table that the lockstep replay declares too (PlaythroughReplayHarness: the route steps after
/// the route's end, the destination word of a dropped route), and the roster file, which the C# game's save leaves as it was.
/// </summary>
internal static class MenuIo
{
    private const int PathRecord = 28, PathSteps = 16;

    /// <summary>Null when the two saves hold the same chunks and differ only in the declared path-table residue; otherwise the first difference.</summary>
    public static string? CompareSave(byte[] original, byte[] actual)
    {
        if (actual.Length == 0)
        {
            return "the C# game wrote no file";
        }
        var o = Chunks(GffArchive.Parse(original));
        var a = Chunks(GffArchive.Parse(actual));
        var missing = o.Keys.Except(a.Keys).Concat(a.Keys.Except(o.Keys)).ToList();
        if (missing.Count > 0)
        {
            return "chunks only on one side: " + string.Join(", ", missing.Take(4));
        }
        foreach (var (key, expected) in o)
        {
            var got = a[key];
            if (expected.SequenceEqual(got))
            {
                continue;
            }
            // the timed event queue block (SAVE block 26 or 27 of a bank: queue 0 / 1, rows of 17 bytes): an expiry row's payload residue
            if (key.Tag == "SAVE" && (key.Id % 60 is 26 or 27) && expected.Length == got.Length && expected.Length % QueueRow == 0)
            {
                var why = QueueDifference(expected, got);
                if (why is not null)
                {
                    return $"timed queue chunk {key.Tag}/{key.Id}: {why}";
                }
                continue;
            }
            // a path table block (SAVE block 4 of a bank: chunk id = 60 * bank + 4)
            if (key.Tag != "SAVE" || key.Id % 60 != 4 || expected.Length != got.Length || expected.Length % PathRecord != 0)
            {
                return $"chunk {key.Tag}/{key.Id} differs ({expected.Length} and {got.Length} bytes)";
            }
            for (var at = 0; at < expected.Length; at++)
            {
                if (expected[at] != got[at] && !Residue(expected, at) && !UnsetDestination(o, key.Id, at))
                {
                    return $"path table chunk {key.Tag}/{key.Id}: byte {at} (record {at / PathRecord}, offset {at % PathRecord}) is {expected[at]:X2} in the original and {got[at]:X2} in C#, not declared residue";
                }
            }
        }
        return null;
    }

    private const int OrderRecord = 19, OrderKind = 4, UnsetDestinationBytes = 22;

    // DIVERGENCE (original undefined behaviour), the save's form of the lockstep cause "uninitialised destination of an order of kind 0" (SdlCr15Tests.UnsetPlanDestination): a route planned
    // for an order of kind 0 steers to two uninitialised stack locals, the C# toward zero, so the saved record's steps, cursor, direction and destination (bytes 0..21) differ; the start
    // and walked words still compare. The slot's order kind is read from the original's order block of the same bank (SAVE block 2, records of 19 bytes, the kind word at +4).
    // Recorded-session stage 6 (cr14-stage06-grate): the grate's teleport clears the leader's walk inside its step, the original's route to the residue (39, 204) is dropped, the C#'s to zero is kept
    private static bool UnsetDestination(Dictionary<(string Tag, int Id), byte[]> original, int pathChunk, int at)
    {
        if (at % PathRecord >= UnsetDestinationBytes || !original.TryGetValue(("SAVE", pathChunk - 2), out var orders))
        {
            return false;
        }
        var slot = at / PathRecord;
        return (slot + 1) * OrderRecord <= orders.Length && BitConverter.ToInt16(orders, slot * OrderRecord + OrderKind) == 0;
    }

    private const int QueueRow = 17;

    // orig: an expiry row (kind 7) carries three meaningful payload bytes (owner word, serial byte); the other nine of its twelve are the caller's uninitialised stack, where the C# holds
    // zeros (PlaythroughReplayHarness "timed event payload residue"). Null when every differing byte is that residue.
    private static string? QueueDifference(byte[] original, byte[] actual)
    {
        for (var at = 0; at < original.Length; at++)
        {
            if (original[at] == actual[at])
            {
                continue;
            }
            var row = at / QueueRow * QueueRow;
            var offset = at - row;
            if (!(original[row + 4] == 7 && offset >= 8 && actual[at] == 0))
            {
                return $"byte {at} (row {at / QueueRow}, offset {offset}, kind {original[row + 4]}) is {original[at]:X2} in the original and {actual[at]:X2} in C#, not declared residue";
            }
        }
        return null;
    }

    // orig: a route's steps after its end marker (0xFF) are the stack bytes the path builder copied with the record, and the destination word of a dropped route (destination x -1)
    // keeps what the planner's uninitialised local held (PlaythroughReplayHarness "stack residue")
    private static bool Residue(byte[] original, int at)
    {
        var record = at / PathRecord * PathRecord;
        var offset = at - record;
        if (offset < PathSteps)
        {
            return Enumerable.Range(0, offset).Any(i => original[record + i] == 0xFF);
        }
        return offset is 20 or 21 && original[record + 18] == 0xFF && original[record + 19] == 0xFF;
    }

    /// <summary>
    /// The roster after a save: the original's rewrite and the C# game's (its preferences record PREF/100, written by the save) are equal but for one byte of the GFF header
    /// (offset 24, a header word that changes with every write: 40, 25, 35 over the three writes of the recorded-session stage 1). Null when that is so.
    /// </summary>
    public static string? CompareRosterHeader(byte[] original, byte[] actual)
    {
        if (original.Length != actual.Length)
        {
            return $"the original's roster has {original.Length} bytes, the C# game's {actual.Length}";
        }
        var different = Enumerable.Range(0, original.Length).Where(i => original[i] != actual[i]).ToList();
        return different.Count == 1 && different[0] == 24 ? null : "the rosters differ at " + string.Join(", ", different.Take(6));
    }

    private static Dictionary<(string Tag, int Id), byte[]> Chunks(GffArchive archive)
    {
        var chunks = new Dictionary<(string, int), byte[]>();
        foreach (var type in archive.Types)
        {
            foreach (var chunk in archive.Chunks(type.Tag))
            {
                chunks[(chunk.Type.ToString(), chunk.Id)] = archive.Read(chunk).ToArray();
            }
        }
        return chunks;
    }
}
