using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The frames of the inventory window's cells while an item is held: the cells that would take it get the selection frame, the others the plain
/// one, and the reset to plain frames.
/// </summary>
// orig: overlay 175 sub_76EE9 exe 0x6DD29 (named symbolic assembly, read against it) and sub_76FE8 exe 0x6DE28 (named symbolic assembly); tests: CellFramesTests
public sealed class CellFrames(GameWorld world)
{
    private const int FirstCell = 4;
    private const int EndCell = 30;
    private const int FirstPackCell = 36;
    private const int FirstPouchCell = 42;
    private const int RegionCells = 6;

    /// <summary>The world whose held item and cells are drawn.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private CharacterInventory Inventory => World.Inventory;

    private InventoryState State => Inventory.State;

    // the first cell of the container open on the character's screen: the pack's when a pack is open, else the pouch's
    private int ContainerCell(int i) => i + (State.PackOpen ? FirstPackCell : FirstPouchCell);

    /// <summary>
    /// Marks every cell the held item could go into. The held owner's list is gathered, its first item becomes the held node, the selected
    /// actor is rebuilt, and each cell from 4 to 29 (and the six of the open pack or pouch) is checked with the placement validator
    /// (no message): a cell that accepts gets the selection frame (bitmap 4), the others the plain frame (bitmap 5).
    /// </summary>
    // orig: sub_76EE9 exe 0x6DD29: sub_2BACD(DS:179E, 3B6A:0040), DS:17A0 = the first node of kind 1 (the count when none), sub_769CB through 4265:0061
    // (3931:025B), the validator sub_78112 through its near call (item, cell, 0), sub_76E53 through 1F13 and sub_76E9E through 1F5E
    // C: with no item in the held list the node is the count and the validator reads the stale word after the list (here the word of that
    // node of the held buffer, 0 when it lies beyond the 80 nodes)
    // C: a pack takes precedence over a pouch when both are open (DS:5416 is tested first)
    public void MarkLegalCells()
    {
        var held = World.Contents.Gather(State.HeldOwner, State.HeldGraph);
        var node = 0;
        while (node < held.Count && held[node].Kind != ObjectKind.Item)
        {
            node++;
        }
        State.HeldNode = (short)node;
        Inventory.Rebuild(State.SelectedActor);
        var item = node < ObjectGraphs.Entries ? held[node].Index : 0;
        for (var cell = FirstCell; cell < EndCell; cell++)
        {
            Mark(item, cell);
        }
        if (State.PackOpen || State.PouchOpen)
        {
            for (var i = 0; i < RegionCells; i++)
            {
                Mark(item, ContainerCell(i));
            }
        }
    }

    private void Mark(int item, int cell)
    {
        if (Inventory.Validate(item, cell, 0) != 0)
        {
            Inventory.DrawSelectedFrame(cell);
        }
        else
        {
            Inventory.DrawSecondaryFrame(cell);
        }
    }

    /// <summary>Gives every cell from 4 to 29, and the six of the open pack or pouch, the plain frame (bitmap 5).</summary>
    // orig: sub_76FE8 exe 0x6DE28: sub_76E9E through its near call 1F5E for each cell, the container's six after them when DS:5416 or DS:5418 is set
    public void ResetFrames()
    {
        for (var cell = FirstCell; cell < EndCell; cell++)
        {
            Inventory.DrawSecondaryFrame(cell);
        }
        if (State.PackOpen || State.PouchOpen)
        {
            for (var i = 0; i < RegionCells; i++)
            {
                Inventory.DrawSecondaryFrame(ContainerCell(i));
            }
        }
    }
}
