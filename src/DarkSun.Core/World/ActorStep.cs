using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>An actor's order to step to a tile, as the keyboard gives it: attack what stands there, or walk.</summary>
public sealed class ActorStep(GameWorld world)
{
    private const int FirstCreature = 5;
    private const int CreatureLimit = 0x30;

    /// <summary>The word the order sets after it has started a walk.</summary>
    // orig: word 3931:0001 (the same store ends the click walk sub_25C97 and the stepping pass sub_318B2); no reader found
    public short Marker { get; set; }

    /// <summary>
    /// Orders an actor to a tile. A tile that is blocked (flag 0x40) is refused, except for a party member in combat (the mode word is not 0): a
    /// creature (handles 5 to 47) whose footprint covers the tile is attacked at distance 1 and that counts as done. Otherwise the order is
    /// to walk to the tile (kind 15) and the path service starts at once. 1 when something was ordered, else 0.
    /// </summary>
    // orig: sub_25B10 exe 0x1AF10 (matched C, seg 1587): for a party member the four party tiles are cleared of their flags (sub_2455D) for the
    // test of the tile and set again (sub_245A9, exe 0x1995D and 0x199A9, NoncombatWalk.PartyMarks); the order record of the actor is its x,
    // y at +0, +2 and the kind at +4 (Issue); outside combat a party member's walk is also started with the marks cleared
    // C: the footprint of a creature is sub_2CB54 (exe 0x21F54, ActorFootprint.Of): half the width to each side and the depth above and below
    // its cached tile; all the compares are signed words; the creature search stops at the first that covers the tile
    // DIVERGENCE: the attack is the world's AttackResolver.Attack; an actor past the table is fatal
    public int Run(int actor, int tileX, int tileY)
    {
        var blocked = false;
        if (actor < PartyRoster.Size)
        {
            NoncombatWalk.PartyMarks(world, clear: true);
            blocked = RegionGrid.GetFlag40(world.Map, tileX, tileY) != 0;
            NoncombatWalk.PartyMarks(world, clear: false);
            if (blocked && world.Registers.InCombat)
            {
                var victim = CreatureAt(tileX, tileY);
                if (victim < CreatureLimit)
                {
                    world.Attacks.Attack(actor, victim, 1);
                    return 1;
                }
            }
        }
        else
        {
            blocked = RegionGrid.GetFlag40(world.Map, tileX, tileY) != 0;
        }
        if (blocked)
        {
            return 0;
        }
        world.Orders.Issue(actor, OrderKind.Coordinate, (short)tileX, (short)tileY);
        if (!world.Registers.InCombat && actor < PartyRoster.Size)
        {
            NoncombatWalk.PartyMarks(world, clear: true);
            world.PathService.Run(actor, initialize: true);
            NoncombatWalk.PartyMarks(world, clear: false);
        }
        else
        {
            world.PathService.Run(actor, initialize: true);
        }
        Marker = 1;
        return 1;
    }

    // orig: the loop of sub_25B10 over the handles 5 to 47: a combatant whose footprint around its cached tile covers the tile; 48 for none
    private int CreatureAt(int tileX, int tileY)
    {
        var handle = FirstCreature;
        for (; handle < CreatureLimit; handle++)
        {
            if (world.Objects.Entry(handle).Kind != ObjectKind.Combatant)
            {
                continue;
            }
            var (half, depth) = ActorFootprint.Of(world.Objects, handle);
            var (cachedX, cachedY) = world.Actors.CachedPosition(handle);
            int x = (ushort)cachedX >> RegionGrid.TileShift, y = (ushort)cachedY >> RegionGrid.TileShift;
            if (tileX >= (short)(x - half) && tileX <= (short)(x + half) && tileY >= (short)(y - depth) && tileY <= (short)(y + depth))
            {
                break;
            }
        }
        return handle;
    }
}
