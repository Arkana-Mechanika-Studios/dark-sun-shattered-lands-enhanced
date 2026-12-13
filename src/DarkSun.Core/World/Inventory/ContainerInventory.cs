using DarkSun.Core.Frontend;
using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.Text;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.World.Inventory;

/// <summary>The six-cell container window's operations (part "scontainer"): a chest, corpse or pack opened from the world.</summary>
// orig: overlay 158; the cells are InventoryState's SixCell* cells
public sealed class ContainerInventory(GameWorld world)
{
    private const int Cells = 6;
    private const int NoNode = -1;
    private const int FirstCellControl = ScreenIds.FirstListControl;
    private const int NegativeLink = -1;
    private const int HeldPrompt = 0x1773;
    private const int IconField = CombatRecords.ItemIcon;
    private const int ValueField = CombatRecords.ItemValue;
    private const int UseWithFlag = 0x20;

    /// <summary>The world whose items move.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>Whether the container window is open (the window pointer DS:4952 is not null).</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Where the resource of an item's icon comes from (the OJFF definition, word +12); null reads none.</summary>
    public IResourceSource? Resources { get; set; }

    private InventoryState State => World.Inventory.State;

    private IItemUsePresentation Presentation => World.ItemUse.Presentation;

    private CombatRecords Records => World.CombatRecords;

    /// <summary>Opens the six-cell inventory of an owner.</summary>
    // orig: sub_6529C exe 0x5AFDC (mechanical asm): DS:05EA = 0, DS:05E6 = owner, the scene is suspended (sub_27B2A: the world UI state 1 -> 2), the
    // 80-node graph DS:494E is allocated, the cursor is the held item's icon (its icon word 0x270F is first computed) or the default, the window
    // 0x34BD with the controls 0x2BCD..0x2BD2 is made (presentation), the cells are rebuilt and the default cursor set
    public void Open(short owner)
    {
        State.SixCellState = 0;
        State.SixCellOwner = owner;
        World.SuspendScene();
        State.SixCellGraph = new byte[InventoryState.GraphBytes];
        ShowCursor();
        Presentation.OpenContainerWindow(owner);
        IsOpen = true;
        Rebuild();
        Presentation.SetPrompt(GuiCursorResource.Default, 1);
    }

    private bool Holding => State.HeldNode != NoNode;

    /// <summary>Shows the held item's icon as the cursor (filling the item's icon word first when it is still empty), or the default cursor when nothing is held.</summary>
    private void ShowCursor()
    {
        if (Holding)
        {
            var item = HeldFirstItem();
            if (CombatRecords.Word(Records.Item(item), IconField) == ObjectStore.NoObject)
            {
                CombatRecords.SetWord(Records.Item(item), IconField, ItemIcon(item));
            }
            Presentation.SetPrompt(HeldIcon(), 0);
        }
        else
        {
            Presentation.SetPrompt(GuiCursorResource.Default, 1);
        }
    }

    /// <summary>The pool index of the held graph's first item.</summary>
    // orig: the word 3B6A:0044 (the held graph's first row, read in place: a gather would leave the catalog's reference entry 0x208 set, which the recording shows untouched)
    public int HeldFirstItem() => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(State.HeldGraph.AsSpan(4));

    /// <summary>The icon of the held item: its icon word, computed and stored when it is 0; 0x1773 without a held item.</summary>
    // orig: sub_7BEF3 exe 0x73543 (matched)
    public int HeldIcon()
    {
        if (!Holding)
        {
            return HeldPrompt;
        }
        var record = Records.Item(HeldFirstItem());
        var icon = CombatRecords.Word(record, IconField);
        if (icon == 0)
        {
            icon = (short)ItemIcon(HeldFirstItem());
            CombatRecords.SetWord(record, IconField, icon);
        }
        return icon;
    }

    /// <summary>The icon an item's object definition names.</summary>
    // orig: sub_7B837 exe 0x72B47 (matched): the OJFF resource of the negated external id, its word +12; 0 when the read fails
    public int ItemIcon(int item)
    {
        var id = (short)-CombatRecords.Word(Records.Item(item), CombatRecords.ItemId);
        var bytes = Resources?.Read(ResourceKind.Definition, id);
        return bytes is { Length: >= 14 } ? bytes[12] | bytes[13] << 8 : 0;
    }

