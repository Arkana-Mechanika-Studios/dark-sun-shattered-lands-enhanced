namespace DarkSun.Core.Objects;

/// <summary>
/// What the game does when a pool, the handle table or the visible list is full: it frees what it can at growing levels
/// of urgency and tries again. Dropping objects from the world belongs to the world and the host, which the object system does
/// not model.
/// </summary>
// orig: the reclaim step of the pool selector exe 0x2196C, of the RDFF reader's handle allocator exe 0x684E6 and of the actor
// builder exe 0x24487 and creation exe 0x2388A; tests: ActorCreationReplayTests
// C: nothing is reclaimed by default (NoReclaimer); the game's reclaimer is ObjectReclaimer.For(world) (sub_7343B with VisibleDropper), which SavedWorld and RegionBanks pass
public interface IReclaimer
{
    /// <summary>Drops the visible objects whose class is at most the level, of a record kind (0: any), to free handles and records.</summary>
    // orig: sub_524E0 exe 0x478E0 and its overlay copy at ovl_172:1ECB exe 0x69ECB, called with (level, kind) by the pool selector
    // and with (level, 0) by the handle allocator of the RDFF reader; every handle from 5 occupied but the one being built
    void DropObjects(int level, int kind);

    /// <summary>
    /// Drops visible objects whose class is at most the given one for a new visible object: those outside the view window, or
    /// any when <paramref name="anyDistance"/> is set; <paramref name="removeAtOnce"/> removes the low classes without waiting
    /// for their animation.
    /// </summary>
    // orig: sub_2EEAC exe 0x242AC with (class, 0, 0) from the actor builder and (class, 0, 1) from the actor creation
    // UNCERTAIN: the meaning of the second and third arguments is read from the loop, not from a named caller
    void DropVisible(int placementClass, int anyDistance, int removeAtOnce);
}

/// <summary>A reclaimer that frees nothing.</summary>
public sealed class NoReclaimer : IReclaimer
{
    /// <summary>The one instance; it keeps no state.</summary>
    public static NoReclaimer Instance { get; } = new();

    /// <inheritdoc />
    public void DropObjects(int level, int kind)
    {
    }

    /// <inheritdoc />
    public void DropVisible(int placementClass, int anyDistance, int removeAtOnce)
    {
    }
}
