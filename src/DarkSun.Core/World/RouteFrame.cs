using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// The working memory of one run of the order path service: the cells its actor stood on while the route is planned, the planning
/// nodes, the straight route and the shortened one. The original keeps them one after the other in a single stack frame, so the
/// end of one runs into the start of the next; the frame keeps that, and the words that no step has written hold whatever the
/// caller put there (the original leaves them as the stack held them).
/// </summary>
/// <remarks>
/// A route node is 3 words (x, y, direction; a direction of -1 ends a route). A planning node is 9 words: x, y, the heading it was
/// entered with, the turn (0 straight, -2 or 2 a wall followed on one side), three links (the straight way and the two wall
/// followers'), the parent and the best link. A snapshot entry is 2 words (a tile).
/// </remarks>
// orig: the locals of actor_run_order_path sub_2ABAF exe 0x1FFAF, from bp-0x64C (the snapshot, 80 bytes), bp-0x5FC (the planning
// nodes, 30 of 18 bytes), bp-0x3E0 (the route, 80 of 6) and bp-0x200 (the shortened route, 80 of 6)
public sealed class RouteFrame
{
    public const int NodeWords = 3;
    public const int PlanWords = 9;
    public const int SnapshotCapacity = 20;
    public const int PlanCapacity = 30;
    public const int RouteCapacity = 80;

    public const int SnapshotAt = 0;
    public const int PlanAt = SnapshotAt + SnapshotCapacity * 2;
    public const int RouteAt = PlanAt + PlanCapacity * PlanWords;
    public const int OutputAt = RouteAt + RouteCapacity * NodeWords;
    public const int Length = OutputAt + RouteCapacity * NodeWords;

    /// <summary>All the words of the frame, in the original's order.</summary>
    public short[] Words { get; } = new short[Length];

    public ref short Plan(int node, int word) => ref Words[Index(PlanAt + node * PlanWords + word)];

    public ref short Route(int node, int word) => ref Words[Index(RouteAt + node * NodeWords + word)];

    public ref short Output(int node, int word) => ref Words[Index(OutputAt + node * NodeWords + word)];

    public ref short Snapshot(int entry, int word) => ref Words[Index(SnapshotAt + entry * 2 + word)];

    // DIVERGENCE: the original reads and writes the stack around its frame for an index beyond it; here that is a fatal error
    private static int Index(int word) => (uint)word < Length ? word
        : throw new ScriptFatalException($"The path service's frame has no word {word}.");
}
