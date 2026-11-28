using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// Teleports: an actor, or the whole party, to a tile of the current region (placed at the nearest tile that fits) or of
/// another one (the region session's transfer).
/// </summary>
// orig: actor_teleport sub_73E1F exe 0x6AA8F (matched, read against the disassembly), actor_teleport_party sub_73F97 exe 0x6AC07
// (named symbolic assembly); the search is PlacementSearch (sub_74049); tests: MovementTests
// replayed against the world-function cases actors/world/6aa8f.json (3) and 6ac07.json (1): every projected cell agrees; the
// original's UI and video cells are not modelled
public sealed class ActorTeleport(ObjectStore objects, ActorTable actors, OrderTable orders, PathTable paths, ActorPlacer placer,
    PlacementSearch search, Viewport view, WorldRegisters registers, Func<short> regionOf, Func<bool> followersOf, Func<IMovementHost> hostOf,
    Func<ActorRemoval> removalOf, Action? endDialogs = null)
{
    private const int NoRegion = 0xFF;

    /// <summary>
    /// The party's move into another region (region, tile X, tile Y); when set it replaces the host's <see cref="IMovementHost.ChangeRegion"/>.
    /// </summary>
    // orig: the cross-region branch of actor_teleport_party exe 0x6AC07 calls the transition sub_729F7 exe 0x69487 (world.Regions.Enter)
    public Func<int, int, int, bool>? Transition { get; set; }

    /// <summary>One actor's move into another region (actor, region, pixel X, pixel Y); when set it replaces <see cref="IMovementHost.TransferToRegion"/>.</summary>
    // orig: sub_72C33 exe 0x696C3 (PartyTransfer.Send)
    public Func<int, int, int, int, bool>? Transfer { get; set; }

    /// <summary>
    /// One actor to a tile of a region; true when it was placed (or the transfer worked). A same-region teleport that finds no
    /// spot within 19 tiles returns false and changes nothing.
    /// </summary>
    /// <param name="post">the service the placement ends with (Teleport passes 0)</param>
    /// <param name="searchMode">1 keeps the spot out of the view window (Teleport passes its last operand)</param>
    // orig: actor_teleport exe 0x6AA8F. The region word is compared whole, and the transfer branch tests its low byte for FF
    public byte Actor(int actor, int region, int tileX, int tileY, byte post, int searchMode)
    {
        (actor, region, tileX, tileY) = ((short)actor, (short)region, (short)tileX, (short)tileY);
        endDialogs?.Invoke();
        hostOf().PrepareTeleport();
        var refresh = true;
        byte result = 1;
        if (regionOf() == region)
        {
            result = SameRegion(actor, tileX, tileY, post, searchMode, ref refresh) ? (byte)1 : (byte)0;
        }
        else if ((byte)region != NoRegion)
        {
            var (pixelX, pixelY) = ((ushort)((tileX << 4) + 8), (ushort)((tileY << 4) + 8));
            result = (byte)((Transfer?.Invoke(actor, region, pixelX, pixelY) ?? hostOf().TransferToRegion(actor, region, pixelX, pixelY)) ? 1 : 0);
        }
        else
        {
            // orig: sub_2E839(visible index, 1, 0) exe 0x23C39: the actor leaves the world, with no repaint
            removalOf().Remove(actors.VisibleIndex(actor), ActorRemoval.WithEffects, 0);
        }
        if (refresh)
        {
            hostOf().Refresh();
        }
        return result;
    }

    /// <summary>The whole party to a tile: each member in turn in the current region, or the region change for another one.</summary>
    /// <returns>always 1</returns>
    // orig: actor_teleport_party exe 0x6AC07; every member's orders are cancelled and its route dropped afterwards
    public byte Party(int region, int tileX, int tileY)
    {
        region = (short)region;
        if (regionOf() != region)
        {
            if (Transition is { } transition)
            {
                transition(region, (short)tileX, (short)tileY);
            }
            else
            {
                hostOf().ChangeRegion(region, (short)tileX, (short)tileY);
            }
        }
        else
        {
            for (var member = 0; member < PartyRoster.Size; member++)
            {
                if (ActorFootprint.IsCombatant(objects, member))
                {
                    Actor(member, region, tileX, tileY, 0, 0);
                }
            }
        }
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            orders.SetKind(member, OrderKind.None);
            paths.SetDirection(member, PathTable.NoDirection);
        }
        return 1;
    }

    // orig: exe 0x6AAB1..0x6ABAA: the footprint (sub_2D38F + character +61), the search (sub_74049), the cleared route and order,
    // the placement (skipped for a follower while DS:1168 is 0), the view on the selected party member, the move event
    private bool SameRegion(int actor, int tileX, int tileY, byte post, int searchMode, ref bool refresh)
    {
        var footprint = ActorFootprint.Size(objects, actor);
        if (!search.Find(tileX, tileY, (sbyte)searchMode, false, footprint, out var x, out var y))
        {
            return false;
        }
        if (actor < OrderTable.Slots)
        {
            paths.SetDirection(actor, PathTable.NoDirection);
            orders.SetKind(actor, OrderKind.None);
        }
        if (actor >= PartyRoster.FirstNonPartyHandle || registers.SelectedActor == actor || followersOf())
        {
            placer.Place(actor, (ushort)x, (ushort)y);
        }
        var mode = 2;
        if (actor < PartyRoster.FirstNonPartyHandle)
        {
            if (registers.SelectedActor == actor)
            {
                view.CenterOn(actor, 1);
                refresh = false;
                mode = 0;
            }
            else
            {
                mode = 1;
            }
        }
        // C: the move event gets the placement's pixel centre, not a tile
        hostOf().Moved(actor, x, y, mode);
        hostOf().PostPlacement(post);
        return true;
    }
}
