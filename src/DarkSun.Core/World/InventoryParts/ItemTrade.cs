using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>Makes a visible object of a template (actor_create): template, handle (-1: any), x, y, z, placement class, build flags; the handle, or -1.</summary>
// orig: sub_2E48A, as ActorCreation.Create
public delegate int CreateObject(int template, int handle, int x, int y, int z, int placementClass, int flags);

/// <summary>Instantiates the records of an object from its RDFF resource: handle, resource, priority; 0 when it worked.</summary>
// orig: gpldisk_ictrl_check sub_71570, as RdffInstantiator.Instantiate
public delegate int InstantiateRecords(int handle, int resource, int priority);

/// <summary>The steps of <see cref="ItemTrade.ActAt"/> (each the original's call: gpldisk_ictrl_check, sub_7C0D5, gmap_test_flag40, sub_7C458, sub_13D0F, sub_7C940).</summary>
public sealed record ActAtSteps(Func<int, int> Instantiate, Action<int> PickUp, Func<int, int, int> TileBlocked, Action<int, int> Drop, Func<int, int, int, bool> UseWith,
    Action<int, int, int> Dispatch);

/// <summary>
/// The held item's hand-over (overlay 177): dropping it into the view, giving it to a party member, an actor taking an item from another it
/// greets, picking an item up from the map, the dispatch of a click with the item in hand, and the item template of an object handle.
/// </summary>
// orig: overlay 177 (ovl_177/sub_7c458_night_group.c, ovl_177/sub_7ca20.c matched; sub_7C0D5 and sub_7C940 named symbolic assembly): sub_7C458 exe 0x73AA8,
// sub_7C530 exe 0x73B80, sub_7C5F0 exe 0x73C40, sub_7C86D exe 0x73EBD, sub_7C0D5 exe 0x73725, sub_7C940 exe 0x73F90, sub_7CA20 exe 0x74070;
// tests: ItemTradeTests
public sealed class ItemTrade(GameWorld world)
{
    private const int Slots = 0x50;
    private const int NegativeLink = -1;
    private const int DropFlags = 8;
    private const int SceneFlags = 3;
    private const int ClassByte = CombatRecords.ItemPriorityByte;
    private const int IconField = CombatRecords.ItemIcon;
    private const int TooBigForCarrying = 0x10 | 0x20;
    private const uint RemoveFlags = 0x00010001;

    // the texts of the data segment
    private const int TextTooBig = 0x1D97;
    private const int TextNoRoom = 0x1DA8;
    private const int TextGetsItem = 0x1DC0;
    private const int TextYouFind = 0x1D8A;

    /// <summary>The world whose items change hands.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>Whether the character inventory was opened by <see cref="OpenInventory"/> (a trade) rather than by the party panel.</summary>
    // orig: word DS:4C27, set by sub_7C530 and cleared by sub_7929B (HudCallbacks.Strip)
    public bool InventoryFromTrade { get; set; }

    /// <summary>Instantiates the records of an object that has none (null: not attached).</summary>
    // orig: gpldisk_ictrl_check sub_71570, called by sub_7CA20, sub_7C0D5 and sub_7C940 for a handle with no catalog entry
    // DIVERGENCE: the instantiator is built inside ActorCreationServices.Attach and not reachable from the world; the host that attaches it sets this
    public InstantiateRecords? Instantiate { get; set; }

    /// <summary>Makes the object a dropped item becomes (default: the world's actor creation).</summary>
    // orig: sub_2E48A called by sub_7C458
    public CreateObject Create
    {
        get => _create ??= (template, handle, x, y, z, placementClass, flags) =>
            (World.Creation ?? throw new ScriptUnsupportedException("Actor creation is not attached to the world."))
                .Create(template, handle, x, y, z, placementClass, flags);
        set => _create = value;
    }

    private CreateObject? _create;

    private InventoryState State => World.Inventory.State;

    /// <summary>Whether an item is held (the held node is not -1): the cursor then carries it.</summary>
    // orig: sub_7BEE0 exe 0x73530 (matched; ovl_177/sub_7bee0_night_group.c): DS:17A0 != -1
    // orig: IRequestHost.CursorOverrideActive is this routine too: the world's request host (WorldRequestHost) answers from here
    public bool HasHeldItem => State.HeldNode != -1;

    private CombatRecords Records => World.CombatRecords;

