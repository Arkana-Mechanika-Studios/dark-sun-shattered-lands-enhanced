using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>What making an item from a template needs of the object system, which is not ported.</summary>
public interface IItemFactory
{
    /// <summary>
    /// Instantiates the item the template (an RDFF object of SEGOBJEX) describes under a catalog handle: the handle then names an
    /// item record. Returns 0 when it worked, else the failure code.
    /// </summary>
    // orig: sub_52445(handle, template, 'RDFF', -1) (far 0560:0025), the instantiation behind Clone's probe as well
    int Instantiate(int handle, int template);
}

// Give and NextHeldItem: moving items between objects, and walking what an object holds.
// orig: sub_744B1 exe 0x6B121 (mapped by the gap audit: this reproduces it)
public sealed partial class GameWorld
{
    private const int ItemTemplateField = 4;
    private const int TemplateFlagsField = 16;
    private const byte StackableFlag = 2;
    private const int AnyItem = ScriptSelector.Any;
    private const int WeaponSlot = 2;
    private const int BodySlots = 14;
    private const int FirstContentEntry = 2;

    private ObjectContents? _contents;
    private int _thingCursor;
    private int _thingHolder;

    /// <summary>The last container NextHeldItem walked and its place in the contents (the original keeps them in two words of its data).</summary>
    // orig: DS:4D6E (container) and image3972:0331 (cursor), both 0 in the captured checkpoint (a loaded game)
    internal (int Container, int Cursor) ThingState
    {
        get => (_thingHolder, _thingCursor);
        set => (_thingHolder, _thingCursor) = value;
    }

    /// <summary>The contents of objects: what each holds and how items move between them.</summary>
    public ObjectContents Contents
    {
        get => _contents ??= new ObjectContents(Objects, Resolver.FreeLists);
        internal set => _contents = value;
    }

    /// <summary>The factory behind items made out of nothing by Give (and the split of a stack); without one such a Give is the host's.</summary>
    public IItemFactory? ItemFactory { get; set; }

    /// <summary>
    /// Give: moves up to <paramref name="count"/> of the items with an id (0x7FFF: any) from the first object a selector names to
    /// the first one another names. A stack that fits goes whole; a part of one is made again for the receiver. With no receiver
    /// the items are destroyed, with no giver they are made. The result is how many moved.
    /// </summary>
    // orig: sub_744D3 exe 0x6B143 (overlay 22, through sub_744B1 exe 0x6B121 with the slot -2); the Give handler is exe 0xADCE
    // C: all values are words: a count of 0 or less still moves one stack; only the first object of each selector is used
    // DIVERGENCE: where the original loops forever (a receiver that is neither combatant nor item, with items to move), this is a
    // fatal error. Its refresh of the guest's cached inventory (DS:179E, DS:17A0) is the host's
    public int Give(int count, int item, int receiverSelector, int giverSelector)
    {
        (count, item) = ((short)count, (short)item);
        var cursor = 0;
        var giver = Objects.Next(ref cursor, giverSelector);
        cursor = 0;
        var receiver = Objects.Next(ref cursor, receiverSelector);
        if (giver == ObjectStore.NoObject)
        {
            return receiver != ObjectStore.NoObject && CanHold(receiver) ? CreateItems(receiver, Math.Abs(item), count, ObjectContents.AnyPackSlot) : 0;
        }
        var moved = 0;
        bool refused;
        do
        {
            var list = Contents.Gather(giver);
            var found = -1;
            for (var i = 0; i < list.Count && found == -1; i++)
            {
                if (list[i].Kind == ObjectKind.Item
                    && ((short)Objects.RecordValue(ObjectKind.Item, list[i].Index, ObjectStore.ExternalIdField) == item || item == AnyItem))
                {
                    found = i;
                }
            }
            if (found == -1)
            {
                break;
            }
            int units;
            (units, refused) = Transfer(list, found, receiver, item, count);
            moved = (short)(moved + units);
        }
        while (!refused && moved < count);
        return (short)moved;
    }

    /// <summary>Moves one stack (or a part of it) and says how many units went, and whether the receiver refused the stack.</summary>
    private (int Units, bool Refused) Transfer(ContentList list, int found, int receiver, int item, int count)
    {
        var record = list[found].Index;
        var quantity = (short)Objects.RecordValue(ObjectKind.Item, record, ObjectStore.ItemQuantityField);
        if (receiver == ObjectStore.NoObject)
        {
            // one unit at a time goes: a last one takes its record with it
            if (quantity <= 1)
            {
                Contents.Graphs.Release(list.Graph, found);
            }
            else
            {
                Objects.SetRecordValue(ObjectKind.Item, record, ObjectStore.ItemQuantityField, quantity - 1);
            }
            return (1, false);
        }
        if (!CanHold(receiver))
        {
            throw new ScriptFatalException($"Give to object {receiver}, which holds no items (the original loops forever).");
        }
        if (quantity > count && quantity > 1)
        {
            var made = CreateItems(receiver, Math.Abs(item), count, ObjectContents.AnyPackSlot);
            Objects.SetRecordValue(ObjectKind.Item, record, ObjectStore.ItemQuantityField, (short)(quantity - count));
            return (made, false);
        }
        return Contents.Move(list, found, ObjectContents.AnyPackSlot, Contents.Gather(receiver), ObjectStore.PackLink)
            ? (Math.Max((int)quantity, 1), false) : (0, true);
    }

