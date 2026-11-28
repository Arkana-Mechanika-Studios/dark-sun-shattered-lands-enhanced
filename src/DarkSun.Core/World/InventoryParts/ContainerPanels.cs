using DarkSun.Core.Frontend;
using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The pack and pouch panels of the character inventory window: opening the container an item in a cell holds (the six cells of the lower or upper
/// region), closing them, and the two pictures that mark the opening. Overlay 158's small routines.
/// </summary>
// orig: overlay 158 sub_6652D exe 0x5C26D (named symbolic assembly, read against it), sub_6678B exe 0x5C4CB, sub_6683D exe 0x5C57D, sub_668EF exe 0x5C62F,
// sub_668FE exe 0x5C63E, sub_6693C exe 0x5C67C, sub_65290 exe 0x5AFD0 (matched), sub_66777 exe 0x5C4B7 (named symbolic assembly); tests: ContainerPanelsTests
public sealed class ContainerPanels(GameWorld world, PieceBitmaps pieces)
{
    /// <summary>The picture id the original uses for a pouch (a container whose template class nibble is not 5: the upper region, cells 42..47).</summary>
    public const int PouchContainer = 0x32CA;

    /// <summary>The picture id for a pack (class nibble 5: the lower region, cells 36..41).</summary>
    public const int PackContainer = 0x32CB;

    /// <summary>The first control of the pack's six cells.</summary>
    public const int PackFirstControl = 0x2BF0;

    /// <summary>The first control of the pouch's six cells.</summary>
    public const int PouchFirstControl = 0x2BF6;

    /// <summary>The user field of the container's own cells: the handler sub_75F08 exe 0x6CD48 (the original stores the far address of its stub 4265:005C).</summary>
    // DIVERGENCE: the user field of an AFPM control is a far pointer in the original; the rewrite stores the file offset of the routine it points at
    public const uint ContainerCellHandler = 0x6CD48;

    /// <summary>The user field of the cells of the other region: the handler sub_758B1 exe 0x6C6F1 (stub 4265:0057).</summary>
    public const uint CharacterCellHandler = 0x6C6F1;

    private const int NoCell = -1;
    private const int RegionCells = 6;
    private const int FirstPackCell = 36;
    private const int FirstPouchCell = 42;
    private const int ClassNibble = 0xF;
    private const int PackClass = 5;
    private const int OpenedStatus = 0x66;
    private const int ClosedStatus = 0xA0;
    private const int SetBits = 1;
    private const int MarkerOffset = 0x12;

    /// <summary>The world whose inventory the panels belong to.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The inventory window (3B6A:003C), set by the screen's opener; the panels' controls are looked up in it.</summary>
    public GuiControls? Window { get; set; }

    private CharacterInventory Inventory => World.Inventory;

    private InventoryState State => Inventory.State;

    private GuiControls RequiredWindow => Window ?? throw new InvalidOperationException("The inventory window is not open (3B6A:003C is null).");

    /// <summary>
    /// Opens the container held by the item in a cell, closing the one open before. The item's template must be a container (flag 8 at +15); a
    /// class nibble of 5 makes it a pack (cells 36..41), any other a pouch (42..47). The marker pictures are drawn, the container is recorded in the
    /// state words, the controls of the six cells get their handlers and status bits, and the cells' frames and items are drawn.
    /// </summary>
    /// <param name="cell">the character inventory cell (0..47) of the item</param>
    /// <returns>true when a container was opened, false for an empty cell or an item that is no container</returns>
    // orig: sub_6652D exe 0x5C26D: the map word DS:540C[cell]; the item of that node of the actor's graph (DS:541A[3931:025B]); its template (item +10) below
    // 0x270F with flag 8 at +15; sub_668EF; sub_6683D(id), sub_284FD(1), sub_70F38(15), sub_6678B(id); the state words DS:5410..5418; sub_688DC for the
    // parent; sub_769CB through 4265:0061; then for six cells sub_3B1F6 / sub_3B243 on both regions' controls and the cell's drawing
    // (the stubs 4265:007A = sub_76DEB, then sub_76E9E, and 4265:0075 = sub_7702F when the cell holds an item; the stub words 0x1EAB and 0x20EF are
    // offsets in overlay 175, which starts at exe 0x6BD80)
    // C: the map word is read without a range check on the cell
    // DIVERGENCE: the redraw sub_284FD(1) and the pause of 15 ticks sub_70F38(15) between the two marker pictures belong to the host (replaced.csv)
    public bool Open(int cell)
    {
        var map = State.CellMap;
        if (map[cell] == NoCell)
        {
            return false;
        }
        var graph = State.CharacterGraphs[State.SelectedActor];
        var node = map[cell];
        var item = new ContentEntry(graph, node).Index;
        var template = (ushort)CombatRecords.Word(World.CombatRecords.Item(item), CombatRecords.ItemType);
        if (template >= ObjectStore.NoObject || (World.CombatRecords.Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.Container) == 0)
        {
            return false;
        }
        CloseBoth();
        var container = (World.CombatRecords.Template(template)[CombatRecords.TypeClass] & ClassNibble) == PackClass ? PackContainer : PouchContainer;
        DrawOpeningMarker(container);
        DrawOpenedMarker(container);
        if (container == PouchContainer)
        {
            State.PouchOpen = true;
            State.PouchCell = (short)cell;
        }
        else
        {
            State.PackOpen = true;
            State.PackCell = (short)cell;
            State.ContainerParent = ContainerOf(graph, node) != 0 ? State.PouchCell : (short)0;
        }
        Inventory.Rebuild(State.SelectedActor);
        var window = RequiredWindow;
        var own = container == PouchContainer ? PouchFirstControl : PackFirstControl;
        var other = container == PouchContainer ? PackFirstControl : PouchFirstControl;
        var first = container == PouchContainer ? FirstPouchCell : FirstPackCell;
        for (var i = 0; i < RegionCells; i++)
        {
            window.SetUserData(own + i, ContainerCellHandler);
            window.ChangeStatus(own + i, OpenedStatus, SetBits);
            window.SetUserData(other + i, CharacterCellHandler);
            window.ChangeStatus(other + i, ClosedStatus, SetBits);
            Inventory.DrawCell(first + i);
            Inventory.DrawSecondaryFrame(first + i);
            if (State.CellMap[first + i] != NoCell)
            {
                Inventory.Presentation.DrawCellItem(first + i);
            }
        }
        return true;
    }

    /// <summary>
    /// The control callback of the cells that hold a container: it opens the container of the cell the control stands for (the control minus 0x2BD0, plus
    /// four).
    /// </summary>
    /// <param name="message">the callback's message: the kind, then the control id</param>
    // orig: sub_66777 exe 0x5C4B7 (named symbolic assembly): sub_6652D(control - 0x2BD0 + 4) through its near call; the message's kind and action are not read
    // DIVERGENCE: the original returns what sub_6652D leaves in AX; the window system does not look at it, so nothing is returned
    public void OpenFromControl(ReadOnlySpan<short> message) => Open(message[1] - InventoryCells.FirstControl + InventoryCells.FirstWorn);

    /// <summary>Closes the pack and the pouch.</summary>
    // orig: sub_668EF exe 0x5C62F (matched): sub_668FE, then sub_6693C
    public void CloseBoth()
    {
        ClosePack();
        ClosePouch();
    }

    /// <summary>Closes the pack: its state word is cleared and the user fields of its six controls are zeroed.</summary>
    // orig: sub_668FE exe 0x5C63E (matched): DS:5416 = 0, then sub_3B1F6(3B6A:003C, 0x2BF0 + i, 0) for i in 0..5
    public void ClosePack()
    {
        State.PackOpen = false;
        ClearUserData(PackFirstControl);
    }

    /// <summary>Closes the pouch: its state word is cleared and the user fields of its six controls are zeroed.</summary>
    // orig: sub_6693C exe 0x5C67C (matched): DS:5418 = 0, then sub_3B1F6(3B6A:003C, 0x2BF6 + i, 0) for i in 0..5
    public void ClosePouch()
    {
        State.PouchOpen = false;
        ClearUserData(PouchFirstControl);
    }

    private void ClearUserData(int first)
    {
        var window = RequiredWindow;
        for (var i = 0; i < RegionCells; i++)
        {
            window.SetUserData(first + i, 0);
        }
    }

    /// <summary>Draws the first of the two marker pictures of an opening container (5 for a pouch, 7 for a pack).</summary>
    // orig: sub_6683D exe 0x5C57D (matched): the left of cell 6's control and the top of cell 5's through sub_7869C, the table picture drawn 0x12 right
    // and below them (sub_7BD24, gfx_draw_bitmap_checked(1, x, y, 0, bitmap, 0))
    // UNCERTAIN: which of the two pictures is the opening one is told by the order sub_6652D draws them in
    public void DrawOpeningMarker(int container) => DrawMarker(container == PouchContainer ? 5 : 7);

    /// <summary>Draws the second marker picture, the one that stays (4 for a pouch, 6 for a pack).</summary>
    // orig: sub_6678B exe 0x5C4CB (matched): as sub_6683D with the pictures 4 and 6
    public void DrawOpenedMarker(int container) => DrawMarker(container == PouchContainer ? 4 : 6);

    private void DrawMarker(int picture)
    {
        var (left, top) = CellRectangles.PanelCorner(RequiredWindow);
        pieces.Draw(picture, left + MarkerOffset, top + MarkerOffset, 0);
    }

    /// <summary>The callback that rebuilds the six-cell container, as a control handler (it answers 0).</summary>
    // orig: sub_65290 exe 0x5AFD0 (matched): sub_65B79 (ContainerInventory.Rebuild), then 0
    public int RebuildSixCell()
    {
        World.Containers.Rebuild();
        return 0;
    }

    // The node of the container that holds a node, skipping the chain of next-item links (0 for the character's own slots).
    // DUPLICATE: the rule of sub_688DC, as CharacterInventory.ContainerOf, which is private there (and that file was not open to edits when this was
    // written); once it is internal this method goes and Open calls it
    private int ContainerOf(byte[] graph, int node)
    {
        var layout = World.Objects.Layout;
        while (node > 0 && (uint)new ContentEntry(graph, node).Field < ObjectLayout.FieldCount
            && layout.Type(new ContentEntry(graph, node).Field) == ObjectStore.NextItemType)
        {
            node = new ContentEntry(graph, node).Parent;
        }
        return new ContentEntry(graph, node).Parent;
    }
}
