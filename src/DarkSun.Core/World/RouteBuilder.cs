namespace DarkSun.Core.World;

/// <summary>
/// The route builder of the order path service: from a start tile to a destination tile it walks the straight line, notes where
/// the line enters and leaves blocked cells, finds a way round each obstacle by following its wall on both sides at once, and
/// lays the resulting cells out as a route of 8-way steps. Directions are 0 north, then clockwise: 1 north-east, 2 east,
/// 3 south-east, 4 south, 5 south-west, 6 west, 7 north-west.
/// </summary>
// orig: sub_193A3 exe 0xE7A3 and its helpers in the segments 08BB and 096C (named symbolic assembly, ported from the
// disassembly and checked against the original's code on random maps): sub_18BB0 exe 0xDFB0, sub_18C69 exe 0xE069, sub_18D44 exe 0xE144,
// sub_18D85 exe 0xE185, sub_18E82 exe 0xE282, sub_19171 exe 0xE571, sub_19311 exe 0xE711, sub_196E2 exe 0xEAE2, sub_1972B exe 0xEB2B,
// sub_1975B exe 0xEB5B, sub_197DC exe 0xEBDC, sub_19712 exe 0xEB12, sub_195A3 exe 0xE9A3, sub_1949B exe 0xE89B, sub_2C8DC exe 0x21CDC;
// tests: RouteBuilderTests
// orig: sub_19587 exe 0xE987 (mapped by the gap audit: this reproduces it)
// orig: sub_19712 exe 0xEB12 (mapped by the gap audit: this reproduces it)
public sealed class RouteBuilder(RouteFrame frame, Func<RegionGrid?> map)
{
    private const int Blocked = -1;
    private const int EndOfRoute = -1;
    private const int NoStep = 8;
    private const int Directions = 8;
    private const int FollowerTurns = 4;
    private const int ExpandRounds = 500;
    private const int LineCapacity = 0x4E;
    private const int Turn = 3;
    private const int StraightLink = 4;
    private const int Parent = 7;
    private const int BestLink = 8;

    // orig: the direction vectors in the code segment of 096C (exe 0xEAC2 for x, exe 0xEAD2 for y)
    private static readonly short[] StepX = [0, 1, 1, 1, 0, -1, -1, -1];
    private static readonly short[] StepY = [-1, -1, 0, 1, 1, 1, 0, -1];

    // orig: the table at 3779:0000, indexed by the signs and zeroness of the deltas (bit 0: dx >= 0, bit 1: dy >= 0, bit 2: dx != 0, bit 3: dy != 0)
    private static readonly byte[] DirectionOf = [0, 0, 0, 0, 0, 0, 6, 2, 0, 0, 0, 4, 7, 1, 5, 3];

    // orig: the three turn amounts at DS:01FC (straight, left, right) that sub_18E82 copies
    private static readonly short[] Turns = [0, -2, 2];

    private int _half;
    private int _depth;

    /// <summary>Whether directions have eight values (1) or four (any other value).</summary>
    // orig: word DS:01F8, set by sub_193A3 from its argument; the order path service always passes 1
    public short Diagonal { get; set; } = 1;

    /// <summary>Nonzero while the caller has a second attempt left: the wall followers then turn in two half steps.</summary>
    // orig: word DS:01FA; 1 before the first attempt of a plan, counted down by actor_run_order_path
    public short Attempts { get; set; }

    /// <summary>The footprint the route must fit: half width and depth in tiles.</summary>
    // orig: words DS:1650 and DS:1652 (set by sub_2CB3E from the walking actor)
    public void SetFootprint(int half, int depth) => (_half, _depth) = (half, depth);

    /// <summary>The footprint the route must fit: half width and depth in tiles.</summary>
    public (int Half, int Depth) Footprint => (_half, _depth);

    /// <summary>Whether the footprint fits at a tile (0) or not (-1).</summary>
    // orig: sub_2B27B exe 0x2067B matched
    public int Fit(int x, int y) => PlacementSearch.Fits(map(), x, y, _half, _depth) ? 0 : Blocked;