    private IItemUsePresentation Presentation => World.ItemUse.Presentation;

    private InventoryTables Tables => World.Inventory.Tables ?? throw new ScriptUnsupportedException("The inventory tables are not loaded (LoadExecutableTables).");

    /// <summary>
    /// The item template an object handle stands for: an item's template word, 9999 for any other object. A handle with no catalog entry is
    /// instantiated first (its records are read).
    /// </summary>
    /// <returns>the template word (signed, as the original returns it)</returns>
    // orig: sub_7CA20 exe 0x74070 (matched; far 4281:0052)
    // C: the result of the instantiation is not looked at; the catalog entry is read again after it
    public int ResolveItemTemplate(int handle)
    {
        var template = ObjectStore.NoObject;
        if (World.Objects.Entry(handle).Kind == ObjectKind.None)
        {
            EnsureInstantiated(handle);
        }
        var (kind, index) = World.Objects.Entry(handle);
        if (kind == ObjectKind.Item)
        {
            template = CombatRecords.Word(Records.Item(index), CombatRecords.ItemType);
        }
        return template;
    }

    /// <summary>Reads the records of a map object that has none yet (its catalog kind is 0), from its actor's template; the instantiator's answer.</summary>
    // gpldisk_ictrl_check(handle, the actor record's template word, 'RDFF', the class of the actor's visible record): the original's callers
    // discard or test the result, so it is returned
    public int EnsureInstantiated(int handle)
    {
        var instantiate = Instantiate ?? throw new ScriptUnsupportedException("The RDFF instantiator is not attached (ItemTrade.Instantiate).");
        return instantiate(handle, World.Actors.Template(handle), VisibleClass(handle));
    }

    // the low three bits of the flags byte of the actor's visible record (DS:6690 + 8 * DS:6695[handle] + 5)
    // DIVERGENCE: an index outside the visible list reads whatever lies in the original's far block; here it reads class 0
    private int VisibleClass(int handle)
    {
        var at = World.Actors.VisibleIndex(handle) * VisibleObjects.RecordSize + 5;
        var records = World.Resolver.Visible.Records;
        return (uint)at < (uint)records.Length ? records[at] & 7 : 0;
    }

    /// <summary>
    /// Drops the held item into the view at a point: a new item object of its template is made there and the held record moves under it.
    /// </summary>
    /// <param name="x">the pixel x of the sprite's origin</param>
    /// <param name="y">the pixel y</param>
    /// <param name="inScene">whether the scene is running (the creation flags then include 3)</param>
    // orig: sub_7C458 exe 0x73AA8: sub_2BACD(DS:179E, 3B6A:0040), the first node of kind 1, sub_2E48A(-item id, -1, x, y, 0, item +16, flags 8 | 3 in a
    // scene), sub_2BACD of the new object, sub_2C18C(held list, node, -1, new list, 0xFFFF0000) and DS:17A0 = -1 when it moved
    // C: with no item in the held list the node is the count and the item index is read from the stale word after the list (0 when beyond the 80 nodes)
    public void DropHeld(int x, int y, bool inScene)
    {
        var held = World.Contents.Gather(State.HeldOwner, State.HeldGraph);
        var node = FirstItemNode(held);
        var item = node < ObjectGraphs.Entries ? held[node].Index : 0;
        var flags = DropFlags | (inScene ? SceneFlags : 0);
        var record = Records.Item(item);
        var created = Create((short)-CombatRecords.Word(record, CombatRecords.ItemId), -1, x, y, 0, record[ClassByte], flags);
        if ((short)created == -1)
        {
            return;
        }
        var target = World.Contents.Gather(created);
        if (World.Contents.Move(held, node, -1, target, NegativeLink))
        {
            State.HeldNode = -1;
        }
    }

    /// <summary>Opens the character inventory of an owner with no secondary owner, marking that a trade opened it.</summary>
    // orig: sub_7C530 exe 0x73B80: DS:4C27 = 1, sub_7536B(owner, 9999)
    public void OpenInventory(int owner)
    {
        InventoryFromTrade = true;
        World.Screens.OpenInventory((short)owner, InventoryState.NoSecondary);
    }

