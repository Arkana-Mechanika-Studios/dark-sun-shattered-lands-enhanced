using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The character inventory's operations on the item graphs: rebuild, pick up, place, exchange, validate, split, and the worn items'
/// effects (part "sinv").
/// </summary>
// orig: overlay 175; tests: Step6SinvTests, Step6SinvReplayTests
public sealed class CharacterInventory(GameWorld world)
{
    private const int WornCells = 18;
    private const int FirstCell = 4;
    private const int StoredEnd = 30;
    private const int IconField = CombatRecords.ItemIcon;
    private const int NoCell = -1;
    private const int ItemNode = 1;
    private const int FirstPackCell = 36;
    private const int FirstPouchCell = 42;
    private const int RegionCells = 6;
    private const int CellsEnd = 48;
    private const int PassiveEffectLimit = 0xC4;
    private const int ItemPosition = CombatRecords.ItemSlot;
    private const int LoadField = 6;
    private const int StrengthOffset = 34;

    // the hand cells and the limits of the placing checks
    private const int FirstHandCell = 7;
    private const int SecondHandCell = 14;
    private const int GuardedCell = 6;
    private const int FirstStoragePosition = 14;
    private const int StoragePositions = 12;
    private const int UnplacedPosition = 0xFF;
    private const int ItemLimit = 0x50;
    private const int HeavyWeight = 30;

    // the conditions that keep the hands' items where they are (the "grafted" refusal)
    private static readonly byte[] HandHoldingEffects = [0x31, 0x46, 0x47, 0x48];

    // the class byte of a template: bits 0x10 and 0x20 mark an item too big to carry; byte 9 is the slot class
    private const int TooBigBits = 0x30;
    private const int TemplateSlotClass = 9;

    // the refusal texts, by their data-segment offset
    private const int TextInactive = 0x181E;
    private const int TextTooBig = 0x18C4;
    private const int TextThrikreen = 0x18D5;
    private const int TextCannotUse = 0x18E9;
    private const int TextNullObject = 0x18FE;
    private const int TextGrafted = 0x190D;
    private const int TextDeaf = 0x191D;
    private const int TextBanana = 0x192E;
    private const int TextNotReadied = 0x194A;
    private const int TextIllegal = 0x1966;
    private const int TextNoBagInBag = 0x1978;
    private const int TextNoBoxInBox = 0x1994;
    private const int TextTooHeavy = 0x19B0;
    private const int TextTooMany = 0x19CA;
    private const int TextTwoHanded = 0x19E2;
    private const int TextTwoHeavy = 0x19FB;
    private const int TextTwoHands = 0x1A18;
    private const int TextTwoShields = 0x1A2C;

    /// <summary>The world whose items move.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The screens' state cells.</summary>
    public InventoryState State => _state ??= new InventoryState(World.Objects.Party, World.Registers);

    private InventoryState? _state;

    /// <summary>What the operations show (null defaults draw nothing).</summary>
    public IInventoryPresentation Presentation { get; set; } = NullInventoryPresentation.Instance;

    /// <summary>The executable's tables (set by <see cref="GameWorld.LoadExecutableTables"/>).</summary>
    public InventoryTables? Tables { get; set; }

    private InventoryTables T => Tables ?? throw new ScriptUnsupportedException("The inventory tables are not loaded (LoadExecutableTables).");

    private CombatRecords Records => World.CombatRecords;

    // ---- graph buffers

    private static int NodeKind(byte[] graph, int node) => ObjectGraphs.Node(graph, node).Kind;

    private static int NodeIndex(byte[] graph, int node) => ObjectGraphs.Node(graph, node).Index;

    private static int NodeParent(byte[] graph, int node) => ObjectGraphs.Node(graph, node).Parent;

    private static int NodeProperty(byte[] graph, int node) => ObjectGraphs.Node(graph, node).Property;

    /// <summary>The list of an already collected graph buffer (the first row's parent byte holds the count).</summary>
    private static ContentList ListOf(byte[] graph) => new(graph, NodeParent(graph, 0), (ushort)NodeProperty(graph, 0));

    private static int FirstItemNode(byte[] graph, int count)
    {
        var node = 0;
        while (node < count && NodeKind(graph, node) != ItemNode)
        {
            node++;
        }
        return node;
    }