    // orig: the catalog's kind byte (F_3972 + 0xC36 + receiver * 3) is 1 or 2
    // BUG: the original has this fault too: it reads the kind of a handle past the catalog from whatever follows it. GPL 62:5749
    // gives to handle 32766 with no giver, and the original's Give returns 0 there (recorded-session stage cr16-gpl062-e5749-fatal,
    // 2026-11-22); here a handle past the catalog holds nothing.
    private bool CanHold(int receiver) => (uint)receiver < (uint)Objects.Count && Objects.Entry(receiver).Kind is ObjectKind.Combatant or ObjectKind.Item;

    /// <summary>
    /// Makes up to a count of items from a template for a holder, each on a handle of its own that is moved into the holder's chain
    /// (the pack, or a hand or weapon slot when one is asked for); stackable items come as one stack of the count.
    /// </summary>
    // orig: sub_7472E exe 0x6B39E (overlay 22, named symbolic assembly)
    // C: the loop ends at the first failure (no handle, no template, a full holder, no room), keeping what was made so far
    private int CreateItems(int holder, int template, int count, int slot) => CreateItems(holder, template, count, slot, null, null);

    /// <param name="holderGraph">the buffer the holder's contents are collected into (the original's caller keeps one), or null for a new one</param>
    /// <param name="madeGraph">the buffer the made item's graph is collected into, or null for a new one</param>
    internal int CreateItems(int holder, int template, int count, int slot, byte[]? holderGraph, byte[]? madeGraph)
    {
        var factory = ItemFactory ?? throw new ScriptUnsupportedException("Making items is not ported yet.");
        var link = (ushort)slot < BodySlots ? (slot == WeaponSlot ? ObjectStore.WeaponLink : ObjectStore.ReadyLink) : ObjectStore.PackLink;
        var created = 0;
        var failed = false;
        int handle;
        do
        {
            handle = Resolver.FreeLists.Pop(CatalogList.Actors);
            if (handle == ObjectStore.NoObject)
            {
                handle = Resolver.FreeLists.Pop(CatalogList.Reserved);
            }
            if (handle == ObjectStore.NoObject)
            {
                break;
            }
            if (factory.Instantiate(handle, (short)template) != 0)
            {
                failed = true;
            }
            else
            {
                var held = Contents.Gather(holder, holderGraph ?? new byte[ObjectGraphs.BufferSize]);
                if (held.Count >= ObjectContents.MaxEntries || Objects.Entry(handle).Kind != ObjectKind.Item)
                {
                    Contents.Graphs.Free(handle);
                    failed = true;
                }
                else
                {
                    var made = StackSize(Objects.Entry(handle).Index, count);
                    if (Contents.Move(Contents.Gather(handle, madeGraph ?? new byte[ObjectGraphs.BufferSize]), 0, slot, held, link))
                    {
                        created += made;
                    }
                    else
                    {
                        Contents.Graphs.Free(handle);
                        failed = true;
                    }
                }
            }
            Resolver.Release(handle);
        }
        while (created < count && !failed);
        return created;
    }

    /// <summary>A stackable item takes the whole count as its quantity; any other is one item.</summary>
    private int StackSize(int record, int count)
    {
        var template = Objects.RecordValue(ObjectKind.Item, record, ItemTemplateField);
        if ((Objects.RecordValue(ObjectKind.ItemTemplate, template, TemplateFlagsField) & StackableFlag) != StackableFlag)
        {
            return 1;
        }
        Objects.SetRecordValue(ObjectKind.Item, record, ObjectStore.ItemQuantityField, count);
        return count;
    }

    /// <summary>
    /// NextHeldItem: the next item an object holds, after the one found last for it. It is put in the catalog under the handle the
    /// reference register (name slot 0x2B) holds, and that handle is the answer; 9999 when there is no more (the walk then starts
    /// again from the third entry at the next ask).
    /// </summary>
    // orig: sub_2C6BE exe 0x21ABE (named symbolic assembly), the NextHeldItem handler exe 0xABDA (matched C)
    // C: the cursor starts at 2 (the object and its first dependant are skipped) whenever the previous answer is 9999 or the object
    // changed; the state is the one pair of words, shared by every holder
    // C: both words are 0 when a game starts: the capture of a loaded game shows container 0 and cursor 0 before its first call
    public int NextThing(int container, int previous)
    {
        var list = Contents.Gather(container);
        if ((ushort)previous >= ObjectStore.NoObject || container != _thingHolder)
        {
            _thingCursor = FirstContentEntry;
        }
        var found = -1;
        var at = _thingCursor;
        for (; at < list.Count && found == -1; at++)
        {
            if (list[at].Kind == ObjectKind.Item)
            {
                found = at;
            }
        }
        (_thingCursor, _thingHolder) = (at, container);
        if (found == -1)
        {
            return ObjectStore.NoObject;
        }
        Objects.SetEntry(Registers.Reference, list[found].Kind, list[found].Index);
        return Registers.Reference;
    }
}
