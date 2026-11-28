using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>What creating an actor from a template needs of the object system and the visible world, which are not ported.</summary>
public interface IActorFactory
{
    /// <summary>
    /// Instantiates the template's records under a handle, reads the creature's footprint, and frees what it instantiated
    /// (the handle itself stays taken). Returns 0 when the template can be instantiated, else the failure code, and the
    /// footprint byte (null when the handle has no combat record).
    /// </summary>
    // orig: gpldisk_ictrl_check sub_71570 (far 42E0 ovl 172), sub_2D38F + character record +61, sub_2BD34, as sub_74184 uses them
    (int Result, int? Footprint) CheckTemplate(int handle, int template, int placementClass);

    /// <summary>Creates the actor on a free handle at a pixel position, with the flags of a cloned creature; -1 when it fails.</summary>
    // orig: sub_2E48A(template, -1, x, y, 0, class, 6) exe 0x2388A
    int Create(int template, int pixelX, int pixelY, int placementClass);

    /// <summary>Frees memory by dropping objects of the lowest priority, so that a failed creation can be tried again.</summary>
    // orig: sym_far_code_1DF3_0F7C (exe 0x2EEAC) called with the class less one
    void Reclaim(int level);
}

/// <summary>
/// Clone: creates actors from a template at a tile. Every one takes a handle, checks that the template instantiates (and
/// learns its footprint), frees that probe, finds a free spot and creates the actor there, with a second try without the
/// line-of-sight demand and two more rounds after reclaiming memory.
/// </summary>
// orig: clone_many sub_17827 exe 0xCC27 (matched), the per-actor service sub_74184 exe 0x6ADF4 (named symbolic assembly);
// tests: ActorCloningTests
// C: when no handle is free the original jumps to its reclaim step (L_00FC), the step after the placement tries
public sealed class ActorCloning(CatalogFreeLists freeLists, OrderSlotResolver resolver, WorldRegisters registers,
    PlacementSearch placement, IActorFactory factory)
{
    private const int NoHandle = ObjectStore.NoObject;
    private const int Rounds = 3;

    /// <summary>How many of the requested actors were created, as the wrapping byte the original sums.</summary>
    // orig: sub_17827: the loop runs while the signed index is below the signed count
    public byte Many(int template, int count, int tileX, int tileY, int placementClass, int search)
    {
        byte created = 0;
        for (short i = 0; i < (short)count; i++)
        {
            created += One(template, tileX, tileY, placementClass, search) ? (byte)1 : (byte)0;
        }
        return created;
    }

    /// <summary>One actor; on success its handle is also the second target, name slot 0x28.</summary>
    // orig: sub_74184 exe 0x6ADF4: the round counter [bp-0Eh] starts at -1 and the loop goes on while its old value is below 1 (three rounds, each ending
    // with the reclaim sub_2EEAC(class - 1, 0, 0))
    public bool One(int template, int tileX, int tileY, int placementClass, int search)
    {
        var id = (short)-(short)template;
        var (footprint, lineOfSight) = (0, true);
        for (var round = 0; round < Rounds; round++)
        {
            var handle = freeLists.Pop(CatalogList.Actors);
            if (handle != NoHandle)
            {
                var check = factory.CheckTemplate(handle, id, (byte)placementClass);
                footprint = check.Footprint is { } size ? (sbyte)size : footprint;
                resolver.Release(handle);
                if (check.Result == 0)
                {
                    for (var attempt = 0; attempt < 2; attempt++)
                    {
                        if (placement.Find((short)tileX, (short)tileY, (byte)search, lineOfSight, footprint, out var x, out var y))
                        {
                            var created = (short)factory.Create(id, x, y, (byte)placementClass);
                            if (created >= 0)
                            {
                                registers.SecondTarget = created;
                                return true;
                            }
                        }
                        lineOfSight = false;
                    }
                }
            }
            factory.Reclaim((byte)(placementClass - 1));
        }
        return false;
    }
}
