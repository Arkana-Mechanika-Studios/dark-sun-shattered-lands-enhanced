namespace DarkSun.Core.World;

/// <summary>The order kinds the order issuer writes (order record +4) and the path service dispatches on.</summary>
// orig: actor_issue_order exe 0x1F86A and the kind switch of actor_run_order_path exe 0x1FFAF; the script opcodes pass them:
// FleeOrder exe 0xAD27, FetchOrder exe 0xAB8E, FollowOrder exe 0xAD44, GoToObject exe 0xAE59, GoToTile exe 0xAEC4, WaitOrder exe 0xB776, ChaseOrder exe 0xA3E3
public static class OrderKind
{
    /// <summary>No order.</summary>
    public const short None = 0;

    /// <summary>Flee (the Flee opcode): walk away from the actor's target, to the best tile around it.</summary>
    public const short Flee = 1;

    /// <summary>Fetch (the Fetch opcode): the order record takes the target as the other target orders do.</summary>
    // orig: FetchOrder exe 0xAB8E passes 10 to actor_issue_order exe 0x1F86A
    // UNCERTAIN: what the path service does with kind 10 is not traced; the order issuer writes it like any other kind
    public const short Fetch = 10;

    /// <summary>Follow (the Follow opcode): walk after a target.</summary>
    // UNCERTAIN: the path service treats kind 11 like the default case (the target's tile); nothing else of it is traced
    public const short Follow = 11;

    /// <summary>Go (the Go opcode): walk to where a target stands.</summary>
    public const short Go = 13;

    /// <summary>GoToTile: walk to a tile; the order record keeps the tile in place of a target.</summary>
    public const short Coordinate = 15;

    /// <summary>Wait: the order record keeps its operands unresolved and the path service stops at once.</summary>
    public const short Wait = 17;

    /// <summary>Hunt: attack a target; the issuer makes a non-party actor hostile.</summary>
    public const short Hunt = 18;
}
