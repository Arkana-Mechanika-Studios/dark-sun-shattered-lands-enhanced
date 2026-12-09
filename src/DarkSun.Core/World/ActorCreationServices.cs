using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>Puts the actor creation (Clone, the story encounter, Give's items) into a world.</summary>
public static class ActorCreationServices
{
    /// <summary>
    /// Rebuilds the world's free lists and item chain from what it holds (unless a saved game's lists were put back: see
    /// <see cref="CatalogFreeLists.Restored"/>), and gives it the services that create actors and items
    /// from the game's resources: <see cref="GameWorld.Cloning"/> and <see cref="GameWorld.ItemFactory"/>.
    /// </summary>
    /// <param name="reclaimer">what to do when handles or room run out (nothing by default)</param>
    /// <param name="arrivals">what the region does when a creature appears (nothing by default)</param>
    // DIVERGENCE: the world's request host still loads animations without the cache (an actor keeps a deferred animation until
    // the host materializes it); a world without saved lists gets them rebuilt (CatalogFreeLists.Rebuild)
    public static ActorFactory Attach(GameWorld world, IResourceSource resources, IReclaimer? reclaimer = null, IArrivalEvents? arrivals = null) =>
        Attach(world, resources, reclaimer, arrivals, out _);

    /// <param name="builder">the actor builder (exe 0x24487), which a loaded game calls for each visible actor (<see cref="LoadRebuild"/>)</param>
    public static ActorFactory Attach(GameWorld world, IResourceSource resources, IReclaimer? reclaimer, IArrivalEvents? arrivals,
        out ActorBuilder builder)
    {
        reclaimer ??= NoReclaimer.Instance;
        var visible = world.Resolver.Visible;
        var freeLists = world.Resolver.FreeLists;
        var pools = new RecordPools(world.Objects) { Reclaimer = reclaimer, DifficultySource = () => world.Difficulty };
        if (!freeLists.Restored)
        {
            freeLists.Rebuild();
            pools.RebuildItemList();
        }
        var graphs = new ObjectGraphs(world.Objects, freeLists, pools);
        var animations = world.Engine.Animations;
        var cache = new AnimationCache(resources, animations);
        var instantiator = new RdffInstantiator(world.Objects, freeLists, pools, graphs, new ItemSlots(pools, graphs), resources, reclaimer, world.Paths);
        builder = new ActorBuilder(world.Objects, world.Actors, visible, freeLists, world.Resolver, resources, instantiator,
            new ActorAnimationBinding(world.Actors, cache, animations, world.Bitmaps), animations, cache, pools, reclaimer);
        var creation = new ActorCreation(builder, world.Actors, visible, world.Objects,
            new TileOccupancy(world.Objects, world.Actors, () => world.Map), world.Registers, reclaimer, arrivals ?? NoArrivalEvents.Instance);
        world.Creation = creation;
        // orig: the static objects a redraw of the view builds (sub_2DBD2 calling sub_2F087); the camera service's redraw reaches them
        world.Engine.View.Caches = new ViewportCaches(builder, visible, world.Actors, world.Bitmaps);
        var factory = new ActorFactory(instantiator, graphs, world.Objects, creation, reclaimer);
        world.Cloning = new ActorCloning(freeLists, world.Resolver, world.Registers,
            new PlacementSearch(() => world.Map, world.Engine.View, world.Obstructed), factory);
        world.ItemFactory = factory;
        // orig: gpldisk_ictrl_check sub_71570, which the item trade (sub_7CA20, sub_7C0D5, sub_7C940) calls for a handle with no catalog entry
        world.ItemTrade.Instantiate = instantiator.Instantiate;
        // orig: Request 8's table, MONR/1 (sub_88824 exe 0x80BE4); the region word is the world's DS:117C, the generator the world's
        if (world.Encounters is null && resources.Read(ResourceKind.Encounters, 1) is { } monsters)
        {
            world.Encounters = new MonsterEncounters(world.Objects, monsters, () => world.Random.Next()) { RegionSource = () => world.Region, ModeSource = () => world.Mode };
        }
        return factory;
    }
}