    private byte[] ActorGraph => State.CharacterGraphs[State.SelectedActor];

    private ContentList Gather(int owner, byte[] graph) => World.Contents.Gather(owner, graph);

    // ---- item and template cells

    private int ItemPosByte(int item) => (sbyte)Records.Item(item)[ItemPosition];

    private int TemplateOf(int item) => CombatRecords.Word(Records.Item(item), CombatRecords.ItemType);

    private ReadOnlySpan<byte> Template(int template) => Records.Template(template);

    private int TemplateWord(int template, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Template(template)[offset..]);

    private int Weight(int template) => BinaryPrimitives.ReadInt16LittleEndian(Template(template)[CombatRecords.TypeWeight..]);

    // ---- rebuild and its leaves

    /// <summary>Rebuilds an actor's inventory graph and cell map (repairs invalid position bytes).</summary>
    // orig: sub_769CB exe 0x6D80B
    // C: the graph buffer is the selected actor's, the collected owner is the argument; cells 0..3 and 30..35 of the map are never
    // written here (an item whose position byte is -1 reads as cell 3 and is stored there)
    public void Rebuild(short actor)
    {
        var map = State.CellMap;
        Array.Fill(map, (short)NoCell, FirstCell, StoredEnd - FirstCell);
        Array.Fill(map, (short)NoCell, FirstPackCell, RegionCells);
        Array.Fill(map, (short)NoCell, FirstPouchCell, RegionCells);
        var graph = ActorGraph;
        var count = Gather(actor, graph).Count;
        for (var node = 0; node < count; node++)
        {
            if (NodeKind(graph, node) != ItemNode)
            {
                continue;
            }
            var item = NodeIndex(graph, node);
            var cell = ItemPosByte(item) + 4;
            if (cell > 0 && cell < StoredEnd)
            {
                if (ContainerOf(graph, node) != 0)
                {
                    Records.Item(item)[ItemPosition] = UnplacedPosition;
                }
                else
                {
                    map[cell] = (short)node;
                }
                if ((State.PackOpen && cell == State.PackCell) || (State.PouchOpen && cell == State.PouchCell))
                {
                    PlaceContents(node, count);
                }
                continue;
            }
            if (cell < FirstPouchCell || cell >= CellsEnd)
            {
                continue;
            }
            if (State.PackOpen && State.ContainerParent != 0 && cell == State.PackCell)
            {
                map[cell] = (short)node;
                var container = ContainerOf(graph, node);
                if (map[State.ContainerParent] == container)
                {
                    PlaceContents(container, count);
                    PlaceContents(node, count);
                }
            }
            if (!State.PackOpen && !State.PouchOpen)
            {
                Records.Item(item)[ItemPosition] = UnplacedPosition;
            }
        }
    }

    /// <summary>The node of the container that holds a node, skipping the chain of next-item links (0 for the character's own slots).</summary>
    // orig: sub_688DC exe 0x5E97C (overlay 161): the parent of the first node, from this one up, that is not a chained one
    private int ContainerOf(byte[] graph, int node)
    {
        while (node > 0 && (uint)NodeProperty(graph, node) < ObjectLayout.FieldCount && World.Objects.Layout.Type(NodeProperty(graph, node)) == ObjectStore.NextItemType)
        {
            node = NodeParent(graph, node);
        }
        return NodeParent(graph, node);
    }

    /// <summary>Puts the items a container holds into the cells of the open region, giving those with no cell the first free one.</summary>
    // orig: sub_767AE exe 0x6D5EE (the region is cells 36..41 when a pack is open, else 42..47)
    private void PlaceContents(int container, int count)
    {
        var graph = ActorGraph;
        var map = State.CellMap;
        var low = State.PackOpen ? FirstPackCell : FirstPouchCell;
        for (var node = 0; node < count; node++)
        {
            if (NodeKind(graph, node) != ItemNode || ContainerOf(graph, node) != container)
            {
                continue;
            }
            var cell = ItemPosByte(NodeIndex(graph, node)) + 4;
            if (low <= cell && cell < low + RegionCells)
            {
                map[cell] = (short)node;
            }
        }
        for (var node = 0; node < count; node++)
        {
            if (NodeKind(graph, node) != ItemNode)
            {
                continue;
            }
            var holder = ContainerOf(graph, node);
            var item = NodeIndex(graph, node);
            if (holder == container)
            {
                var cell = ItemPosByte(item) + 4;
                if (low <= cell && cell < low + RegionCells)
                {
                    continue;
                }
                for (cell = low; cell < low + RegionCells; cell++)
                {
                    if (map[cell] == NoCell)
                    {
                        Records.Item(item)[ItemPosition] = (byte)(cell - 4);
                        map[cell] = (short)node;
                        break;
                    }
                }
            }
            else if (holder != 0)
            {
                Records.Item(item)[ItemPosition] = UnplacedPosition;
            }
        }
    }