    /// <summary>Rebuilds the six-cell map.</summary>
    // orig: sub_65B79 exe 0x5B8B9 (mechanical asm; the cell icons are sub_659CC exe 0x5B70C): the cells are cleared; the owner is gathered; each item
    // except the container's own whose position byte (+17) less one is 0..5 takes that cell. A position outside 1..6 is repaired: the first such
    // item (position above 6 or at most 0) takes the first free cell and the pass starts again. Each occupied cell's item gets its icon word when
    // it has none
    public void Rebuild()
    {
        Array.Fill(State.SixCellNodes, (short)NoNode);
        while (true)
        {
            var list = World.Contents.Gather(State.SixCellOwner, State.SixCellGraph);
            var own = World.Objects.Entry(State.SixCellOwner).Index;
            var repair = false;
            for (var i = 0; i < list.Count; i++)
            {
                if (!IsStoredItem(list, i, own))
                {
                    continue;
                }
                var position = (sbyte)Records.Item(list[i].Index)[CombatRecords.ItemSlot] - 1;
                if (position is >= 0 and < Cells)
                {
                    State.SixCellNodes[position] = (short)i;
                }
                else
                {
                    repair = true;
                }
            }
            if (!repair || FirstFreeCell() is not { } free || !RepairOne(list, own, free))
            {
                break;
            }
        }
        for (var cell = 0; cell < Cells; cell++)
        {
            if (State.SixCellNodes[cell] != NoNode)
            {
                DrawIcon(cell);
            }
        }
        Presentation.RedrawContainer();
    }

    // an item entry with a valid pool index that is not the container's own item (the catalog entry of the owner)
    private static bool IsStoredItem(ContentList list, int i, int own) =>
        list[i].Kind == ObjectKind.Item && (ushort)list[i].Index < ObjectStore.NoObject && list[i].Index != own;

    private int? FirstFreeCell()
    {
        for (var cell = 0; cell < Cells; cell++)
        {
            if (State.SixCellNodes[cell] == NoNode)
            {
                return cell;
            }
        }
        return null;
    }