    /// <summary>
    /// Plans a route from a start tile to a destination: the straight line to the last tile of it that fits, and the way round every
    /// obstacle on it. Returns 0 on success (the route is in the frame) and -1 when there is no way.
    /// </summary>
    /// <param name="planCapacity">how many planning nodes the plan may use</param>
    /// <param name="routeCapacity">how many nodes the straight route may use</param>
    /// <param name="walked">how many leading cells of the final route are skipped (already walked)</param>
    // orig: sub_193A3 exe 0xE7A3
    public int Build(int fromX, int fromY, int destX, int destY, int planCapacity, short diagonal, int routeCapacity, int walked)
    {
        ClearPlan(planCapacity);
        Diagonal = diagonal;
        var cut = Walk(fromX, fromY, destX, destY, routeCapacity);
        while (cut > 0 && Fit(frame.Route(cut, 0), frame.Route(cut, 1)) != 0)
        {
            cut--;
        }
        if (cut <= 0)
        {
            return -1;
        }
        var (finalX, finalY) = ((short)destX, (short)destY);
        (destX, destY) = (frame.Route(cut, 0), frame.Route(cut, 1));
        frame.Route(cut + 1, 2) = EndOfRoute;
        if (Compress(planCapacity) == -1)
        {
            return -1;
        }
        var result = Expand(destX, destY);
        if (result == 0)
        {
            frame.Route(cut + 1, 2) = 0;
            frame.Route(routeCapacity - 1, 2) = EndOfRoute;
            result = Trace(destX, destY, finalX, finalY, walked);
        }
        return result;
    }

    /// <summary>Sets the first word (x) of each of the first nodes of the plan to -1.</summary>
    // orig: sub_19712 exe 0xEB12 (a pointer to the plan and the node count; the nodes are 18 bytes)
    internal void ClearPlan(int count)
    {
        for (var node = 0; node < count; node++)
        {
            frame.Plan(node, 0) = -1;
        }
    }

    /// <summary>The number of nodes of the straight route: those before the first whose direction word is -1.</summary>
    // orig: sub_19587 exe 0xE987 (a pointer to the nodes of 6 bytes; the direction word is at +4)
    internal int RouteLength()
    {
        var length = 0;
        while (frame.Route(length, 2) != EndOfRoute)
        {
            length++;
        }
        return length;
    }

    /// <summary>
    /// The straight line from one tile to another as route nodes, each with the direction to the destination; returns the index of the
    /// last node (the destination's), or the one before the end when the capacity runs out first.
    /// </summary>
    // orig: sub_18BB0 exe 0xDFB0
    public int Walk(int fromX, int fromY, int destX, int destY, int capacity)
    {
        for (var node = 0; node < capacity; node++)
        {
            frame.Route(node, 2) = 0;
        }
        frame.Route(capacity - 1, 2) = EndOfRoute;
        var (x, y) = ((short)fromX, (short)fromY);
        (frame.Route(0, 0), frame.Route(0, 1)) = (x, y);
        frame.Route(0, 2) = Direction(x, y, destX, destY);
        var index = 1;
        while (x != (short)destX || y != (short)destY)
        {
            Advance(frame.Route(index - 1, 2), ref x, ref y);
            (frame.Route(index, 0), frame.Route(index, 1)) = (x, y);
            frame.Route(index, 2) = Direction(x, y, destX, destY);
            index++;
            if (index >= capacity)
            {
                return index - 2;
            }
        }
        return index - 1;
    }

    /// <summary>
    /// Picks out of the straight route the cells where the line enters and leaves blocked ground (the last fitting cell before an
    /// obstacle and the first one after it), with the start and the end, as planning nodes. Returns 0, or -1 when they do not fit the plan.
    /// </summary>
    // orig: sub_18C69 exe 0xE069
    public int Compress(int capacity)
    {
        var count = 0;
        var previousBlocked = 0;
        Initialise(count++, frame.Route(0, 0), frame.Route(0, 1), frame.Route(0, 2));
        var node = 1;
        while (frame.Route(node, 2) != EndOfRoute)
        {
            var (x, y) = (frame.Route(node, 0), frame.Route(node, 1));
            var blocked = Fit(x, y);
            if (blocked != 0)
            {
                if (previousBlocked == 0 && Find(frame.Route(node - 1, 0), frame.Route(node - 1, 1)) == -1)
                {
                    Initialise(count++, frame.Route(node - 1, 0), frame.Route(node - 1, 1), frame.Route(node - 1, 2));
                }
            }
            else if (previousBlocked != 0)
            {
                Initialise(count++, x, y, frame.Route(node, 2));
            }
            node++;
            previousBlocked = blocked;
            if (count >= capacity)
            {
                return -1;
            }
        }
        node--;
        if (Find(frame.Route(node, 0), frame.Route(node, 1)) == -1)
        {
            Initialise(count, frame.Route(node, 0), frame.Route(node, 1), frame.Route(node, 2));
        }
        return 0;
    }