    /// <summary>Selects a party actor: its portraits are drawn, no container is open, and its cells are rebuilt and drawn.</summary>
    // orig: sub_76642 exe 0x6D482 (selected actor 3931:025B; the character and combat rows DS:119C / 11A0 are the actor's own), with
    // sub_7669A, sub_766EF, sub_668EF (closes the open container: DS:5416 = 0) and sub_76775
    public void SelectActor(short actor)
    {
        State.SelectedActor = actor;
        Presentation.DrawPortraits(actor);
        State.PackOpen = false;
        RefreshCells(actor);
    }

    /// <summary>Rebuilds the actor and draws every worn and stored cell.</summary>
    // orig: sub_76775 exe 0x6D5B5
    public void RefreshCells(short actor)
    {
        Rebuild(actor);
        for (var cell = FirstCell; cell < StoredEnd; cell++)
        {
            DrawCell(cell);
            if (State.CellMap[cell] != NoCell)
            {
                DrawCellItem(cell);
            }
        }
    }

    /// <summary>Draws the item of an occupied cell; an item whose icon word is still 0 first gets its object definition's icon.</summary>
    // orig: sub_7702F exe 0x6DE6F: sub_7869C(cell) first (the cell's rectangle, the presentation's); a cell below 4 ends; the cells 4..29 and 36..47 name their item through the cell
    // map DS:540C and the selected actor's graph, the cells 30..35 through the six-cell words DS:93CC and the graph DS:542E; an empty cell (-1) ends; item +12 == 0 -> item +12 =
    // sub_7B837(item); then the icon is drawn (the presentation's)
    // C: the six-cell branch is the secondary owner's (SecondaryOwnerCells), the cells 36..47 take the same path as the worn and stored ones
    public void DrawCellItem(int cell)
    {
        _ = CellIcon(cell);
        Presentation.DrawCellItem(cell);
    }

    /// <summary>
    /// The icon word of the item a cell holds, set from the item's object definition when it is still 0 (the part of sub_7702F before the drawing).
    /// </summary>
    /// <param name="cell">the cell (4..47)</param>
    /// <returns>the icon word, or 0 for a cell with no item or outside the cells</returns>
    // orig: sub_7702F exe 0x6DE6F (its three branches: the cells 4..29, the six-cell words DS:93CC + 2 * cell for 30..35, the cells 36 and above)
    public int CellIcon(int cell)
    {
        if (cell is < FirstCell or >= CellsEnd)
        {
            return 0;
        }
        int item;
        if (cell is >= StoredEnd and < FirstPackCell)
        {
            var cells = World.SecondaryCells;
            var node = cells.CellNodes[cell - StoredEnd];
            if (node == DarkSun.Core.World.PartyScreens.SecondaryOwnerCells.Empty)
            {
                return 0;
            }
            item = NodeIndex(cells.Graph, node);
        }
        else
        {
            if (State.CellMap[cell] == NoCell)
            {
                return 0;
            }
            item = NodeIndex(ActorGraph, State.CellMap[cell]);
        }
        var record = World.CombatRecords.Item(item);
        if (CombatRecords.Word(record, IconField) == 0)
        {
            CombatRecords.SetWord(record, IconField, (short)World.Containers.ItemIcon(item));
        }
        return (ushort)CombatRecords.Word(record, IconField);
    }