    // the first item with a position outside 1..6 takes the free cell: true when one was repaired (the pass then starts again)
    private bool RepairOne(ContentList list, int own, int free)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (!IsStoredItem(list, i, own))
            {
                continue;
            }
            var position = (sbyte)Records.Item(list[i].Index)[CombatRecords.ItemSlot];
            if (position > Cells || position <= 0)
            {
                Records.Item(list[i].Index)[CombatRecords.ItemSlot] = (byte)(free + 1);
                return true;
            }
        }
        return false;
    }

    // orig: sub_659CC exe 0x5B70C: the item's icon word is filled in when it is 0 (the drawing is the presentation's)
    private void DrawIcon(int cell)
    {
        var item = World.Contents.Gather(State.SixCellOwner, State.SixCellGraph)[State.SixCellNodes[cell]].Index;
        var record = Records.Item(item);
        if (CombatRecords.Word(record, IconField) == 0)
        {
            CombatRecords.SetWord(record, IconField, ItemIcon(item));
        }
    }

    /// <summary>Closes the six-cell inventory.</summary>
    // orig: sub_65E7D exe 0x5BBBD (matched): DS:05E6 = 9999; an open item details window is closed; the graph, the window and the bitmaps are freed;
    // the scene resumes (sub_27CC9); with an item still held the input mode is set to 3 (sub_28197(3)) and the item is put down (sub_13C77 for the
    // active actor and the held owner). Native sweeps/screens/cr16-screen-container-close-held-k2: the mode is 3 after the close
    public void Close()
    {
        State.SixCellOwner = ObjectStore.NoObject;
        if (World.ItemUse.DetailsOpen)
        {
            World.ItemUse.CloseDetails();
        }
        if (IsOpen)
        {
            Presentation.CloseContainerWindow();
            IsOpen = false;
        }
        World.ResumeScene();
        if (Holding)
        {
            World.Engine.Input.Set(3);
            World.ItemUse.Services.PutDownHeld(World.CombatInput.ActiveActor, State.HeldOwner);
        }
    }

    /// <summary>Selects a cell: pick up, place, exchange or use-with.</summary>
    // orig: sub_65F30 exe 0x5BC70 (mechanical asm): an empty cursor picks up an occupied cell; with a held item, an empty cell places it, an
    // occupied one enters the use-with script when the held object's or the target's flags include 0x20 (the container closes first; "NOTHING
    // HAPPENS" when the script refuses), else exchanges; the cells are rebuilt and the cursor set to the held item's icon (computed when its word
    // is 0x270F) or the default
    public void Select(int cell)
    {
        var services = World.ItemUse.Services;
        if (!Holding)
        {
            if (State.SixCellNodes[cell] != NoNode)
            {
                Pickup(cell);
            }
        }
        else if (State.SixCellNodes[cell] == NoNode)
        {
            Place(cell);
        }
        else
        {
            var scratch = World.ItemUse.ScratchHandle;
            var target = World.Contents.Gather(State.SixCellOwner, State.SixCellGraph)[State.SixCellNodes[cell]].Index;
            World.Objects.SetEntry(scratch, ObjectKind.Item, target);
            if ((services.ObjectFlags(State.HeldOwner) & UseWithFlag) != 0 || (services.ObjectFlags(scratch) & UseWithFlag) != 0)
            {
                Close();
                World.ResumeScene();
                if (!services.UseWith(State.SelectedActor, State.HeldOwner, scratch))
                {
                    Presentation.Message(OriginalText.Get(OriginalMessage.NothingHappens));
                }
                return;
            }
            Exchange(cell);
        }
        Rebuild();
        ShowCursor();
    }

    /// <summary>
    /// The container window's cell callback: control 0x2BCD..0x2BD2 is a cell; the pointer entering (<see cref="GuiPointerAction.Enter"/>) sets the state flag 1, the left
    /// button coming up (<see cref="GuiPointerAction.Release"/>) closes the details and selects the cell, the right button coming up (<see cref="GuiPointerAction.RightRelease"/>) opens the details of the cell's item at the given position.
    /// </summary>
    // orig: sub_6549C exe 0x5B1DC (mechanical asm; the action table at link 074C: 2, 4, 0x20, 0x80); the highlight drawing is the presentation's
    // DIVERGENCE: the hover drawing and the details window's overlap tests are not reproduced; DS:0BBF is not modelled
    public int Callback(int control, int action, int x = 0, int y = 0)
    {
        var cell = control - FirstCellControl;
        switch (action)
        {
            case GuiPointerAction.Enter:
                State.SixCellState = 1;
                break;
            case GuiPointerAction.Release:
                if (World.ItemUse.DetailsOpen)
                {
                    World.ItemUse.CloseDetails();
                }
                Select(cell);
                break;
            case GuiPointerAction.RightRelease:
                if (World.ItemUse.DetailsOpen)
                {
                    World.ItemUse.CloseDetails();
                }
                if ((uint)cell < Cells && State.SixCellNodes[cell] != NoNode)
                {
                    var item = World.Contents.Gather(State.SixCellOwner, State.SixCellGraph)[State.SixCellNodes[cell]].Index;
                    World.ItemUse.OpenDetails(item, x, y, 0);
                }
                break;
        }
        return 0;
    }

    // the first item node of a graph, or its count when it has none (the loops of the original)
    private static int FirstItemNode(ContentList list)
    {
        var i = 0;
        while (i < list.Count && list[i].Kind != ObjectKind.Item)
        {
            i++;
        }
        return i;
    }

    /// <summary>Exchanges the held item with a cell's.</summary>
    // orig: sub_66085 exe 0x5BDC5 (matched): a native temporary owner (sub_2A137) holds the cell's item while the held one is placed
    // (sub_66189), then the old item goes to the held owner (the negative-link mover) and becomes the held node; the temporary owner is freed
    // (sub_2A0A5). The intermediate moves are not rolled back when one fails
    public void Exchange(int cell)
    {
        var temp = World.Resolver.FreeLists.Pop(CatalogList.Actors);
        if (temp == ObjectStore.NoObject)
        {
            return;
        }
        var contents = World.Contents;
        var container = contents.Gather(State.SixCellOwner, State.SixCellGraph);
        var scratch = new byte[InventoryState.GraphBytes];
        var holder = contents.Gather(temp, scratch);
        contents.Move(container, State.SixCellNodes[cell], -1, holder, NegativeLink);
        Place(cell);
        var held = contents.Gather(State.HeldOwner, State.HeldGraph);
        holder = contents.Gather(temp, scratch);
        contents.Move(holder, FirstItemNode(holder), -1, held, NegativeLink);
        held = contents.Gather(State.HeldOwner, State.HeldGraph);
        State.HeldNode = (short)FirstItemNode(held);
        World.Resolver.Release(temp);
    }

    /// <summary>Places the held item in a cell.</summary>
    // orig: sub_66189 exe 0x5BEC9 (matched): both owners are gathered; the held graph's first item entry moves under the container's first item
    // entry through the pack field (79) with slot request -1; on success the item's position byte becomes cell + 1 and the held node clears.
    // This is container placement: no equipment hooks run
    public void Place(int cell)
    {
        var contents = World.Contents;
        var container = contents.Gather(State.SixCellOwner, State.SixCellGraph);
        var parent = FirstItemNode(container);
        var held = contents.Gather(State.HeldOwner, State.HeldGraph);
        var node = FirstItemNode(held);
        var item = held[node].Index;
        if (contents.Move(held, node, -1, container, ObjectStore.PackLink, parent))
        {
            Records.Item(item)[CombatRecords.ItemSlot] = (byte)(cell + 1);
            State.HeldNode = NoNode;
        }
    }

    /// <summary>Picks up the item of a cell, absorbing currency.</summary>
    // orig: sub_66244 exe 0x5BF84 (mechanical asm): the cell's item moves to the held owner (parent 0, link -1) and its node is selected; an item
    // with an absolute external id of 1384..1389 or 1399 is money: the low 16 bits of its value (times its quantity when the template has flag
    // +15&2), sign-extended, are added to the party's currency, the object is freed, the cursor empties and "YOU GET %u$" prints
    public void Pickup(int cell)
    {
        var contents = World.Contents;
        var container = contents.Gather(State.SixCellOwner, State.SixCellGraph);
        var held = contents.Gather(State.HeldOwner, State.HeldGraph);
        if (!contents.Move(container, State.SixCellNodes[cell], -1, held, NegativeLink))
        {
            return;
        }
        held = contents.Gather(State.HeldOwner, State.HeldGraph);
        State.HeldNode = (short)FirstItemNode(held);
        var item = held[State.HeldNode].Index;
        if (AddCurrency(Records.Item(item)) is not { } amount)
        {
            return;
        }
        World.Contents.Graphs.Free(State.HeldOwner);
        State.HeldNode = NoNode;
        Presentation.Message($"YOU GET {(ushort)amount}$");
    }

    /// <summary>
    /// When the item record is a coin (or the loose coin item), adds its worth to the party's currency: its value, times its count when its template counts
    /// items. Returns the amount, or null for any other item.
    /// </summary>
    // orig: the money test and sum the container pick-up (Pickup) and the ground pick-up (ItemTrade.PickUp) both make; see their citations
    internal short? AddCurrency(Span<byte> record)
    {
        var id = CombatRecords.Word(record, CombatRecords.ItemId);
        var external = id < 0 ? (short)-id : id;
        if (!(external is >= Currency.First and <= Currency.Last || external == Currency.Loose))
        {
            return null;
        }
        var template = (ushort)CombatRecords.Word(record, CombatRecords.ItemType);
        var value = CombatRecords.Word(record, ValueField);
        var amount = (Records.Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.Quantity) != 0 ? (short)(value * CombatRecords.Word(record, CombatRecords.ItemCount)) : value;
        State.Currency = unchecked(State.Currency + (uint)(int)amount);
        return amount;
    }
}