    /// <summary>Sets a planning node: position and heading, no turn, no links, no parent.</summary>
    // orig: sub_18D44 exe 0xE144
    // orig: sub_18D44 exe 0xE144 (mapped by the gap audit: this reproduces it)
    private void Initialise(int node, short x, short y, short heading)
    {
        (frame.Plan(node, 0), frame.Plan(node, 1), frame.Plan(node, 2)) = (x, y, heading);
        (frame.Plan(node, Turn), frame.Plan(node, StraightLink), frame.Plan(node, StraightLink + 1), frame.Plan(node, StraightLink + 2)) = (0, 0, 0, 0);
        (frame.Plan(node, BestLink), frame.Plan(node, Parent)) = (-1, -1);
    }

    /// <summary>The 1-based number of the planning node at a tile, or -1.</summary>
    // orig: sub_196E2 exe 0xEAE2 (the plan ends at the first node whose x is -1)
    // orig: sub_196E2 exe 0xEAE2 (mapped by the gap audit: this reproduces it)
    private int Find(int x, int y)
    {
        for (var node = 0; frame.Plan(node, 0) != -1; node++)
        {
            if ((short)x == frame.Plan(node, 0) && (short)y == frame.Plan(node, 1))
            {
                return node + 1;
            }
        }
        return -1;
    }

    /// <summary>
    /// Finds the way round the obstacles between the planning nodes: at a node whose way ahead is blocked, two wall followers set off,
    /// one turning each way, until one of them reaches a known node. Returns 0 when the destination node is reached and -1 when no
    /// way is found (after 500 rounds, or when a dead end has no parent that could turn).
    /// </summary>
    // orig: sub_18E82 exe 0xE282 (transliterated from the disassembly)
    // UNCERTAIN: the planning node's links are named by how this code uses them; the original has no description of the structure
    // C: all node words are 16-bit; the followers' arrays hold the first at index 1 and the second at index 2
    public int Expand(int destX, int destY)
    {
        short current = 0;
        short status = 0;
        var xs = new short[3];
        var ys = new short[3];
        var headings = new short[3];
        var met = new short[3];
        var metHeading = new short[3];
        while (true)
        {
            if (frame.Plan(current, 0) < 0 || status != 0
                || (frame.Plan(current, 0) == (short)destX && frame.Plan(current, 1) == (short)destY))
            {
                return status;
            }
            var node = (int)current;
            // the straight link is open and the cell ahead of the node's heading is free: the next node follows it
            if (frame.Plan(node, StraightLink) != -1 && Free(frame.Plan(node, 0), frame.Plan(node, 1), frame.Plan(node, 2)) == 0)
            {
                var link = (short)(current + 2);
                frame.Plan(node, StraightLink) = link;
                if (frame.Plan(current + 1, 0) >= 0)
                {
                    frame.Plan(node, BestLink) = link;
                }
                frame.Plan(node, Turn) = 0;
                current++;
                frame.Plan(current, Parent) = (short)(current - 1);
                continue;
            }
            frame.Plan(node, StraightLink) = -1;
            for (var k = 1; k <= 2; k++)
            {
                (xs[k], ys[k], headings[k], met[k]) = (frame.Plan(node, 0), frame.Plan(node, 1), frame.Plan(node, 2), 0);
            }
            var progress = 0;
            var rounds = 0;
            while (status != -1 && progress == 0)
            {
                if (rounds++ >= ExpandRounds)
                {
                    status = -1;
                }
                for (var k = 1; k <= 2; k++)
                {
                    var slot = StraightLink + k;
                    if (frame.Plan(node, slot) == -1)
                    {
                        continue;
                    }
                    frame.Plan(node, slot) = (short)Step(ref headings[k], ref xs[k], ref ys[k], Turns[k], out _);
                    if (frame.Plan(node, slot) == 0)
                    {
                        continue;
                    }
                    var reached = (short)(frame.Plan(node, slot) - 1);
                    if (reached == current)
                    {
                        frame.Plan(node, slot) = -1;
                    }
                    else if (reached < current)
                    {
                        // an earlier node: this follower is closed unless that node still has its link open
                        if (frame.Plan(reached, slot) == -1)
                        {
                            frame.Plan(node, slot) = -1;
                        }
                        else
                        {
                            (met[k], metHeading[k]) = (reached, headings[k]);
                        }
                    }
                    else
                    {
                        if (met[k] != 0)
                        {
                            // the follower met an earlier node on the way: that node takes this follower's link and heading
                            frame.Plan(met[k], slot) = frame.Plan(node, slot);
                            node = met[k];
                            frame.Plan(node, 2) = metHeading[k];
                            var other = StraightLink + 3 - k;
                            if (frame.Plan(node, other) != -1)
                            {
                                frame.Plan(node, other) = 0;
                                frame.Plan(node, StraightLink) = -1;
                            }
                            current = met[k];
                        }
                        progress = 1;
                        frame.Plan(reached, Parent) = current;
                        current = (short)(frame.Plan(node, slot) - 1);
                        frame.Plan(node, Turn) = Turns[k];
                        frame.Plan(node, BestLink) = frame.Plan(node, slot);
                    }
                }
                if (frame.Plan(node, StraightLink + 1) != -1 || frame.Plan(node, StraightLink + 2) != -1)
                {
                    continue;
                }
                // both followers are closed: the node is a dead end, and its parent is tried again
                frame.Plan(node, BestLink) = -1;
                var parent = frame.Plan(node, Parent);
                if (parent is -1 or 0)
                {
                    status = -1;
                    continue;
                }
                if (frame.Plan(parent, Turn) == 0)
                {
                    return -1;
                }
                for (var slot = StraightLink; slot < StraightLink + 3; slot++)
                {
                    if (frame.Plan(parent, slot) == current + 1)
                    {
                        frame.Plan(parent, slot) = -1;
                    }
                }
                current = frame.Plan(node, Parent);
                progress = -1;
            }
        }
    }

