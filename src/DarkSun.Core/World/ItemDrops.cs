using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// Dropping items: the items the creatures a selector names carry are put on the ground, where the creature stands (a party member's
/// at the selected party actor's feet), a stack whole or in part, until the wanted count is on the ground.
/// </summary>
// orig: sub_73AB0 exe 0x6A720 (named symbolic assembly, overlay 173; the script opcode DropItems's far routine 4251:0066) and its helper
// sub_73C24 exe 0x6A894 (the stack split, 4251:00CA); tests: ItemDropTests
public sealed class ItemDrops(GameWorld world)
{
    private const int AnyItem = ScriptSelector.Any;
    private const int FirstEntry = 1;
    private const int AnyFreeSlot = -1;
    private const int NegativeLink = -1;
    private const int OnTheGround = 0x0F;

    private ObjectStore Objects => world.Objects;

    /// <summary>
    /// Drops up to a count of the items with an id (0x7FFF: any) that each creature a selector names carries. The pack and the hands
    /// are walked from the second entry of the creature's contents; a stack is dropped whole when the count covers it, else in part.
    /// The walk starts again from the top after each drop that did not meet the count. 1 when the count was met (or was 0x7FFF), else 0.
    /// </summary>
    // orig: sub_73AB0 exe 0x6A720: the selector walk is selector_next (exe 0x1FDC2) until the cursor reaches 320; an object that is not a
    // creature ends nothing but is skipped; the item is the entry's record read through the scratch catalog handle DS:5378 (here the
    // record is read directly, as Give reads it), its id the field 72 and its quantity the field 82 (a quantity below 1 counts as 1)
    // C: all values are words; the count taken is the quantity, or what is left of the count when the quantity would pass it; the position
    // is the cached position of the creature, or of the selected party actor (name slot 0x25) for a party member
    // C: the count of items dropped is the sum of the counts taken, even for a stack that was split
    public int Run(int count, int item, int selector)
    {
        (count, item, selector) = ((short)count, (short)item, (short)selector);
        var dropped = 0;
        var cursor = 0;
        var graph = new byte[ObjectGraphs.BufferSize];
        do
        {
            var creature = Objects.Next(ref cursor, selector);
            if (creature == ObjectStore.NoObject || Objects.Entry(creature).Kind != ObjectKind.Combatant)
            {
                continue;
            }
            var done = false;
            var taken = 0;
            do
            {
                var carried = world.Contents.Gather(creature, graph);
                done = false;
                for (var entry = FirstEntry; entry < carried.Count && dropped < count && !done; entry++)
                {
                    if (carried[entry].Kind != ObjectKind.Item)
                    {
                        continue;
                    }
                    var record = carried[entry].Index;
                    if (item != AnyItem && (short)Objects.RecordValue(ObjectKind.Item, record, ObjectStore.ExternalIdField) != item)
                    {
                        continue;
                    }
                    var quantity = (short)Objects.RecordValue(ObjectKind.Item, record, ObjectStore.ItemQuantityField);
                    if (quantity <= 0)
                    {
                        quantity = 1;
                    }
                    taken = (short)(dropped + quantity) > count ? (short)(count - dropped) : quantity;
                    var stander = creature < PartyRoster.FirstNonPartyHandle ? world.Registers.SelectedActor : creature;
                    var (x, y) = world.Actors.CachedPosition(stander);
                    if (Place(carried, entry, taken, quantity, (short)x, (short)y) != 0)
                    {
                        dropped = (short)(dropped + taken);
                        done = true;
                    }
                }
            }
            while (done && taken < count);
        }
        while ((short)cursor < ActorTable.Capacity);
        return count <= dropped || count == AnyItem ? 1 : 0;
    }

    /// <summary>
    /// Puts a stack (an entry of a creature's contents) on the ground at a position as a visible item: a new item is made at the
    /// position for the stack's template; when the whole stack goes, the made item gives up its record and the creature's record is moved
    /// to it; otherwise the made item gets the count taken as its quantity and the stack keeps the rest. 1 when it worked; a failed move
    /// removes the made item again.
    /// </summary>
    /// <param name="carried">the contents of the creature</param>
    /// <param name="entry">the stack's entry</param>
    /// <param name="taken">how many go to the ground</param>
    /// <param name="quantity">how many the stack holds</param>
    // orig: sub_73C24 exe 0x6A894 (named symbolic assembly): sub_2E48A (exe 0x2388A, <see cref="ActorCreation.Create"/>) with the template
    // the negated item id, the handle -1, the position, height 0, the class the item record's byte +0x10 and the flags 0x0F; the move is
    // sub_2C18C (exe 0x2158C, <see cref="ObjectContents.Move"/>) with the slot -1, the made item's own contents and a negative link; the
    // release sub_2BD76 (<see cref="ObjectGraphs.Release(System.Span{byte}, int)"/>)
    // C: a created object that has no kind (or no handle: -1 fails at once, nothing to remove) is removed through its visible index; the
    // contents of the made item are collected, released from the top and collected again before the creature's record is moved
    private int Place(ContentList carried, int entry, int taken, int quantity, int x, int y)
    {
        var creation = world.Creation ?? throw new ScriptUnsupportedException("Drop needs the actor creation of a loaded game.");
        var records = world.CombatRecords;
        var stack = records.Item(carried[entry].Index);
        var template = (short)-CombatRecords.Word(stack, CombatRecords.ItemId);
        var made = (short)creation.Create(template, -1, x, y, 0, stack[CombatRecords.ItemPriorityByte], OnTheGround);
        if (made == -1 || Objects.Entry(made).Kind == ObjectKind.None)
        {
            if (made != -1)
            {
                world.Removal.Remove(world.Actors.VisibleIndex(made), ActorRemoval.WithEffects, 0);
            }
            return 0;
        }
        int placed;
        if (quantity <= taken)
        {
            var graph = new byte[ObjectGraphs.BufferSize];
            world.Contents.Gather(made, graph);
            world.Contents.Graphs.Release(graph, 0);
            var holder = world.Contents.Gather(made, graph);
            placed = world.Contents.Move(carried, entry, AnyFreeSlot, holder, NegativeLink) ? 1 : 0;
        }
        else
        {
            Objects.WriteField(made, ObjectStore.ItemQuantityField, taken);
            Objects.SetRecordValue(ObjectKind.Item, carried[entry].Index, ObjectStore.ItemQuantityField, quantity - taken);
            placed = 1;
        }
        if (placed == 0)
        {
            world.Removal.Remove(world.Actors.VisibleIndex(made), ActorRemoval.WithEffects, 0);
        }
        return placed;
    }
}
