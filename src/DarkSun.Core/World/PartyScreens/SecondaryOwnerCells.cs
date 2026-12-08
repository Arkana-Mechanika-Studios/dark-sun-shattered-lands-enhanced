using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The six cells of a secondary owner (a shop or another creature) beside the character inventory: the display numbers its item records get, the page of
/// six the cells show, and picking an item out of a cell into the cursor.
/// </summary>
// orig: overlay 193: sub_8AE3A exe 0x8347A (mechanical asm), sub_8B362 exe 0x839A2 (mechanical asm); the state is DS:9408 (the six cell words), DS:2ED0 (the
// page), DS:542A (the owner's combat record) and DS:542E (the owner's graph); the owner and the held item are InventoryState's (DS:179C, 179E, 17A0 and
// 3B6A:0040); tests: PartyScreenRulesTests
public sealed partial class SecondaryOwnerCells(GameWorld world)
{
    /// <summary>The cells a page shows.</summary>
    public const int Cells = 6;

    /// <summary>The cell word of a cell that shows nothing.</summary>
    public const short Empty = -1;

    /// <summary>The control of the button that pages the cells (MORE).</summary>
    // the button id sub_8AE3A passes to the button state routine (the character screen's window 3B6A:003C); UNCERTAIN: the button's label is not traced
    public const int PageButton = 0x33F7;

    // the graph row kind word of an item and the largest pool index an item row may name
    private const int ItemKind = 1;
    private const byte DuplicateMark = 0xFF;
    // the slot request and the link of the moves into the cursor's owner (the same as the six-cell container's pickup)
    private const int CursorRequest = -1;
    private const int CursorLink = -1;

    /// <summary>The world whose items are shown.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The graph node each cell shows (-1 for none). They start at 0 and keep their values until the owner's items are numbered again.</summary>
    // orig: DS:9408, six words, 0 in the executable's data; only sub_8AE3A sets them (to -1, then the numbered rows), so an inventory opened with a counterpart that is
    // not a creature (sub_7536B gives the cells their handler but does not number them) presses and describes the words as an earlier shop left them, or 0
    // BUG: with such a counterpart the cells name rows of an empty owner graph, so they offer item 0 (or the rows an earlier shop left) for sale
    // (found by screens/cr16-screen-odd-counterpart-cells-c1)
    public short[] CellNodes { get; } = new short[6];

    /// <summary>The page of cells shown: the cells are the items numbered 6 * page + 1 to 6 * page + 6.</summary>
    // orig: DS:2ED0
    public ushort Page { get; set; }

    /// <summary>The graph of the secondary owner, collected by the numbering and the selection.</summary>
    // orig: DS:542E (80 nodes)
    public byte[] Graph { get; set; } = new byte[ObjectGraphs.BufferSize];

    /// <summary>The pool index of the owner's combat record (-1 for none).</summary>
    // orig: DS:542A, a far pointer into the combat pool (set by the inventory's opener sub_7536B from the owner's catalog entry)
    public int OwnerCombatant { get; set; } = -1;

    /// <summary>The controls of the window that holds the paging button, or null while there is none.</summary>
    // orig: 3B6A:003C, the character screen's window
    // DIVERGENCE: without a window the button state is not set (the original would call the button routine with a null window)
    public GuiControls? Window { get; set; }

    private InventoryState State => World.Inventory.State;

    private CombatRecords Records => World.CombatRecords;

    /// <summary>
    /// Numbers the items of the secondary owner and fills the six cells of the page: an item that has another item of its template after it in the owner's
    /// graph is marked as a duplicate (its position byte becomes 0xFF), any other is numbered 1, 2, ... in the graph's order, and the cell of its number on
    /// the page shows its node. When the page shows nothing but items exist beyond it, the page returns to the first. The paging button is enabled when more
    /// than six items are numbered.
    /// </summary>
    /// <param name="ownerCombatant">The pool index of the owner's combat record (DS:542A); the owner is only listed when its word +6 is not 0.</param>
    /// <param name="owner">The owner's object handle.</param>
    // orig: sub_8AE3A exe 0x8347A (mechanical asm, overlay 193; checked against the asm; called far from overlay 175 and near by sub_8B362):
    // the six cell words are set to -1; the graph is collected (sub_2BACD, ObjectGraphs.Collect) into DS:542E; for each item row (kind word 1, index below
    // 0x270F) a later item row with the same first word of its record (the template, +0) marks it 0xFF in the item record's byte +0x11 and goes on; any
    // other row takes the next number there. The number less one is placed when it lies in [6 * page, 6 * page + 6) (the cell is number - 6 * page), else
    // the overflow flag is set; after the pass, when (the item count / 6 is at most the page, or the flag is set) and nothing was placed and an item was
    // numbered, the page is 0 and the pass starts again; then the button 0x33F7 (sub_3A8EA, GuiControls.SetState) takes state 1 for six items or fewer, else 0
    // C: the item count, the number and the cell arithmetic are 16-bit words; the number is stored as a byte and read back as a signed byte (from the 128th
    // item on it is negative and no longer fits a page); the page tests compare unsigned words
    // C: the return value of the original is not defined and nothing reads it
    // DIVERGENCE: an owner with no combat record counts as one whose word +6 is 0 (the original would read through a null pointer)
    public void Renumber(int ownerCombatant, int owner)
    {
        var nothingPlaced = true;
        while (true)
        {
            var overflow = false;
            Array.Fill(CellNodes, Empty);
            if (!HasTemplate(ownerCombatant))
            {
                return;
            }
            var count = World.Contents.Gather(owner, Graph).Count;
            var numbered = 0;
            for (var row = 0; row < count; row++)
            {
                if (!IsItemRow(row))
                {
                    continue;
                }
                var item = Records.Item(ObjectGraphs.Node(Graph, row).Index);
                var duplicate = false;
                for (var later = row + 1; later < count && !duplicate; later++)
                {
                    if (IsItemRow(later) && CombatRecords.Word(item, 0) == CombatRecords.Word(Records.Item(ObjectGraphs.Node(Graph, later).Index), 0))
                    {
                        item[CombatRecords.ItemSlot] = DuplicateMark;
                        duplicate = true;
                    }
                }
                if (duplicate)
                {
                    continue;
                }
                numbered = (short)(numbered + 1);
                item[CombatRecords.ItemSlot] = (byte)numbered;
                var number = (ushort)((sbyte)item[CombatRecords.ItemSlot] - 1);
                var first = (ushort)(Page * Cells);
                if (first > number || (ushort)((ushort)(Page + 1) * Cells) <= number)
                {
                    overflow = true;
                }
                else
                {
                    CellNodes[(ushort)(number - first)] = (short)row;
                    nothingPlaced = false;
                }
            }
            var pages = numbered / Cells;
            if (((ushort)pages <= Page || overflow) && nothingPlaced && numbered != 0)
            {
                Page = 0;
                continue;
            }
            Window?.SetState(PageButton, numbered > Cells ? 0 : 1);
            return;
        }
    }