    /// <summary>
    /// One step of a wall follower: from a tile and a heading, turns by the turn amount until the cell ahead is free (giving up
    /// after four turns), moves into it and turns back. Returns the 1-based number of the planning node at the new tile, 0 for none,
    /// -1 when the follower is boxed in.
    /// </summary>
    // orig: sub_18D85 exe 0xE185
    private int Step(ref short direction, ref short x, ref short y, int turn, out short taken)
    {
        var turns = 0;
        var heading = (int)direction;
        taken = 0;
        if ((heading & 1) == 1)
        {
            heading = Rotate(turn / 2, heading);
        }
        while (Free(x, y, heading) != 0)
        {
            if (Attempts != 0 && turns > 0)
            {
                heading = Rotate(-turn / 2, heading);
                if (Free(x, y, heading) == 0)
                {
                    turns = 0;
                }
                else
                {
                    heading = Rotate(turn / 2 * 3, heading);
                }
            }
            else
            {
                heading = Rotate(turn, heading);
            }
            turns++;
            if (turns >= FollowerTurns)
            {
                return -1;
            }
        }
        Advance(heading, ref x, ref y);
        taken = (short)heading;
        direction = (short)Rotate(-turn, heading);
        var found = Find(x, y);
        return found == -1 ? 0 : found;
    }

    /// <summary>Whether the cell next to a tile in a direction is free (0) or blocked (-1).</summary>
    // orig: sub_19311 exe 0xE711
    private int Free(int x, int y, int direction)
    {
        var (nextX, nextY) = ((short)x, (short)y);
        return Advance(direction, ref nextX, ref nextY) == Blocked ? Blocked : Fit(nextX, nextY);
    }

    /// <summary>Walks the planned straight pieces and detours cell by cell into the route, after the cells already walked.</summary>
    // orig: sub_19171 exe 0xE571
    private int Trace(int destX, int destY, int finalX, int finalY, int walked)
    {
        var at = 0;
        short x = -1;
        short y = 0;
        short heading = 0;
        short node = 0;
        var loaded = false;
        var skipped = 0;
        var turn = 0;
        while (true)
        {
            if (!loaded)
            {
                (x, y, heading, turn) = (frame.Plan(node, 0), frame.Plan(node, 1), frame.Plan(node, 2), frame.Plan(node, Turn));
                loaded = true;
            }
            if (skipped >= walked)
            {
                (frame.Route(at, 0), frame.Route(at, 1)) = (x, y);
                at++;
                if (frame.Route(at, 2) == EndOfRoute)
                {
                    return 0;
                }
            }
            else
            {
                skipped++;
            }
            if (x == (short)destX && y == (short)destY)
            {
                frame.Route(at, 2) = EndOfRoute;
                return 0;
            }
            if (turn == 0)
            {
                Advance(heading, ref x, ref y);
                heading = Direction(x, y, finalX, finalY);
            }
            else if (Step(ref heading, ref x, ref y, turn, out _) == -1)
            {
                return -1;
            }
            // DORMANT: the original also steers a turn of 11 towards the node's own tile; no planning node ever carries it
            var next = (short)(Find(x, y) - 1);
            if (next > node)
            {
                node = next;
                loaded = false;
            }
        }
    }

