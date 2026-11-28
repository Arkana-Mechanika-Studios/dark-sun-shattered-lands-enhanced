namespace DarkSun.Core.World.Inventory;

/// <summary>The external ids of the money items: a stack of them is paid into the party's money instead of being kept as an item.</summary>
public static class Currency
{
    /// <summary>The first of the coin items (0x568 to 0x56D).</summary>
    public const int First = 0x568;

    /// <summary>The last of the coin items.</summary>
    public const int Last = 0x56D;

    /// <summary>The loose money item.</summary>
    public const int Loose = 0x577;
}
