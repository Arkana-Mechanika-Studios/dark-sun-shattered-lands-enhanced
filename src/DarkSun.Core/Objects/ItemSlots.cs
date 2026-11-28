using DarkSun.Core.Scripting;

namespace DarkSun.Core.Objects;

/// <summary>
/// The equipment slots of a creature's items: when its records are instantiated, an item that was given no slot takes the first
/// slot from 14 up that no other item of the creature holds.
/// </summary>
// orig: slot repair sub_73360 exe 0x69DF0 (matched) and the free-slot search sub_2C469 exe 0x21869 (named symbolic assembly);
// tests: ActorCreationReplayTests (through the RDFF reader), ObjectContentsTests (the slot of a moved item)
public sealed class ItemSlots(RecordPools pools, ObjectGraphs graphs)
{
    private const int NoSlot = 0xFF;
    private const int NoSlotWord = 0xFFFF;
    private const int FirstChosenSlot = 0xE;
    private const int SlotCount = 0x1A;
    private const int WantedAny = -2;
    private const short CarriedProperty = 79;
    private const int Item = (int)ObjectKind.Item;
    private const int Combatant = (int)ObjectKind.Combatant;

    /// <summary>
    /// Gives every item with no slot in a creature's graph the first free slot, when the item hangs (through its parents, up to
    /// the property that carries items) from the creature's last combat record.
    /// </summary>
    // orig: sub_73360 exe 0x69DF0
    // C: an item whose parents lead to the first entry without meeting the carrying property still counts; only the first
    // entry's index is compared with the combat record's
    public void Repair(int handle)
    {
        var graph = new byte[ObjectGraphs.BufferSize];
        var count = graphs.Collect(handle, graph);
        var combat = -1;
        for (var entry = 0; entry < count; entry++)
        {
            var node = Node(graph, entry);
            if (node.Kind == Item && pools.ItemSlot(node.Index) == NoSlot && combat >= 0)
            {
                var (at, carried) = (entry, false);
                do
                {
                    carried |= Node(graph, at).Property == CarriedProperty;
                    at = Node(graph, at).Parent;
                }
                while (at > 0 && !carried);
                if (at == combat && FreeSlot(graph, WantedAny) is { } slot)
                {
                    pools.SetItemSlot(node.Index, (byte)slot);
                }
            }
            else if (node.Kind == Combatant)
            {
                combat = entry;
            }
        }
    }

    /// <summary>
    /// The slot an item of a creature can take: the one asked for, unless an item holds it already; for -2, the first of 14 to 25
    /// that no item holds. Null when none can be given. A graph that does not start at a combat record gives none for a slot asked
    /// for by number, and 0xFFFF (an item's "no slot") for a negative one.
    /// </summary>
    // orig: sub_2C469 exe 0x21869: the slot of each item is read as a signed byte and counted when it is below 26
    public int? FreeSlot(Span<byte> graph, int wanted)
    {
        if (Node(graph, 0).Kind != Combatant)
        {
            return wanted > -1 ? null : NoSlotWord;
        }
        var held = new int[SlotCount];
        var taken = false;
        var count = Node(graph, 0).Parent;
        for (var entry = 1; entry < count; entry++)
        {
            if (Node(graph, entry).Kind != Item)
            {
                continue;
            }
            var slot = (sbyte)pools.ItemSlot(Node(graph, entry).Index);
            taken |= slot == wanted;
            if (slot is > -1 and < SlotCount)
            {
                held[slot]++;
            }
        }
        if (taken)
        {
            return null;
        }
        if (wanted != WantedAny)
        {
            return wanted;
        }
        for (var slot = FirstChosenSlot; slot < SlotCount; slot++)
        {
            if (held[slot] == 0)
            {
                return slot;
            }
        }
        return null;
    }

    private static RdffHeader Node(Span<byte> graph, int entry) => ObjectGraphs.Node(graph, entry);
}