    /// <summary>The direction from one tile to another: eight-way with <see cref="Diagonal"/> 1, else the nearest of the four.</summary>
    // orig: sub_1975B exe 0xEB5B
    public short Direction(int fromX, int fromY, int toX, int toY)
    {
        var dx = (short)(toX - fromX);
        var dy = (short)(toY - fromY);
        var (absX, absY) = ((short)Math.Abs((int)dx), (short)Math.Abs((int)dy));
        if (Diagonal != 1)
        {
            return absX < absY ? (short)(dy > 0 ? 4 : 0) : (short)(dx < 0 ? 6 : 2);
        }
        return DirectionOf[(dx >= 0 ? 1 : 0) + (dy >= 0 ? 2 : 0) + (absX != 0 ? 4 : 0) + (absY != 0 ? 8 : 0)];
    }

    /// <summary>Moves a tile one step in a direction; returns whether the new tile fits (0) or not (-1).</summary>
    // orig: sub_1972B exe 0xEB2B
    // C: a direction above 7 reads past the vector tables in the code segment
    public int Advance(int direction, ref short x, ref short y)
    {
        x = (short)(x + StepX[direction]);
        y = (short)(y + StepY[direction]);
        return Fit(x, y);
    }

    /// <summary>A direction turned by an amount, wrapped once into 0..7.</summary>
    // orig: sub_197DC exe 0xEBDC
    // orig: sub_197DC exe 0xEBDC (mapped by the gap audit: this reproduces it)
    private static int Rotate(int amount, int direction)
    {
        var sum = (short)(amount + direction);
        return sum < 0 ? sum + Directions : sum > Directions - 1 ? sum - Directions : sum;
    }

    /// <summary>
    /// Replaces the straight route by the straight walk from the start to the furthest of its cells that can be reached in a
    /// line, searching from its end: the output is the start, then the walk's cells. Returns that cell's index in the route, the index
    /// at which the route reaches the start (the output then ends after the start), or -1 when no cell can be reached in a line.
    /// </summary>
    // orig: sub_2C8DC exe 0x21CDC matched (called with a step of 0, which it raises to 1)
    public int Shorten(int x, int y)
    {
        (frame.Output(0, 0), frame.Output(0, 1), frame.Output(0, 2)) = ((short)x, (short)y, 0);
        var length = RouteLength();
        for (var index = length - 1; index >= 0; index--)
        {
            var (targetX, targetY) = (frame.Route(index, 0), frame.Route(index, 1));
            if ((short)x == targetX && (short)y == targetY)
            {
                frame.Output(1, 2) = EndOfRoute;
                return index;
            }
            if (Line((short)x, (short)y, targetX, targetY))
            {
                return index;
            }
        }
        return -1;
    }

    /// <summary>
    /// The straight walk from a tile to another, as output nodes from the second on; true when every cell of it fits and it is at most
    /// 78 cells long.
    /// </summary>
    // orig: sub_195A3 exe 0xE9A3
    private bool Line(short fromX, short fromY, short targetX, short targetY)
    {
        var (x, y) = (fromX, fromY);
        var written = 0;
        do
        {
            Advance(Direction(x, y, targetX, targetY), ref x, ref y);
            if (written >= LineCapacity || Fit(x, y) != 0)
            {
                return false;
            }
            (frame.Output(1 + written, 0), frame.Output(1 + written, 1), frame.Output(1 + written, 2)) = (x, y, 0);
            written++;
        }
        while (x != targetX || y != targetY);
        frame.Output(1 + written, 2) = EndOfRoute;
        return true;
    }

    /// <summary>Gives every output node the direction to the next one, and the last one 8.</summary>
    // orig: sub_1949B exe 0xE89B
    public void Orient()
    {
        for (var node = 0; frame.Output(node, 2) != EndOfRoute; node++)
        {
            frame.Output(node, 2) = frame.Output(node + 1, 2) != EndOfRoute
                ? Direction(frame.Output(node, 0), frame.Output(node, 1), frame.Output(node + 1, 0), frame.Output(node + 1, 1))
                : (short)NoStep;
        }
    }
}