    /// <summary>
    /// Gives the held item to a party member. An item too big to carry (template class bits 0x10 or 0x20) is dropped into the view; otherwise the member
    /// takes it into a free storage position, or when it cannot (no position, or 80 entries in both lists together) the first other member that can does,
    /// and a message names the receiver; if nobody can, the item is dropped and a message says so.
    /// </summary>
    /// <param name="member">the party member (0..3); anything else does nothing</param>
    // orig: sub_7C5F0 exe 0x73C40: the held list (sub_2BACD), its first node into DS:17A0, the item's template class byte (R20 +8, bits 0x10 and 0x20),
    // sub_7C458 at the member's position (DS:669D / 669F; the selected member 3781:0369 when DS:1168 is 0), sub_6C103(0x11771), the messages DS:15FDE5 /
    // 0E0D95 / f89491, sub_7C549 for the free position, sub_2C18C(held list, node, position, the receiver's list, 0x4F0000)
    // C: the evaluation of "free position, then 80 entries" runs for the member and then for each other active member; a character record whose +16 word
    // is 0 is skipped (R71 +16)
    public void GiveHeldToMember(int member)
    {
        if ((short)member >= PartyRoster.Size || (short)member < 0)
        {
            return;
        }
        var held = World.Contents.Gather(State.HeldOwner, State.HeldGraph);
        var heldCount = held.Count;
        var node = FirstItemNode(held);
        State.HeldNode = (short)node;
        var item = node < ObjectGraphs.Entries ? held[node].Index : 0;
        var template = (ushort)CombatRecords.Word(Records.Item(item), CombatRecords.ItemType);
        var receiver = member;
        if ((Records.Template(template)[CombatRecords.TypeClass] & TooBigForCarrying) != 0)
        {
            DropAt(receiver, false);
            Presentation.SetPrompt(GuiCursorResource.Default, 1);
            State.HeldNode = -1;
            Presentation.Message(Tables.Text(TextTooBig));
            return;
        }
        var position = Place(receiver, heldCount);
        if (position == -1)
        {
            for (var other = 0; other < PartyRoster.Size; other++)
            {
                if (CombatRecords.Word(Records.Character(other), 16) == 0)
                {
                    continue;
                }
                position = Place(other, heldCount);
                if (position != -1)
                {
                    receiver = other;
                    break;
                }
            }
        }
        if (position == -1)
        {
            DropAt(receiver, World.SceneMode == 1);
            Presentation.SetPrompt(GuiCursorResource.Default, 1);
            State.HeldNode = -1;
            Presentation.Message(Tables.Text(TextNoRoom));
            return;
        }
        if (!World.Contents.Move(held, State.HeldNode, position, World.Contents.Gather(receiver), ObjectStore.PackLink))
        {
            return;
        }
        Presentation.SetPrompt(GuiCursorResource.Default, 1);
        State.HeldNode = -1;
        if (member != receiver)
        {
            Presentation.Message(Tables.Text(TextGetsItem).Replace("%Fs", CombatantName(receiver), StringComparison.Ordinal));
        }
    }

    // the free storage position of a member, -1 when none is free or its list and the held list together reach 80 entries
    private int Place(int member, int heldCount)
    {
        var position = World.Inventory.FreeStoragePosition(member);
        return heldCount + World.Contents.Gather(member).Count >= Slots ? -1 : position;
    }

    /// <summary>The inventory's DROP: the held item goes onto the ground at the member's place (out of the scene) and the cursor is the arrow again.</summary>
    /// <param name="member">the inventory's member (3931:025B), whose place is used when the followers are placed (DS:1168), else the selected member's</param>
    // orig: sub_758B1 exe 0x6C6F1, overlay offset 0xE38 (DROP 0x33F4): sub_7C458(x DS:669D, y DS:669F of the member, 0), sub_6C103(0x11771)
    public void DropFromInventory(int member)
    {
        DropAt(member, false);
        Presentation.SetPrompt(GuiCursorResource.Default, 1);
    }

    // sub_7C458 at the pixel position of a party member's actor (the selected member's when DS:1168 is 0)
    private void DropAt(int member, bool inScene)
    {
        var at = World.Actors.CachedPosition(World.PlaceFollowers ? member : World.Registers.SelectedActor);
        DropHeld((short)at.X, (short)at.Y, inScene);
    }

