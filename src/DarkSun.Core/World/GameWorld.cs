using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The world as scripts reach it: the world rules ported so far over the objects, the actors and the name slots,
/// with the host's services (time, sound, music, fights, the requests not ported yet) behind them.
/// </summary>
// orig: the world handlers and services of the maintainers' notes (not published); tests: GameWorldTests, ScriptVmReplayTests
public sealed partial class GameWorld(ObjectStore objects, ActorTable actors, WorldRegisters registers, TriggerTable triggers, IScriptWorld services,
    OrderSlotResolver? resolver = null)
    : IScriptWorld
{
    /// <summary>The trigger pool's size in nodes.</summary>
    // UNCERTAIN: 200 nodes, from the size of save block 37 (2,600 bytes of 13); the allocation is not traced
    public const int TriggerCapacity = 200;

    /// <summary>A world with an empty trigger table whose registers are kept in the given name cells.</summary>
    public GameWorld(ObjectStore objects, ActorTable actors, IScriptNames names, IScriptWorld services)
        : this(objects, actors, RegistersIn(names), new TriggerTable(TriggerCapacity), services)
    {
    }

    /// <summary>The range when nothing is in range.</summary>
    public const int OutOfRange = 999;

    private const int ConditionsAllegianceByte = 1;
    private const byte ConditionsAllegianceMask = 0x04;
    private const int FirstCountedHandle = 5;
    private const int AllegianceField = 74;

    public ObjectStore Objects { get; } = objects ?? throw new ArgumentNullException(nameof(objects));
    public ActorTable Actors { get; } = actors ?? throw new ArgumentNullException(nameof(actors));
    public WorldRegisters Registers { get; } = registers ?? throw new ArgumentNullException(nameof(registers));
    public TriggerTable Triggers { get; } = triggers ?? throw new ArgumentNullException(nameof(triggers));

    /// <summary>Whether this game plays the original's bugs (<see cref="GameplayMode.Classic"/>, the default) or corrects them (<see cref="GameplayMode.Fixed"/>).</summary>
    public GameplayMode Mode { get; set; }

    /// <summary>Whether the corrections of <see cref="OriginalFixes"/> apply (<see cref="Mode"/> is <see cref="GameplayMode.Fixed"/>).</summary>
    public bool Fixed => Mode == GameplayMode.Fixed;

    /// <summary>The current region's live map (GMAP flags as play changes them), or null when none is loaded.</summary>
    // orig: the far pointer DS:0556 (128 x 98 bytes)
    public RegionGrid? Map { get; set; }


    /// <summary>The order records, the catalog free lists and the relocation of actors into order slots.</summary>
    // DIVERGENCE: without a resolver the world starts with no orders, empty free lists (no actor can be relocated), no visible
    // objects and no effects; a saved game supplies its own (SavedWorld)
    public OrderSlotResolver Resolver { get; } = resolver ?? new OrderSlotResolver(objects, actors, new OrderTable(),
        new CatalogFreeLists(objects), new VisibleObjects(), registers, NoEffectReferences.Instance);

    public OrderTable Orders => Resolver.Orders;

    /// <summary>The actors' effects and their conditions, or null for a world that holds none.</summary>
    // DIVERGENCE: a world made without effects has none; what needs them stops with ScriptUnsupportedException
    public ActorEffects? Effects
    {
        get => _effects;
        init
        {
            _effects = value;
            if (value?.Services is UnportedEffectServices)
            {
                value.Services = EffectServices;
            }
        }
    }

    private readonly ActorEffects? _effects;

    /// <summary>The cloning service behind Clone; without one the host answers it.</summary>
    public ActorCloning? Cloning { get; set; }

    /// <summary>The monster table behind Request 8; without one the request goes to the host.</summary>
    public MonsterEncounters? Encounters { get; set; }

    /// <summary>Set by Request 19: the whole party is out of the fight (the game ends).</summary>
    // orig: DS:116A (read by exe 0x64340's game-over check)
    public bool GameOver { get; private set; }

    /// <summary>
    /// The distance in tiles from the source to the nearest selected object (999 when none), which becomes the
    /// object in name slot 0x28; on a tie the first one stays. Positions are the actors' cached positions.
    /// </summary>
    // orig: world_get_range exe 0x1F640 matched
    public int GetRange(int source, int selector)
    {
        source = (short)source;
        var cursor = 0;
        var best = OutOfRange;
        do
        {
            var target = Objects.Next(ref cursor, selector);
            if (target == ObjectStore.NoObject || (ushort)source >= ObjectStore.NoObject || source == target)
            {
                continue;
            }
            var (sx, sy) = Actors.CachedPosition(source);
            var (tx, ty) = Actors.CachedPosition(target);
            var range = Distance(sx >> 4, sy >> 4, tx >> 4, ty >> 4, DistanceCells);
            if (range < best)
            {
                best = range;
                // orig: VM 3781:0363, name slot 0x28
                Registers.SecondTarget = (short)target;
            }
        }
        while (cursor < ObjectStore.SearchedHandles);
        return best;
    }

    /// <summary>
    /// The original's integer distance: 999 when an axis differs by more than 255 or the squared sum passes 16 bits;
    /// otherwise the smallest n, counting up from an estimate, for which n * (n + 1) reaches dx * dx + dy * dy.
    /// </summary>
    // orig: exe 0xDD8C and its axis helper 0898:0088 (exe 0xDE08), which leaves the differences in <paramref name="work"/> as it goes
    // C: the estimate's square is an 8-bit multiply of its low byte, and the sums are 16-bit words, as in the original
    public static int Distance(int x1, int y1, int x2, int y2, DistanceWork? work = null)
    {
        var deltaX = (short)(x2 - x1);
        var dx = Math.Abs((int)deltaX);
        if (work is not null)
        {
            (work.SourceX, work.AbsDx, work.SignX) = ((short)x1, (ushort)dx, deltaX < 0 ? (short)-1 : (short)1);
        }
        if (dx > 0xFF)
        {
            return OutOfRange;
        }
        var deltaY = (short)(y2 - y1);
        var dy = Math.Abs((int)deltaY);
        if (work is not null)
        {
            (work.SourceY, work.AbsDy, work.SignY) = ((short)y1, (ushort)dy, deltaY < 0 ? (short)-1 : (short)1);
        }
        if (dy > 0xFF)
        {
            return OutOfRange;
        }
        var square = dy * dy + dx * dx;
        if (square > 0xFFFF)
        {
            return OutOfRange;
        }
        var (large, small) = dx >= dy ? (dx, dy) : (dy, dx);
        var estimate = small + (small >> 1);
        var root = large + (estimate > large ? small >> 2 : ((estimate << 1) & 0xFFFF) > large ? small >> 3 : 0);
        var total = (root & 0xFF) * (root & 0xFF);
        while (true)
        {
            total = (total + root) & 0xFFFF;
            if (total >= square)
            {
                return root;
            }
            root++;
            total = (total + root) & 0xFFFF;
        }
    }

    /// <summary>The story scenes Request 6 plays (the arena's opening picture and the like).</summary>
    // C: without a host the cinematics are off (NullStoryScenesHost); the SDL host installs its own (GameSession.ConnectMovies)
    public Cinematics.StoryScenes Scenes { get; set; } = new(Cinematics.NullStoryScenesHost.Instance);

    /// <summary>A request to the game; the kinds ported so far are answered here, the others by the host's services.</summary>
    // orig: the Request dispatcher exe 0x7FF30 (overlay 189; the maintainers' notes (not published))
    public int Request(int kind, int target, int a, int b)
    {
        switch ((RequestCode)(ushort)kind)
        {
            // orig: the Request 1 and 4 arms of exe 0x7FF30: request_rest_party(1 or 0, the low word of the first operand); the result is 0
            case RequestCode.RestRevive:
                Rest.Run(1, (short)a);
                return 0;
            case RequestCode.Rest:
                Rest.Run(0, (short)a);
                return 0;
            case RequestCode.Monster when Encounters is not null:
                return Encounters.Select((short)a, (short)b);
            case RequestCode.SetBlocked:
                RegionGrid.SetFlag(Map, (ushort)a, (ushort)b, RegionGrid.Blocked);
                return 0;
            case RequestCode.ClearBlocked:
                RegionGrid.ClearFlag(Map, (ushort)a, (ushort)b, RegionGrid.Blocked);
                return 0;
            case RequestCode.SetBlocksSight:
                RegionGrid.SetFlag(Map, (ushort)a, (ushort)b, RegionGrid.BlocksSight);
                return 0;
            case RequestCode.ClearBlocksSight:
                RegionGrid.ClearFlag(Map, (ushort)a, (ushort)b, RegionGrid.BlocksSight);
                return 0;
            // orig: the Request 6 arm (request_play_effect) calls sub_88637 exe 0x809F7 with the low word of the first operand: the story scene of that selector
            // (sub_60FBE exe 0x568BE, StoryScenes); the result is 0
            case RequestCode.PlayEffect:
                Scenes.Request((short)a);
                return 0;
            // orig: the Request 3 arm of exe 0x7FF30: request_skill_check sub_87DFD exe 0x801BD (actor or the party selector, the skill index, the bonus); the result is 0 or 1
            case RequestCode.SkillCheck:
                return Traps.Skills.Check((short)target, (short)a, (short)b);
            case RequestCode.Trap:
                // orig: the Request 7 arm of exe 0x7FF30 brackets the helper with the heap probes sub_2932F (allocator bookkeeping, not modelled; also run on its early return)
                return Traps.Spring((short)target, a, b);
            case RequestCode.PortalState:
                SetPortalStates(target, (byte)a);
                return 0;
            case RequestCode.Toggle:
                ToggleActors(target);
                return 0;
            case RequestCode.Replace:
                ReplaceActors(target, a, b);
                return 0;
            case RequestCode.InputMode:
                Engine.Input.Set(InputMode);
                return 0;
            case RequestCode.Music:
                Engine.Music.Request((byte)a);
                return 0;
            case RequestCode.View:
                ShowView(target, a, b);
                return 0;
            case RequestCode.GameOver:
                GameOver = true;
                return 0;
            case RequestCode.SetAllegiance:
                SetAllegiance(target, (byte)a);
                return 0;
            case RequestCode.Story when Story is not null:
                Story.Begin();
                return 0;
            case RequestCode.Count:
                return CountByAllegiance((short)a);
            // orig: the dispatcher exe 0x7FF30 has no arm for kind 0 or a kind above 20 and returns 0
            case 0:
            case > RequestCode.Count:
                return 0;
            default:
                return services.Request(kind, target, a, b);
        }
    }

    /// <summary>Request 20: how many combatants (handles 5..319) have an allegiance sharing a bit with the mask, or
    /// how many there are when the mask is 0.</summary>
    // orig: the Request 20 branch of exe 0x7FF30
    private int CountByAllegiance(short mask)
    {
        var count = 0;
        for (var handle = FirstCountedHandle; handle < ObjectStore.SearchedHandles; handle++)
        {
            if (Objects.Entry(handle).Kind == ObjectKind.Combatant && (mask == 0 || (Allegiance(handle) & mask) != 0))
            {
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// Request 18: sets the allegiance of the combatants a selector names. Only a combatant from handle 4 up without the
    /// condition of effect 10 is changed; an actor below 4 ends a selector's search.
    /// </summary>
    // orig: request_set_allegiance sub_88E4C exe 0x8120C matched; it writes the combat record's +29, not the character's
    // C: a positive selector is a handle and is changed once, a failing test just returns; for a selector of zero or below the
    // search takes the matching handles in turn, skips those that fail the kind and condition tests, and stops at one below 4
    private void SetAllegiance(int selector, byte allegiance)
    {
        var effects = Effects ?? throw new ScriptUnsupportedException("The actors' effects are not held by this world.");
        selector = (short)selector;
        if (selector > 0)
        {
            ChangeAllegiance(effects, selector, allegiance);
            return;
        }
        var cursor = 0;
        while (cursor < ObjectStore.SearchedHandles)
        {
            var handle = Objects.Next(ref cursor, selector);
            if (handle == ObjectStore.NoObject || (handle < PartyRoster.FirstNonPartyHandle && Objects.Entry(handle).Kind == ObjectKind.Combatant))
            {
                return;
            }
            ChangeAllegiance(effects, handle, allegiance);
        }
    }

    private void ChangeAllegiance(ActorEffects effects, int handle, byte allegiance)
    {
        var (kind, index) = Objects.Entry(handle);
        if (kind != ObjectKind.Combatant || handle < PartyRoster.FirstNonPartyHandle
            || (effects.Conditions((short)handle)[ConditionsAllegianceByte] & ConditionsAllegianceMask) != 0)
        {
            return;
        }
        Objects.Pool(kind)![index * Objects.Layout.Stride(kind) + Objects.Layout.Offset(kind, AllegianceField)] = allegiance;
    }

    private byte Allegiance(int handle)
    {
        var (kind, index) = Objects.Entry(handle);
        return Objects.Pool(kind)![index * Objects.Layout.Stride(kind) + Objects.Layout.Offset(kind, AllegianceField)];
    }

    /// <summary>The event tile: every selected object's cached position in tiles, layer 0; the last one stays, and
    /// nothing changes when none is selected.</summary>
    // orig: exe 0x1F6F6 matched
    public void BindEventTile(int selector)
    {
        var cursor = 0;
        do
        {
            var actor = Objects.Next(ref cursor, selector);
            if (actor == ObjectStore.NoObject)
            {
                continue;
            }
            var (x, y) = Actors.CachedPosition(actor);
            (Registers.EventX, Registers.EventY, Registers.EventZ) = ((short)(x >> 4), (short)(y >> 4), 0);
        }
        while (cursor < ObjectStore.SearchedHandles);
    }

    /// <summary>
    /// The party member after a previous one (9999: the first): the next of handles 0..3 whose combat record has a
    /// negative external id; after the fourth, the extra member when it takes part and is in the catalog; else 9999.
    /// </summary>
    // orig: sub_2A385 exe 0x1F785 matched
    // C: the combat records are indexed by the handle itself, not through the catalog
    public int NextPartyMember(int previous) => Objects.Party.Next(Objects, previous);

    /// <summary>Registers a trigger with the insert of its list: tiles, boxes, use-with pairs, or one key.</summary>
    public void RegisterTrigger(TriggerList list, TriggerRegistration trigger)
    {
        switch (list)
        {
            case TriggerList.MoveTile or TriggerList.DoorTile:
                Triggers.InsertTile(list, trigger);
                break;
            case TriggerList.MoveBox or TriggerList.DoorBox:
                Triggers.InsertBox(list, trigger);
                break;
            case TriggerList.UseWith:
                Triggers.InsertTwoKey(list, trigger);
                break;
            default:
                Triggers.Insert(list, trigger, Fixed);
                break;
        }
    }

    /// <summary>Clears the visibility mode of every selected actor's order record; its kind, scripts and list place stay.</summary>
    // orig: world_clear_los exe 0x1F97C matched (the ClearVisibility handler exe 0xACE5)
    public void ClearVisibility(int selector)
    {
        var cursor = 0;
        do
        {
            var actor = Objects.Next(ref cursor, selector);
            if (actor == ObjectStore.NoObject)
            {
                continue;
            }
            // orig: a handle that could not be moved below 48 is left alone
            var slot = Resolver.Resolve(actor);
            if (slot < OrderTable.Slots)
            {
                Orders.SetVisibilityMode(slot, 0);
            }
        }
        while (cursor < ObjectStore.SearchedHandles);
    }

    /// <summary>
    /// Registers a script in the order record of every selected actor and puts the record on the active list. A selector
    /// that is an actor handle (not an external id) also becomes the event actor, name slot 0x26.
    /// </summary>
    // orig: actor_write_order_script sub_2A5F4 exe 0x1F9F4 matched
    public void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags)
    {
        var cursor = 0;
        do
        {
            var actor = Objects.Next(ref cursor, packet.Selector);
            if (actor == ObjectStore.NoObject)
            {
                continue;
            }
            var slot = Resolver.Resolve(actor);
            if (slot >= OrderTable.Slots)
            {
                continue;
            }
            if (packet.Selector >= 0)
            {
                Registers.EventActor = (short)slot;
            }
            Orders.WriteScript(slot, mode, packet.Entry, packet.Chunk, (short)extra, flags);
            Orders.Prepend(slot);
        }
        while (cursor < ObjectStore.SearchedHandles);
    }

    /// <summary>Creates actors from a template; the creation itself is the host's until <see cref="Cloning"/> is supplied.</summary>
    // orig: clone_many exe 0xCC27 (the Clone handler exe 0xA9C1 passes the narrowed parameters)
    public int Clone(int template, int count, int tileX, int tileY, int placementClass, int search) =>
        Cloning is null ? services.Clone(template, count, tileX, tileY, placementClass, search)
            : Cloning.Many(template, count, tileX, tileY, placementClass, search);

    // orig: PassTime exe 0xAB68 -> sub_2A145 -> sub_80F62 exe 0x78AC2
    public void PassTime(int amount) => Time.PassHours(amount);

    public void Sound(int sound)
    {
        if (Exercise.Observer is { } observe)
        {
            observe("sound", sound.ToString());
        }
        services.Sound(sound);
    }

    // orig: sub_2A712 exe 0x1FB12: the host starts the sound only when sound is on and it differs from the last one asked for
    public void Music(int music)
    {
        if (Exercise.Observer is { } observe)
        {
            observe("music", music.ToString());
        }
        if (Engine.Music.Play(music))
        {
            services.Music(music);
        }
    }

    /// <summary>The Fight opcode: the world prepares combat at the event's tile (every combatant promoted to an order slot; the fight starts when the gate allows it),
    /// then the host is told.</summary>
    // orig: gpl_handler_fight sub_158FB exe 0xACFB: sub_73A4B(377E:001B, 377E:001D) = world_prepare_combat(event tile x, y) (CombatEntry.Prepare)
    public void Fight()
    {
        Combat.Prepare(Registers.EventX, Registers.EventY);
        services.Fight();
    }

    private static WorldRegisters RegistersIn(IScriptNames names) => names as WorldRegisters
        ?? new WorldRegisters(names ?? throw new ArgumentNullException(nameof(names)));
}
