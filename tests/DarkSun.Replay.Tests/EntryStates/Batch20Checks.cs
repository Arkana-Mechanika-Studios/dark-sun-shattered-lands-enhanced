namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries: the world-side effects of the Award and Fetch opcodes, which the VM loader classifies as cells of other subsystems
/// (the character pool, the order table) and which are compared here against the call the C# machine made.
/// </summary>
internal static class Batch20Checks
{
    private static readonly int OrderRecords = Far.Image(0x3972, 0x08A6);
    private static readonly int OrderHeaders = Far.Image(0x4356, 0x4C4E);

    public static void Check(EntryState state, IReadOnlyList<string> calls)
    {
        switch (state.FileOffset)
        {
            case 0xA8BC:
                Award(state, calls);
                break;
            case 0xAB8E:
                Fetch(state, calls);
                break;
        }
    }

    /// <summary>Award (sub_154BC, exe 0xA8BC): the actor named by the call gets the amount: its character record's experience (+0) and next-level cell (+4) both rise by it.</summary>
    private static void Award(EntryState state, IReadOnlyList<string> calls)
    {
        var call = Assert.Single(calls);
        var numbers = call["AwardExperience(".Length..^1].Split(", ").Select(int.Parse).ToArray();
        var (actor, amount) = (numbers[0], numbers[1]);
        var pool = Far.Linear(state.Entry.Integer(Far.Image(0x4356, 0x1661), 4, false, "the character pool pointer"));
        Assert.Equal(0x775D4, pool);
        var record = pool + 71 * actor;
        foreach (var field in new[] { 0, 4 })
        {
            var before = state.Entry.Integer(record + field, 4, false, "experience before");
            var after = state.Exit.Integer(record + field, 4, false, "experience after");
            Assert.Equal(before + amount, after);
        }
        // and nothing else of the pool changed
        foreach (var (linear, before, after) in state.Writes().Where(w => w.Linear >= pool && w.Linear < pool + 20 * 71))
        {
            for (var i = 0; i < after.Length; i++)
            {
                if (before[i] != after[i])
                {
                    var at = linear + i;
                    Assert.True(at >= record && at < record + 8, $"the original changed {at:X5}, outside the actor's experience cells");
                }
            }
        }
    }

    /// <summary>Fetch (sub_1578E, exe 0xAB8E): actor_issue_order(P1, 10, P0, 0): the actor's order record holds kind 10, the target and a zero second word; the header copy is its first six bytes.</summary>
    private static void Fetch(EntryState state, IReadOnlyList<string> calls)
    {
        var call = Assert.Single(calls);
        var n = call["IssueOrder(".Length..^1].Split(", ").Select(int.Parse).ToArray();
        Assert.Equal(10, n[1]);
        var changed = state.Writes().Where(w => w.Linear >= OrderRecords && w.Linear < OrderRecords + 48 * 19 && !w.Before.AsSpan().SequenceEqual(w.After)).ToList();
        Assert.NotEmpty(changed);
        var slot = (changed[0].Linear - OrderRecords) / 19;
        var record = state.Exit.Read(OrderRecords + slot * 19, 19, "the order record");
        Assert.Equal(n[2], BitConverter.ToInt16(record, 0));
        Assert.Equal(n[3], BitConverter.ToInt16(record, 2));
        Assert.Equal(10, BitConverter.ToInt16(record, 4));
        Assert.Equal(record[..6], state.Exit.Read(OrderHeaders + slot * 6, 6, "the order header"));
    }
}