    private string CombatantName(int member)
    {
        var record = Records.Combatant(member);
        var name = record.Slice(CombatRecords.NameOffset, CombatRecords.NameLength);
        var end = name.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? name : name[..end]);
    }

    /// <summary>An actor next to the target it greets takes the first item of the target's list into a free storage position of its own.</summary>
    // orig: sub_7C86D exe 0x73EBD: sub_7C549(actor), sub_2BACD of both, the first node of kind 1 of the target's list, sub_2C18C(target list, node,
    // position, actor list, 0x4F0000); called by the order update for orders of kind 10
    // C: with no item in the target's list the node is the count and the mover is handed that stale entry
    public void Greeted(int actor, int target)
    {
        var position = World.Inventory.FreeStoragePosition(actor);
        if (position == -1)
        {
            return;
        }
        var mine = World.Contents.Gather(actor);
        var theirs = World.Contents.Gather(target);
        World.Contents.Move(theirs, FirstItemNode(theirs), position, mine, ObjectStore.PackLink);
    }

    /// <summary>
    /// Picks an item object up from the map into the held owner: the item moves into the held list, its actor leaves the view, the held node and the
    /// item's icon are set, and money is absorbed into the party's currency with a message.
    /// </summary>
    /// <param name="handle">the actor handle of the item on the map</param>
    // orig: sub_7C0D5 exe 0x73725: the instantiation for a handle with no entry, sub_2BACD of the held owner and of the item's object, sub_2C18C(its list,
    // first item, -1, held list, 0xFFFF0000), the actor record's bitmap word (DS:66AC) kept, sub_2E839(visible index, 1, 0x00010001), the icon word (+12)
    // written, the money items 0x568..0x56D and 0x577 (value, times the quantity with template flag +15 & 2) added to 3781:0357, sub_2D532 with
    // DS:1D8A, sub_2BD34 (frees the held object), DS:17A0 = -1 and the message sub_5FCAE
    // C: the product of value and quantity is a 16-bit multiply; its low word is sign-extended into the currency
    public void PickUp(int handle)
    {
        var contents = World.Contents;
        if (World.Objects.Entry(handle).Kind == ObjectKind.None)
        {
            EnsureInstantiated(handle);
        }
        var held = contents.Gather(State.HeldOwner, State.HeldGraph);
        var ground = contents.Gather(handle);
        if (!contents.Move(ground, FirstItemNode(ground), -1, held, NegativeLink))
        {
            return;
        }
        var icon = (short)World.Actors.BitmapId(handle);
        World.Removal.Remove(World.Actors.VisibleIndex(handle), 1, RemoveFlags);
        held = contents.Gather(State.HeldOwner, State.HeldGraph);
        var node = 0;
        while (node < held.Count)
        {
            if (held[node].Kind == ObjectKind.Item)
            {
                CombatRecords.SetWord(Records.Item(held[node].Index), IconField, icon);
                break;
            }
            node++;
        }
        State.HeldNode = (short)node;
        var record = Records.Item(node < ObjectGraphs.Entries ? held[node].Index : 0);
        if (World.Containers.AddCurrency(record) is not { } amount)
        {
            return;
        }
        var text = Tables.Text(TextYouFind).Replace("%u", ((ushort)amount).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        contents.Graphs.Free(State.HeldOwner);
        State.HeldNode = -1;
        Presentation.Message(text);
    }

    /// <summary>
    /// What a click on an object handle does with an item in hand: a handle with no records is instantiated first (and nothing more happens if that
    /// fails); an item object is swapped for the held one; a party member receives the held item; anything else gets it dropped at the point.
    /// </summary>
    /// <param name="x">the pixel x of the click</param>
    /// <param name="y">the pixel y of the click</param>
    /// <param name="handle">the object handle that was clicked</param>
    // orig: sub_7C940 exe 0x73F90: the kind byte 3972:0C36 + 3 * handle; 0 runs gpldisk_ictrl_check (DS:66AE template word, 'RDFF', the visible record's
    // class) and a nonzero answer ends it; kind 1: sub_7C458(x, y, DS:0BC9 == 1), sub_7C0D5(handle), sub_13C77(DS:4979, DS:179E); kind 2 below 4:
    // sub_7C5F0(handle); any other kind: sub_7C458(x, y, DS:0BC9 == 1)
    // C: the kind is read again after the instantiation
    public void Dispatch(int x, int y, int handle)
    {
        if (World.Objects.Entry(handle).Kind == ObjectKind.None && EnsureInstantiated(handle) != 0)
        {
            return;
        }
        switch (World.Objects.Entry(handle).Kind)
        {
            case ObjectKind.Item:
                DropHeld(x, y, World.SceneMode == 1);
                PickUp(handle);
                World.ItemUse.Services.PutDownHeld(World.CombatInput.ActiveActor, State.HeldOwner);
                break;
            case ObjectKind.Combatant:
                if ((short)handle < PartyRoster.Size && (short)handle >= 0)
                {
                    GiveHeldToMember(handle);
                }
                break;
            default:
                DropHeld(x, y, World.SceneMode == 1);
                break;
        }
    }

    /// <summary>
    /// A click of input mode 3 on the view: with an item in hand, its use-with script on the object under the click, else the trade of the held item
    /// with that object (an item or a creature), else the item is dropped on the ground when the tile is open; with nothing in hand, the item under the
    /// click is picked up. Returns whether an item is still in hand.
    /// </summary>
    /// <param name="handle">the object under the click (ObjectAtPoint), or -1 for none</param>
    /// <param name="x">the click's pixel x in the region (the view's origin added)</param>
    /// <param name="y">the click's pixel y</param>
    // orig: sub_7BF4B (matched; ovl_177/sub_7bee0_night_group.c; the source map's row for its offset is ObjectCatalogue's, the RDFF reader): an object of no catalog kind is instantiated (gpldisk_ictrl_check, result
    // discarded); with DS:17A0 != -1 (sub_7BEE0): no object: unless the tile's flag 0x40 (gmap_test_flag40(x / 16, y / 16)) sub_7C458(x, y, 1); an object:
    // sub_13D0F(3781:0369, DS:179E, object) nonzero ends it; an item of a template below 9999 without template class bit 0x20, or a combatant, goes to
    // sub_7C940(x, y, object); with no item held, sub_7C0D5(object); the answer is sub_7BEE0
    public bool ActAt(int handle, int x, int y)
    {
        // orig: sub_7BF4B exe 0x7359B
        var steps = Steps;
        if (handle != -1 && World.Objects.Entry(handle).Kind == ObjectKind.None)
        {
            steps.Instantiate(handle);
        }
        if (!HasHeldItem)
        {
            if (handle != -1)
            {
                steps.PickUp(handle);
            }
            return HasHeldItem;
        }
        if (handle == -1)
        {
            if (steps.TileBlocked(x / RegionGrid.TileSize, y / RegionGrid.TileSize) == 0)
            {
                steps.Drop(x, y);
            }
            return HasHeldItem;
        }
        if (steps.UseWith(World.Registers.SelectedActor, State.HeldOwner, handle))
        {
            return HasHeldItem;
        }
        var (kind, index) = World.Objects.Entry(handle);
        if (kind == ObjectKind.Combatant || kind == ObjectKind.Item && CarriedTemplate(index))
        {
            steps.Dispatch(x, y, handle);
        }
        return HasHeldItem;
    }

    /// <summary>
    /// The steps <see cref="ActAt"/> takes: the instantiation of an object of no catalog kind, the pick-up, the tile's flag 0x40, the drop, the use-with script and the
    /// trade. By default they are this class's own and the world's; a differential check replaces them with doubles that record the calls.
    /// </summary>
    public ActAtSteps Steps
    {
        get => _steps ??= new ActAtSteps(handle => EnsureInstantiated(handle), PickUp, (x, y) => RegionGrid.GetFlag40(World.Map, x, y), (x, y) => DropHeld(x, y, true),
            (actor, owner, target) => World.ItemUse.Services.UseWith(actor, owner, target), Dispatch);
        set => _steps = value;
    }

    private ActAtSteps? _steps;

    // an item record with a template (word +10 below 9999, as the record index 9999 is not an item) whose class byte has no bit 0x20
    private bool CarriedTemplate(int index)
    {
        if ((ushort)index == ObjectStore.NoObject)
        {
            return false;
        }
        var template = (ushort)CombatRecords.Word(Records.Item(index), CombatRecords.ItemType);
        return template < ObjectStore.NoObject && (Records.Template(template)[CombatRecords.TypeClass] & NotCarried) == 0;
    }

    private const int NotCarried = 0x20;

    // the first node of kind 1 (an item), or the count when the list holds none
    private static int FirstItemNode(ContentList list)
    {
        var node = 0;
        while (node < list.Count && list[node].Kind != ObjectKind.Item)
        {
            node++;
        }
        return node;
    }
}