    /// <summary>Draws the items of the secondary owner's six cells: an item whose icon word is still 0 first gets its object definition's icon.</summary>
    // orig: sub_7702F exe 0x6DE6F for the cells 30..35 (the six-cell branch, DS:9408): the item of the cell's graph node gets +12 = sub_7B837(item) the same way as a worn or stored one
    // (the original's first trade case: the Renegade's items show icons once the inventory opens beside it)
    public void DrawSecondaryItems()
    {
        var cells = World.SecondaryCells;
        for (var cell = 0; cell < DarkSun.Core.World.PartyScreens.SecondaryOwnerCells.Cells; cell++)
        {
            var node = cells.CellNodes[cell];
            if (node == DarkSun.Core.World.PartyScreens.SecondaryOwnerCells.Empty)
            {
                continue;
            }
            var item = NodeIndex(cells.Graph, node);
            var record = World.CombatRecords.Item(item);
            if (CombatRecords.Word(record, IconField) == 0)
            {
                CombatRecords.SetWord(record, IconField, (short)World.Containers.ItemIcon(item));
            }
        }
    }

    /// <summary>Draws a cell's frame: the empty-slot picture for an empty worn cell.</summary>
    // orig: sub_76DEB exe 0x6DC2B
    public void DrawCell(int cell)
    {
        if (cell >= FirstCell)
        {
            Presentation.DrawCellFrame(cell, cell < WornCells && State.CellMap[cell] == NoCell ? cell + 5 : 0);
        }
    }

    /// <summary>Draws a cell's selection frame (bitmap 4).</summary>
    // orig: sub_76E53 exe 0x6DC93
    public void DrawSelectedFrame(int cell)
    {
        if (cell >= FirstCell)
        {
            Presentation.DrawCellFrame(cell, 4);
        }
    }

    /// <summary>Draws a cell's secondary frame (bitmap 5).</summary>
    // orig: sub_76E9E exe 0x6DCDE
    public void DrawSecondaryFrame(int cell)
    {
        if (cell >= FirstCell)
        {
            Presentation.DrawCellFrame(cell, 5);
        }
    }

    // orig: sub_772D1 exe 0x6E111
    private void Message(int offset) => Presentation.Message(T.Text(offset));

    /// <summary>Whether the item of a cell can be taken out: not with a condition that holds the hands (49, 70, 71, 72) in cells 6, 7, 14.</summary>
    /// <returns>1 when it can, else 0 (with the message of the data segment when asked)</returns>
    // orig: sub_7860B exe 0x6F44B (cell, message flag)
    public int CanRemove(int cell, int message)
    {
        var actor = State.SelectedActor;
        var held = HandHoldingEffects.Any(effect => World.Rules.HasEffect(actor, effect));
        if (!held || cell is not (FirstHandCell or SecondHandCell or GuardedCell))
        {
            return 1;
        }
        if (message != 0)
        {
            Message(TextGrafted);
        }
        return 0;
    }

    // ---- pick up, place, exchange

    /// <summary>Picks up the item of a cell (for a worn cell, removes its effects).</summary>
    // orig: sub_77C9A exe 0x6EADA
    public void Pickup(int cell)
    {
        var actor = State.SelectedActor;
        Rebuild(actor);
        Gather(State.HeldOwner, State.HeldGraph);
        var node = State.CellMap[cell];
        if (node < 0)
        {
            return;
        }
        if (!World.Contents.Move(ListOf(ActorGraph), node, -1, ListOf(State.HeldGraph), -1))
        {
            return;
        }
        var count = Gather(State.HeldOwner, State.HeldGraph).Count;
        State.HeldNode = (short)FirstItemNode(State.HeldGraph, count);
        if (cell < WornCells)
        {
            RemoveWorn(actor, NodeIndex(State.HeldGraph, State.HeldNode));
        }
    }

