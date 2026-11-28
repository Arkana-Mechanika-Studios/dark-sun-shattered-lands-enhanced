using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// The reclaimer that frees handles when the handle table or a record pool is full: it removes the visible objects of the low classes from the world, so that their
/// handles and records come free. Dropping whole actors for a new visible object is the other half of <see cref="IReclaimer"/> and is left to the reclaimer this one wraps.
/// </summary>
// orig: sub_7343B exe 0x69ECB (the overlay copy of the resident sub_524E0 that IReclaimer cites) is DropObjects
// DropVisible is sub_2EEAC (exe 0x242AC), VisibleDropper
public sealed class ObjectReclaimer(ObjectStore objects, ActorTable actors, VisibleObjects visible, WorldRegisters registers, ActorRemoval removal, IReclaimer inner)
    : IReclaimer
{
    private const int FirstHandle = 5;

    /// <summary>The game's reclaimer for a world: whole low-class objects for a full pool, then the actors of visible objects outside the window.</summary>
    // orig: the creation and instantiation callers reach sub_7343B and sub_2EEAC (recorded-session stage cr16-gpl052-b07: without them, four of GPL 52's
    // clones fail with a full pool where the original releases the actors of the objects outside the window and creates them)
    public static ObjectReclaimer For(GameWorld world) =>
        new(world.Objects, world.Actors, world.Resolver.Visible, world.Registers, world.Removal, new VisibleDropper(world));

    /// <summary>
    /// Removes the visible objects of the handles from 5 up that are in use, are not the selected actor, have a class (the low three bits of the visible record's flags)
    /// at most the level and, when the kind is not 0, are of that record kind. The removal is the actor's whole, as <see cref="ActorRemoval.Remove"/> does it.
    /// </summary>
    /// <param name="level">the highest class dropped (a word, compared signed)</param>
    /// <param name="kind">the record kind a handle must have, 0 for any</param>
    // orig: sub_7343B exe 0x69ECB matched (the removal is sub_2E839(visible index, 1, 0))
    // C: a handle is in use when the first byte of its three-byte catalog entry is not 0; the visible record is read through the handle's actor record every time, since
    // each removal moves the records after it; the handles are not tested for being actors, so any in-use handle whose actor record points at a visible record is removed.
    public void DropObjects(int level, int kind)
    {
        level = (short)level;
        kind = (short)kind;
        for (var handle = FirstHandle; handle < ActorTable.Capacity; handle++)
        {
            var catalogKind = (int)objects.Entry(handle).Kind;
            if (catalogKind == 0 || handle == registers.SelectedActor)
            {
                continue;
            }
            var index = actors.VisibleIndex(handle);
            // C: a handle with no visible record (index -1) has its class read from the 3 bytes before the visible allocation (the far heap's block
            // header); the removal sub_2E839 then returns at once for an index below 0 or at or past the record count, so nothing is dropped for it
            if ((uint)index >= (uint)visible.Count)
            {
                continue;
            }
            if (visible.Class(index) > level || (kind != 0 && catalogKind != kind))
            {
                continue;
            }
            removal.Remove(index, 1, 0);
        }
    }

    /// <inheritdoc/>
    public void DropVisible(int placementClass, int anyDistance, int removeAtOnce) => inner.DropVisible(placementClass, anyDistance, removeAtOnce);
}
