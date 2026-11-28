using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The trigger table's cells in a recorded-entry bundle (the typed map of the script VM states that register triggers): the node pool behind the far pointer cell
/// DS:42CC (200 nodes of 13 bytes, next link at +11), the free-list head 3781:032D and the ten list heads 377E:0005..0017 (one word per list, at the list's
/// number). The C# model is <see cref="TriggerTable"/>; the world that owns it is a <see cref="GameWorld"/> over empty object pools, which the scripted
/// world forwards RegisterTrigger to (GameWorld.RegisterTrigger picks the tile, box, use-with or one-key insert from the list).
/// </summary>
internal static class TriggerEntryCells
{
    public static readonly TriggerList[] Lists = Enum.GetValues<TriggerList>();

    private static int PoolAt(EntryRam ram) => Far.Linear(ram.Integer(Far.Image(0x4356, 0x42CC), 4, false, "DS:42CC (the trigger pool)"));

    public static int FreeHeadAt => Far.Image(0x3781, 0x32D);

    public static int HeadAt(TriggerList list) => Far.Image(0x377E, (int)list);

    /// <summary>The cells as named homes for <see cref="VmEntryCase.Build"/>.</summary>
    public static IEnumerable<(string Name, int Linear, int Size)> Homes(EntryState state)
    {
        yield return ("trigger_pool", PoolAt(state.Entry), GameWorld.TriggerCapacity * TriggerTable.NodeSize);
        yield return ("trigger_free_head", FreeHeadAt, 2);
        foreach (var list in Lists)
        {
            yield return ($"trigger_head_{(int)list:X2}", HeadAt(list), 2);
        }
    }

    /// <summary>The trigger table of the entry state: the node pool, the free head and the ten list heads.</summary>
    public static TriggerTable Table(EntryState state, bool observed = false)
    {
        if (observed && !state.Entry.Covers(PoolAt(state.Entry), GameWorld.TriggerCapacity * TriggerTable.NodeSize))
        {
            return new TriggerTable(0);
        }
        var ram = state.Entry;
        var pool = ram.Read(PoolAt(ram), GameWorld.TriggerCapacity * TriggerTable.NodeSize, "the trigger pool");
        var heads = Lists.ToDictionary(l => l, l => (short)ram.Integer(HeadAt(l), 2, true, $"trigger list {(int)l:X2}"));
        return new TriggerTable(pool, (short)ram.Integer(FreeHeadAt, 2, true, "the trigger free head"), heads);
    }

    /// <summary>A world whose trigger table is the entry state's.</summary>
    public static GameWorld World(EntryState state)
    {
        var table = Table(state);
        var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [21, 58, 1, 71, 20]), new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]);
        return new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), table, new LoggedScriptWorld(_ => { }));
    }

    /// <summary>The C# table against the original's exit cells: the pool bytes, the free head and every list head (null when equal).</summary>
    public static string? Compare(EntryState state, TriggerTable table)
    {
        var exit = state.Exit;
        var pool = exit.Read(PoolAt(exit), GameWorld.TriggerCapacity * TriggerTable.NodeSize, "the trigger pool at exit");
        for (var i = 0; i < pool.Length; i++)
        {
            if (table.Pool[i] != pool[i])
            {
                return $"trigger pool node {i / TriggerTable.NodeSize} byte {i % TriggerTable.NodeSize}: original {pool[i]:X2}, C# {table.Pool[i]:X2}";
            }
        }
        var free = (short)exit.Integer(FreeHeadAt, 2, true, "the trigger free head at exit");
        if (free != table.FreeHead)
        {
            return $"trigger free head 3781:032D: original {free}, C# {table.FreeHead}";
        }
        foreach (var list in Lists)
        {
            var head = (short)exit.Integer(HeadAt(list), 2, true, $"trigger list {(int)list:X2} at exit");
            if (head != table.Head(list))
            {
                return $"trigger list {(int)list:X2} head: original {head}, C# {table.Head(list)}";
            }
        }
        return null;
    }
}