    /// <summary>Places the held item in a cell (for a worn cell, applies its effects). Returns the original's AX.</summary>
    // orig: sub_77D5B exe 0x6EB9B
    // C: AX is the mover's result for a storage cell, the worn item's effect call's for a worn one, 0 when the mover refused
    public int Place(int cell)
    {
        var actor = State.SelectedActor;
        var parent = 0;
        Rebuild(actor);
        int link;
        if (cell < WornCells)
        {
            link = ObjectStore.ReadyLink;
            if (T.SlotClass(cell) is 5 or 12)
            {
                var template = TemplateOf(NodeIndex(State.HeldGraph, State.HeldNode));
                link = (TemplateWord(template, 0) & 4) == 0 ? ObjectStore.WeaponLink : ObjectStore.ReadyLink;
            }
        }
        else
        {
            link = ObjectStore.PackLink;
        }
        if (cell >= FirstPackCell && (State.PackOpen || State.PouchOpen))
        {
            parent = State.CellMap[State.PackOpen ? State.PackCell : State.PouchCell];
        }
        var count = Gather(State.HeldOwner, State.HeldGraph).Count;
        var node = FirstItemNode(State.HeldGraph, count);
        if (!World.Contents.Move(ListOf(State.HeldGraph), node, cell - 4, ListOf(ActorGraph), link, parent))
        {
            return 0;
        }
        var result = 1;
        if (cell < WornCells)
        {
            Rebuild(actor);
            result = ApplyWornReturningAx(actor, NodeIndex(ActorGraph, State.CellMap[cell]));
        }
        State.HeldNode = -1;
        return result;
    }

    /// <summary>Exchanges the held item with a cell's.</summary>
    // orig: sub_77EBC exe 0x6ECFC
    // C: a temporary catalog object holds the cell's item meanwhile (sub_2A137 takes a handle, sub_2A0A5 gives it back); each move is
    // made in sequence with no rollback; the original returns the release's incidental AX (here 0), or 9999 when it had no handle
    public int Exchange(int cell)
    {
        var temporary = World.Resolver.FreeLists.Pop(CatalogList.Actors);
        if (temporary == ObjectStore.NoObject)
        {
            return temporary;
        }
        var actor = State.SelectedActor;
        Rebuild(actor);
        if (cell < WornCells)
        {
            RemoveWorn(actor, NodeIndex(ActorGraph, State.CellMap[cell]));
        }
        var scratch = new byte[InventoryState.GraphBytes];
        Gather(temporary, scratch);
        World.Contents.Move(ListOf(ActorGraph), State.CellMap[cell], -1, ListOf(scratch), -1);
        Place(cell);
        Gather(State.HeldOwner, State.HeldGraph);
        var count = Gather(temporary, scratch).Count;
        var node = FirstItemNode(scratch, count);
        World.Contents.Move(ListOf(scratch), node, -1, ListOf(State.HeldGraph), -1);
        count = Gather(State.HeldOwner, State.HeldGraph).Count;
        State.HeldNode = (short)FirstItemNode(State.HeldGraph, count);
        DrawCell(cell);
        World.Resolver.Release(temporary);
        return 0;
    }

    // ---- validation

    /// <summary>The basic equipment filter (item pool index, message flag, character); may return a class mask.</summary>
    // orig: sub_7801C exe 0x6EE5C (the third argument is the far pointer to the character record: here the character row's index)
    public int BasicFilter(int item, int message, int character)
    {
        var template = TemplateOf(item);
        var material = Template(template)[CombatRecords.TypeClass];
        if ((material & TooBigBits) != 0)
        {
            return Refuse(message, TextTooBig);
        }
        var row = Records.Character(character);
        if (row[CombatRecords.Race] == (byte)Race.ThriKreen)
        {
            var slot = Template(template)[TemplateSlotClass];
            if (slot != 0 && slot is not (0xB or 0xC or 5 or 7))
            {
                return Refuse(message, TextThrikreen);
            }
        }
        var mask = TemplateWord(template, 16) & BinaryPrimitives.ReadUInt16LittleEndian(row[CombatRecords.ClassFlags..]);
        if (message != 0 && mask == 0)
        {
            Message(TextCannotUse);
        }
        return mask;
    }