    /// <summary>
    /// Takes the item of a cell into the cursor: the owner is numbered again, the item (with what it holds) moves to the held owner, the cursor selects it,
    /// and the owner is numbered once more. When the owner has another item of the same template (a stack split over several rows), an item of that
    /// template and quantity is made for the owner again before the last numbering.
    /// </summary>
    /// <param name="cell">The cell, 0 to 5.</param>
    // orig: sub_8B362 exe 0x839A2 (mechanical asm, overlay 193; checked against the asm): sub_8AE3A (the near call at 055A), the owner's graph collected
    // (sub_2BACD) and compared, row by row, with the cell's row (the first word of the item records, +0); the held owner's graph collected into 3B6A:0040;
    // sub_2C18C (ObjectContents.Move, request -1, link -1, parent 0) moves the cell's node into it, and a failure ends the function; the held graph is
    // collected again and DS:17A0 is its first row of kind 1 (its count when there is none); sub_8AE3A; when a twin was found, sub_7472E (GameWorld.CreateItems)
    // of the owner, the held item's template (the absolute value of its first word), its quantity (word +2), the owner's graph, a local buffer and slot -2;
    // sub_8AE3A
    // C: the result of sub_7472E is compared with the held item's quantity and nothing reads the comparison
    // C: the owner is numbered once before the pick and twice after it (the original's two paths join at the last call)
    // UNCERTAIN: why a twin makes a new item of the same template is not traced (the shop keeps its stock); making items needs GameWorld.ItemFactory, without
    // one the call raises ScriptUnsupportedException as every other item making does
    // DIVERGENCE: a cell outside 0 to 5, an empty cell or a node outside the collected graph ends the function after the first numbering (the original
    // reads and moves records before the buffers)
    public void Select(int cell)
    {
        Renumber(OwnerCombatant, State.SecondaryOwner);
        var contents = World.Contents;
        var source = contents.Gather(State.SecondaryOwner, Graph);
        if ((uint)cell >= Cells || (uint)CellNodes[cell] >= (uint)source.Count)
        {
            return;
        }
        var picked = CellNodes[cell];
        var twin = false;
        var template = TemplateOf(picked);
        for (var row = 0; row < source.Count && !twin; row++)
        {
            twin = row != picked && template == TemplateOf(row);
        }
        var held = contents.Gather(State.HeldOwner, State.HeldGraph);
        if (!contents.Move(source, picked, CursorRequest, held, CursorLink))
        {
            return;
        }
        held = contents.Gather(State.HeldOwner, State.HeldGraph);
        var node = 0;
        while (node < held.Count && ObjectGraphs.Node(State.HeldGraph, node).Kind != ItemKind)
        {
            node++;
        }
        State.HeldNode = (short)node;
        Renumber(OwnerCombatant, State.SecondaryOwner);
        if (twin)
        {
            var record = Records.Item(ObjectGraphs.Node(State.HeldGraph, 0).Index);
            var id = CombatRecords.Word(record, CombatRecords.ItemId);
            World.CreateItems(State.SecondaryOwner, (short)(id < 0 ? -id : id), CombatRecords.Word(record, CombatRecords.ItemCount),
                ObjectContents.AnyPackSlot, Graph, new byte[ObjectGraphs.BufferSize]);
        }
        Renumber(OwnerCombatant, State.SecondaryOwner);
    }

    // whether the owner's combat record names a template (its word +6 is not 0)
    private bool HasTemplate(int ownerCombatant) =>
        ownerCombatant >= 0 && CombatRecords.Word(Records.Combatant(ownerCombatant), CombatRecords.ExternalId) != 0;

    // whether a graph row is an item row: kind word 1 and a pool index below 0x270F (unsigned)
    private bool IsItemRow(int row)
    {
        var node = ObjectGraphs.Node(Graph, row);
        return node.Kind == ItemKind && (ushort)node.Index < ObjectStore.NoObject;
    }

    // the first word of the item record a graph row names: its template
    private short TemplateOf(int row) => CombatRecords.Word(Records.Item(ObjectGraphs.Node(Graph, row).Index), 0);
}
