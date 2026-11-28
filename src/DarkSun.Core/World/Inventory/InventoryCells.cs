using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>What a cell of the character inventory holds.</summary>
public enum CellRegion
{
    /// <summary>Not a cell of the screen.</summary>
    None,

    /// <summary>Cells 4..17: what the character wears and holds.</summary>
    Worn,

    /// <summary>Cells 18..29: the pack.</summary>
    Pack,

    /// <summary>Cells 30..35: the six cells of a secondary owner (another character's or a chest's pack).</summary>
    Secondary,
}

/// <summary>
/// The control-to-cell mapping of the character inventory and the map of what each cell holds, as the screens' callbacks use them: the cell
/// callback maps control <c>0x2BD0 + n</c> to cell <c>n + 4</c>, cells 4..17 are worn positions, 18..29 the pack and 30..35 the secondary
/// owner's six cells; an item's position byte plus four is its cell.
/// </summary>
// orig: sub_77472 exe 0x6E2B2 (cell = control - 0x2BD0 + 4), the opener sub_7536B exe 0x6C1AB (controls 0x2BD0..0x2BE9 and 0x2BEA..0x2BEF), the rebuild
// sub_769CB exe 0x6D80B (the 48-word map DS:540C, item+17 + 4 in 1..29)
public sealed class InventoryCells(GameWorld world)
{
    /// <summary>The words of the cell map.</summary>
    // orig: DS:540C points at 48 words (the 96-byte allocation of sub_7536B)
    public const int Count = 48;

    /// <summary>The first control of the cells.</summary>
    public const int FirstControl = 0x2BD0;

    /// <summary>The last control of the character's own cells (cell 29), and the first of the secondary six.</summary>
    public const int LastOwnControl = 0x2BE9;

    /// <summary>The last control of the secondary owner's cells (cell 35).</summary>
    public const int LastControl = ScreenIds.LastListControl;

    /// <summary>The first worn, pack and secondary cells.</summary>
    public const int FirstWorn = 4;
    public const int FirstPack = 18;
    public const int FirstSecondary = 30;
    public const int EndSecondary = 36;

    /// <summary>The map entry of a cell with no item.</summary>
    public const short Empty = -1;

    private readonly short[] _map = [.. Enumerable.Repeat(Empty, Count)];

    /// <summary>The world whose items the cells show.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The actor the map was built for, -1 before the first build.</summary>
    public short Actor { get; private set; } = -1;

    /// <summary>The graph of the character, collected by the last build.</summary>
    public ContentList? Graph { get; private set; }

    /// <summary>The graph node each cell holds, or <see cref="Empty"/> (the original's DS:540C words).</summary>
    public IReadOnlyList<short> Map => _map;

    /// <summary>The cell a control stands for: the control minus 0x2BD0, plus four.</summary>
    // orig: sub_77472 exe 0x6E2B2: di = control - 0x2BD0 + 4
    public static int CellOfControl(int control) => control - FirstControl + FirstWorn;

    /// <summary>The GUI control id of an inventory cell: the worn cells start at the first cell control, one control per cell.</summary>
    public static int ControlOfCell(int cell) => cell - FirstWorn + FirstControl;

    /// <summary>Whether a control is one of the character inventory's cells.</summary>
    public static bool IsCellControl(int control) => control is >= FirstControl and <= LastControl;

    /// <summary>Where a cell lies.</summary>
    public static CellRegion Region(int cell) => cell switch
    {
        >= FirstWorn and < FirstPack => CellRegion.Worn,
        >= FirstPack and < FirstSecondary => CellRegion.Pack,
        >= FirstSecondary and < EndSecondary => CellRegion.Secondary,
        _ => CellRegion.None,
    };

    /// <summary>The cell an item's position byte names (item + 17, plus four), or -1 when it names none (not in 1..29 after the addition).</summary>
    // orig: sub_769CB exe 0x6D80B: di = item[17] + 4, taken for 0 < di < 30
    public static int CellOfPosition(sbyte position)
    {
        var cell = position + FirstWorn;
        return cell is > 0 and < FirstSecondary ? cell : -1;
    }

    /// <summary>
    /// Rebuilds the actor's inventory through sinv's <see cref="CharacterInventory.Rebuild"/> (it repairs invalid position bytes, as the original does) and takes
    /// its graph and cell map.
    /// </summary>
    // orig: sub_769CB exe 0x6D80B (CharacterInventory.Rebuild); the cell map is DS:540C (InventoryState.CellMap), the graph 3B6A's four buffers
    public void Build(short actor)
    {
        var state = World.Inventory.State;
        state.SelectedActor = actor;
        Actor = actor;
        World.Inventory.Rebuild(actor);
        Array.Copy(state.CellMap, _map, Count);
        var graph = state.CharacterGraphs[actor];
        Graph = new ContentList(graph, (sbyte)graph[1], (ushort)BinaryPrimitives.ReadInt16LittleEndian(graph.AsSpan(6)));
    }

    /// <summary>The item pool index a cell holds, or -1.</summary>
    public int ItemAt(int cell)
    {
        if ((uint)cell >= Count || _map[cell] == Empty || Graph is null)
        {
            return -1;
        }
        return Graph[_map[cell]].Index;
    }

    /// <summary>The six cells of a container owner: the item pool index each holds, or -1 (the position byte minus one).</summary>
    // orig: the maintainers' notes (not published): the six-cell rebuild gathers the owner and maps an item to cell (position - 1)
    // orig: sub_65B79 exe 0x5B8B9; DIVERGENCE: read only, the repairs of the original's rebuild are scontainer's
    public int[] ContainerItems(short owner)
    {
        var cells = new[] { -1, -1, -1, -1, -1, -1 };
        var list = World.Contents.Gather(owner);
        var records = new CombatRecords(World.Objects);
        for (var node = 0; node < list.Count; node++)
        {
            var entry = list[node];
            if (entry.Kind == ObjectKind.Item && (sbyte)records.Item(entry.Index)[CombatRecords.ItemSlot] - 1 is var cell and >= 0 and < 6)
            {
                cells[cell] = entry.Index;
            }
        }
        return cells;
    }

    /// <summary>The first free cell of the pack, or -1 when it is full.</summary>
    // orig: the split's search for an empty cell (sub_77472's helper at overlay offset 0x3945)
    public int FirstFreePackCell()
    {
        for (var cell = FirstPack; cell < FirstSecondary; cell++)
        {
            if (_map[cell] == Empty)
            {
                return cell;
            }
        }
        return -1;
    }

    /// <summary>An item's external id (item + 0).</summary>
    public int ExternalId(int item) => BinaryPrimitives.ReadInt16LittleEndian(new CombatRecords(World.Objects).Item(item)[CombatRecords.ItemId..]);

    /// <summary>The item's quantity word (item + 2).</summary>
    public int Quantity(int item) => BinaryPrimitives.ReadInt16LittleEndian(new CombatRecords(World.Objects).Item(item)[CombatRecords.ItemCount..]);
}