    /// <summary>The full placement validator; nonzero accepts.</summary>
    // orig: sub_78112 exe 0x6EF52 (item pool index, cell, message flag)
    public int Validate(int item, int cell, int message)
    {
        var actor = State.SelectedActor;
        var row = Records.Character(actor);
        if (BinaryPrimitives.ReadInt16LittleEndian(row[16..]) == 0)
        {
            return Refuse(message, TextInactive);
        }
        var template = TemplateOf(item);
        if ((ushort)template >= ObjectStore.NoObject)
        {
            return Refuse(message, TextNullObject);
        }
        var material = Template(template)[CombatRecords.TypeClass];
        if ((material & TooBigBits) != 0)
        {
            return Refuse(message, TextTooBig);
        }
        var slotClass = (sbyte)Template(template)[TemplateSlotClass];
        var equipment = TemplateWord(template, 0);
        var map = State.CellMap;
        int inSecond = ObjectStore.NoObject, inFirst = ObjectStore.NoObject;
        var occupied = false;
        if (State.CellMapPresent)
        {
            // the templates of the items in the two hands
            if (map[SecondHandCell] != -1)
            {
                inSecond = TemplateOf(NodeIndex(ActorGraph, map[SecondHandCell]));
            }
            if (map[FirstHandCell] != -1)
            {
                inFirst = TemplateOf(NodeIndex(ActorGraph, map[FirstHandCell]));
            }
            occupied = map[cell] != -1;
        }
        if (occupied && CanRemove(cell, 0) == 0)
        {
            return Refuse(message, TextGrafted);
        }
        if (cell < WornCells && T.SlotClass(cell) != slotClass)
        {
            if (cell == 0xB && Math.Abs(BinaryPrimitives.ReadInt16LittleEndian(Records.Item(item))) == 0x7932)
            {
                if (message != 0)
                {
                    Message(TextDeaf);
                    Message(TextBanana);
                }
                return 0;
            }
            return Refuse(message, slotClass == 0 ? TextNotReadied : TextIllegal);
        }
        if ((Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.Container) != 0)
        {
            if (cell >= FirstPackCell && cell < FirstPouchCell)
            {
                return Refuse(message, TextNoBagInBag);
            }
            if (cell >= FirstPouchCell && cell < CellsEnd)
            {
                return Refuse(message, TextNoBoxInBox);
            }
        }
        // the load: the least of the load field over the actor's graph (the character's own word) less the character's load word
        var load = World.Objects.Search(new ObjectSearchQuery(actor, 0, 0, [LoadField], 0, 0, 0)) - BinaryPrimitives.ReadInt16LittleEndian(row[14..]);
        var strength = (sbyte)Records.CombatantOf(actor)[StrengthOffset];
        if (T.LoadLimit(strength, 1) < load)
        {
            return Refuse(message, TextTooHeavy);
        }
        var total = Gather(State.HeldOwner, State.HeldGraph).Count + Gather(actor, ActorGraph).Count;
        if (total >= ItemLimit)
        {
            return Refuse(message, TextTooMany);
        }
        if (cell >= WornCells)
        {
            return 1;
        }
        var other = cell == FirstHandCell ? inSecond : cell == SecondHandCell ? inFirst : ObjectStore.NoObject;
        if (other != ObjectStore.NoObject)
        {
            if ((Template(other)[CombatRecords.TypeFlags2] & ItemTemplateFlags.TwoHanded) != 0)
            {
                return Refuse(message, TextTwoHanded);
            }
            if ((TemplateWord(other, 0) & 1) > 0 && (equipment & 1) > 0 && Weight(template) > HeavyWeight && Weight(other) > HeavyWeight)
            {
                return Refuse(message, TextTwoHeavy);
            }
            if ((Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.TwoHanded) != 0)
            {
                return Refuse(message, TextTwoHands);
            }
        }
        if ((equipment & 4) != 0 && other != ObjectStore.NoObject && (TemplateWord(other, 0) & 4) != 0)
        {
            return Refuse(message, TextTwoShields);
        }
        return BasicFilter(item, message, actor);
    }

    private int Refuse(int message, int text)
    {
        if (message != 0)
        {
            Message(text);
        }
        return 0;
    }

    // ---- split

    /// <summary>The first free storage position (the twelve positions from 14) of an actor, -1 when all twelve are taken.</summary>
    // orig: sub_7C549 exe 0x73B99 (overlay 177; reached through the stub 4281:0061)
    public int FreeStoragePosition(int actor)
    {
        var graph = new byte[InventoryState.GraphBytes];
        var count = Gather(actor, graph).Count;
        var used = new bool[StoragePositions];
        for (var node = 0; node < count; node++)
        {
            if (NodeKind(graph, node) == ItemNode)
            {
                var position = ItemPosByte(NodeIndex(graph, node));
                if (position is >= FirstStoragePosition and < FirstStoragePosition + StoragePositions)
                {
                    used[position - FirstStoragePosition] = true;
                }
            }
        }
        for (var i = 0; i < StoragePositions; i++)
        {
            if (!used[i])
            {
                return i + FirstStoragePosition;
            }
        }
        return -1;
    }

