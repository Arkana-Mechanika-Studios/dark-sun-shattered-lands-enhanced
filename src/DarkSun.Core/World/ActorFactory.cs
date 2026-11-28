using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// The object creation behind Clone, the story encounter and Give: instantiating a template's records under a handle, probing
/// whether a template can be made, creating the actor, and making room.
/// </summary>
// orig: the per-actor service sub_74184 exe 0x6ADF4 (its probe and creation calls), sub_52445 exe 0x47845 (the item
// instantiation Give reaches), actor_create sub_2E48A exe 0x2388A; tests: ActorCreationReplayTests, CloneReplayTests
public sealed class ActorFactory(RdffInstantiator instantiator, ObjectGraphs graphs, ObjectStore store,
    ActorCreation creation, IReclaimer reclaimer) : IActorFactory, IItemFactory
{
    private const int CloneFlags = 6;
    private const int NoHandle = -1;
    private const int RecordsPriority = -1;

    /// <summary>Instantiates the template's records under the handle, reads the footprint of the creature, and frees the records.</summary>
    // orig: gpldisk_ictrl_check(handle, template, 'RDFF', class), ActorFootprint.SizeByte (sub_2D38F and character byte 61), sub_2BD34, as sub_74184 does
    public (int Result, int? Footprint) CheckTemplate(int handle, int template, int placementClass)
    {
        var result = instantiator.Instantiate(handle, template, (byte)placementClass);
        var footprint = ActorFootprint.SizeByte(store, handle);
        if (store.Entry(handle).Kind != ObjectKind.None)
        {
            graphs.Free(handle);
        }
        return (result, footprint);
    }

    /// <summary>Creates the creature at a pixel position, with its records and animation.</summary>
    // orig: sub_2E48A(template, -1, x, y, 0, class, 6)
    public int Create(int template, int pixelX, int pixelY, int placementClass) =>
        creation.Create(template, NoHandle, pixelX, pixelY, 0, placementClass, CloneFlags);

    /// <summary>Drops visible objects of a class up to the level, to make room.</summary>
    // orig: sub_2EEAC(level, 0, 0) exe 0x242AC
    public void Reclaim(int level) => reclaimer.DropVisible(level, 0, 0);

    /// <summary>Instantiates an item template under a handle; the record priority is the record's own.</summary>
    // orig: sub_52445(handle, template, 'RDFF', -1)
    public int Instantiate(int handle, int template) => instantiator.Instantiate(handle, template, RecordsPriority);
}
