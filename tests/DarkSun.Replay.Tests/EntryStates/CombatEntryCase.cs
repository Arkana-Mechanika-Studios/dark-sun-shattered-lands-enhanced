using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The Combat functions of recorded-entry batch 8 (sub_26B9D exe 0x1BF9D, sub_63BE4 exe 0x595C4, sub_846A1 exe 0x7C2B1): a captured call with its one stack
/// argument and typed readers over the cells they read: the actor cache records at DS:6694 (32 bytes each, 320 of them), the object catalog and the
/// combat and character pools (as <see cref="PowersEntryCase"/>), and the power descriptors 3CB4:0030. The cell map is the Powers one; this class only adds the actor table.
/// </summary>
internal sealed class CombatEntryCase
{
    private CombatEntryCase(PowersEntryCase inner) => Inner = inner;

    public PowersEntryCase Inner { get; }

    public EntryState State => Inner.State;

    /// <summary>The only stack argument (the actor handle, the attacker or the power).</summary>
    public ushort Argument => Inner.Args[0];

    public ushort Ax => Inner.Ax;

    public static CombatEntryCase Load(EntryState state) => new(PowersEntryCase.Load(state, 1));

    /// <summary>The actor table the cache records DS:6694.. fill.</summary>
    public ActorTable Actors() => new(Inner.Ram.Read(WorldRam.Ds(WorldRam.ActorTableAt), ActorTable.Capacity * ActorTable.RecordSize, "the actor table"));

    /// <summary>A world over the catalog and the pools (the power table, when given, is the descriptors with the caster-level masks).</summary>
    public GameWorld World(bool powers = false)
    {
        var world = Inner.World(objects: true);
        if (powers)
        {
            world.PowerTable = Inner.ExecutableTable();
        }
        return world;
    }

    public string? ExitProblem() => Inner.ExitProblem();
}