    /// <summary>Splits the held stack.</summary>
    // orig: sub_78885 exe 0x6F6C5; returns the storage position (-1 when none was free or the made count differs)
    // C: the first held item is read at 3B6A:0044 (the held graph's first row), the selected node afterwards
    public int Split()
    {
        var actor = State.SelectedActor;
        var held = NodeIndex(State.HeldGraph, 0);
        int quantity = CombatRecords.Word(Records.Item(held), CombatRecords.ItemCount);
        var half = (quantity - (quantity < 0 ? -1 : 0)) >> 1;
        var position = FreeStoragePosition(actor);
        if (position == -1)
        {
            return -1;
        }
        Gather(State.HeldOwner, State.HeldGraph);
        Rebuild(actor);
        var id = Math.Abs((int)CombatRecords.Word(Records.Item(held), CombatRecords.ItemId));
        var made = World.CreateItems(actor, id, half, ObjectContents.AnyPackSlot, ActorGraph, new byte[InventoryState.GraphBytes]);
        if (made != half)
        {
            position = -1;
        }
        var count = Gather(State.HeldOwner, State.HeldGraph).Count;
        State.HeldNode = (short)FirstItemNode(State.HeldGraph, count);
        if (position != -1)
        {
            CombatRecords.SetWord(Records.Item(held), CombatRecords.ItemCount, quantity - half);
        }
        return position;
    }

    // ---- worn items

    /// <summary>Applies a worn item's effect (its passive power).</summary>
    // orig: sub_789B7 exe 0x6F7F7
    public void ApplyWorn(short actor, int item) => ApplyWornReturningAx(actor, item);

    /// <summary>Applies a worn item's effect and returns the original's incidental AX, which the callers of <see cref="Place"/> and <see cref="Exchange"/> pass on.</summary>
    // C: the returned AX is the cast's for the passive path and the item-row residue (item * 21 & 0xFF00) for an item with no power; the
    // other paths' incidental AX is 0 here (UNCERTAIN)
    private int ApplyWornReturningAx(short actor, int item)
    {
        var record = Records.Item(item);
        var descriptor = record[CombatRecords.ItemSpecial];
        if (descriptor == 0)
        {
            return (item * 21) & 0xFF00;
        }
        descriptor--;
        if (descriptor >= PassiveEffectLimit)
        {
            World.EffectServices.Recalculate(actor);
            World.Rules.ResetCharge(item);
            return 0;
        }
        var kind = new PowerDescriptor(World.PowerTable!.Record(descriptor)).RepeatInfo;
        var passive = (kind & 3) == 1 || ((sbyte)record[CombatRecords.ItemEnchant] < 0 && (kind & 3) == 0);
        if (!passive)
        {
            return 0;
        }
        World.Rules.ResetCharge(item);
        World.Powers.PassivePower = true;
        var result = World.Powers.Cast(new CastRequest(actor, actor, descriptor, 6, 0, 0, 0, 0, new RepeatCounter(), 1, 0));
        World.Powers.PassivePower = false;
        return result;
    }

    /// <summary>Removes a worn item's effect.</summary>
    // orig: sub_78A79 exe 0x6F8B9
    public void RemoveWorn(short actor, int item)
    {
        var descriptor = Records.Item(item)[CombatRecords.ItemSpecial];
        if (descriptor == 0)
        {
            return;
        }
        descriptor--;
        if (descriptor >= PassiveEffectLimit)
        {
            World.EffectServices.Recalculate(actor);
            return;
        }
        RemoveEffectsOfKind(descriptor, actor);
    }

    /// <summary>Removes every effect of an owner whose kind is the descriptor.</summary>
    // orig: sub_83EAC exe 0x7BABC (matched): from the owner's first record on, each record of the kind is removed by serial
    // (sub_7ED32) and the position is looked at again
    private void RemoveEffectsOfKind(byte kind, short owner)
    {
        var effects = World.Effects ?? throw new ScriptUnsupportedException("The effect list is not loaded.");
        var table = effects.Table;
        var at = table.LowerBound(owner);
        while (table.Owner(at) == owner && at < table.Count)
        {
            if (table.Kind(at) == kind && effects.RemoveSerial(owner, table.Serial(at)))
            {
                at--;
            }
            at++;
        }
    }
}
