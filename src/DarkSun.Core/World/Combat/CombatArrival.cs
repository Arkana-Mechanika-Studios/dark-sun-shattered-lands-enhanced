using System.Buffers.Binary;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The arrival test of the combat step: an actor that stands on the tile of its go-to order stops walking, and one that has reached
/// the creature it was sent to clears its order and attacks it.
/// </summary>
// orig: sub_2D089 exe 0x22489 (mechanical asm, seg_1a0a), called first by sub_26BB6; the attack is sub_28BF2 exe 0x1DFF2 (attack's part)
public sealed class CombatArrival(GameWorld world, Action<int, int, int> attack)
{
    private const int GoTo = 15;
    private const int WalkUpTo = 19;
    private const byte NoDirection = 0xFF;

    /// <summary>Tests the order of one actor.</summary>
    public void Check(int actor)
    {
        var orders = world.Orders;
        var kind = orders.Kind(actor);
        if (kind == GoTo)
        {
            var (x, y) = world.Actors.CachedPosition(actor);
            var second = BinaryPrimitives.ReadInt16LittleEndian(orders.Record(actor)[2..]);
            // orig: the tile words are compared as the unsigned pixel >> 4
            if (orders.Target(actor) == (x >> 4) && second == (y >> 4))
            {
                world.Paths.SetDirection(actor, NoDirection);
            }
        }
        else if (kind == WalkUpTo)
        {
            var target = orders.Target(actor);
            if (world.PathService.FootprintDistance(actor, target) > 1)
            {
                world.PathService.Run(actor, true);
                return;
            }
            orders.SetKind(actor, OrderKind.None);
            world.Paths.SetDirection(actor, NoDirection);
            if (world.Registers.InCombat)
            {
                // orig: sub_28BF2(actor, target, 1): an attack at distance 1
                attack(actor, target, 1);
            }
        }
    }
}
