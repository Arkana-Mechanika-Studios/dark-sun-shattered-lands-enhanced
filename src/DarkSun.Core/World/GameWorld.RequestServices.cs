using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

// The Request kinds that act on animation, portals, replacement, input, music and the view: the dispatcher's arms call these.
public sealed partial class GameWorld
{
    private const int InputMode = 1;
    private const int ReplaceFlags = 7;
    private const int ViewObjectFlags = 3;
    private const int ReplaceAtSpriteOriginFlag = 8;
    private const int TileCenter = 8;

    /// <summary>The services behind Request 2, 5, 9, 15, 16 and 17 and the Music opcode, and the host devices they reach.</summary>
    // DIVERGENCE: without a host the world starts with devices that do nothing (NullRequestHost); a host replaces this
    public EngineServices Engine
    {
        get => _engine ??= Wire(new EngineServices(objects, actors));
        set => _engine = Wire(value);
    }

    private EngineServices? _engine;
    private ActorRemoval? _removal;

    /// <summary>Removes visible objects and their actors (Teleport to region 255, Request 9, Request 17).</summary>
    // orig: actor_remove_visible sub_2E839 exe 0x23C39
    public ActorRemoval Removal => _removal ??= new ActorRemoval(Objects, Actors, Resolver, Placer, () => Engine, () => Map, () => Effects, () => RemovalServices);

    /// <summary>The event queue, effect rows and party marks a removal reaches (the world's own), unless a host or test replaces them.</summary>
    // orig: IRemovalServices over the world (RegionRemovalServices: sub_3267C exe 0x27A7C, the effect rows at 3C81:0000)
    public IRemovalServices RemovalServices
    {
        get => _removalServices ??= new Regions.RegionRemovalServices(this);
        set => _removalServices = value;
    }

    private IRemovalServices? _removalServices;

    /// <summary>The actor creation behind a replacement and the view's create-animate-remove; without it the host creates.</summary>
    // orig: actor_create sub_2E48A exe 0x2388A; set by ActorCreationServices.Attach
    public ActorCreation? Creation { get; set; }

    // the view's create-animate-remove makes and removes its object through the world's own services
    private EngineServices Wire(EngineServices engine)
    {
        engine.View.Creator = (template, x, y) => Creation is { } creation ? creation.Create(template, -1, x, y, 0, 0, ViewObjectFlags) : engine.Host.CreateView(template, x, y);
        engine.View.Remover = index => Removal.Remove(index, ActorRemoval.WithEffects, ActorRemoval.RepaintFlags);
        return engine;
    }

    /// <summary>Request 2: sets the portal state of every selected actor; a positive selector is the actor itself, not an id.</summary>
    // orig: request_set_portal_state exe 0x80167 matched (through sub_6C893 with force 1)
    private void SetPortalStates(int selector, byte state)
    {
        if ((short)selector > 0)
        {
            Engine.Portals.SetState(Map, selector, state, 1);
            return;
        }
        var cursor = 0;
        while (cursor < ObjectStore.SearchedHandles)
        {
            var actor = Objects.Next(ref cursor, selector);
            if (actor != ObjectStore.NoObject)
            {
                Engine.Portals.SetState(Map, actor, state, 1);
            }
        }
    }

    /// <summary>Request 5: toggles every selected actor's animation state.</summary>
    // orig: request_toggle_actor_flags exe 0x800CF (typed assembly)
    private void ToggleActors(int selector)
    {
        var cursor = 0;
        while (Engine.Animations.ResourcesEnabled && cursor < ObjectStore.SearchedHandles)
        {
            var actor = Objects.Next(ref cursor, selector);
            if (actor != ObjectStore.NoObject)
            {
                Engine.Animations.Toggle(actor);
            }
        }
    }

    /// <summary>Request 9: replaces every selected actor's visible object by one of another template.</summary>
    // orig: the loop of exe 0x80E4C's caller (the same shape as Request 2)
    private void ReplaceActors(int selector, int template, int exact)
    {
        if ((short)selector > 0)
        {
            ReplaceActor(selector, template, exact);
            return;
        }
        var cursor = 0;
        while (cursor < ObjectStore.SearchedHandles)
        {
            var actor = Objects.Next(ref cursor, selector);
            if (actor != ObjectStore.NoObject)
            {
                ReplaceActor(actor, template, exact);
            }
        }
    }

    /// <summary>
    /// Removes an actor's visible object and creates the replacement at its place, keeping its height and class: at the sprite
    /// origin when <paramref name="exact"/> is not 0, else at the middle of the tile its cached position is in. The new object
    /// becomes name slot 0x28 unless it could not be created. A negative actor is ignored.
    /// </summary>
    // orig: request_replace_actor sub_88A8C exe 0x80E4C matched
    // C: word arithmetic on the position; removal is not undone when creation fails
    private void ReplaceActor(int actor, int template, int exact)
    {
        if ((short)actor < 0)
        {
            return;
        }
        var flags = ReplaceFlags;
        int x, y;
        if (exact != 0)
        {
            (x, y) = Actors.SpriteOrigin(actor);
            flags |= ReplaceAtSpriteOriginFlag;
        }
        else
        {
            var (cachedX, cachedY) = Actors.CachedPosition(actor);
            x = (short)(((cachedX >> RegionGrid.TileShift) << RegionGrid.TileShift) + TileCenter);
            y = (short)(((cachedY >> RegionGrid.TileShift) << RegionGrid.TileShift) + TileCenter);
        }
        // orig: the height and class are read from the actor and its visible record before the removal; the removal is not undone
        var (z, visibleClass) = (Actors.Z(actor), Resolver.Visible.Class(Actors.VisibleIndex(actor)));
        Removal.Remove(Actors.VisibleIndex(actor), ActorRemoval.WithEffects, ActorRemoval.RepaintFlags);
        var created = Creation is { } creation ? creation.Create((short)template, -1, x, y, z, visibleClass, flags)
            : Engine.Host.CreateReplacement((short)template, x, y, z, visibleClass, flags);
        if ((short)created != -1)
        {
            Registers.SecondTarget = (short)created;
        }
    }

    /// <summary>Request 17: for a negative template id, shows that object's animation at a tile and removes it again.</summary>
    // orig: the Request 17 arm of exe 0x7FF30: the template negated, the tile coordinates shifted left by 4 in 16 bits, force 1
    private void ShowView(int template, int tileX, int tileY)
    {
        if ((short)template >= 0)
        {
            return;
        }
        Engine.View.CreateAnimateRemove(-(short)template, (short)(tileX << RegionGrid.TileShift), (short)(tileY << RegionGrid.TileShift), 1);
    }
}
