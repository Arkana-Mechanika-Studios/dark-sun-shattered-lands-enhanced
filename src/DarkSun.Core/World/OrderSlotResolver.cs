using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// Gives an actor a handle below 48, where the order records are. An actor above that moves into a free low handle: its
/// actor record, catalog entry and visible object follow it, the registers and orders that named the old handle name the
/// new one, and the old handle is released.
/// </summary>
// orig: actor_resolve_order_slot sub_2C7DE exe 0x21BDE (named symbolic assembly), actor_rewrite_order_targets sub_2D275
// exe 0x22675 matched, catalog release sub_2A0A5 exe 0x1F4A5 matched; tests: OrderSlotResolverTests, ActorReplayTests
public sealed class OrderSlotResolver(ObjectStore objects, ActorTable actors, OrderTable orders, CatalogFreeLists freeLists,
    VisibleObjects visible, WorldRegisters registers, IEffectReferences effects)
{
    public OrderTable Orders { get; } = orders ?? throw new ArgumentNullException(nameof(orders));

    public CatalogFreeLists FreeLists { get; } = freeLists ?? throw new ArgumentNullException(nameof(freeLists));

    public VisibleObjects Visible { get; } = visible ?? throw new ArgumentNullException(nameof(visible));

    /// <summary>
    /// The handle an actor can hold orders under: the actor itself when it is below 48 (even a negative one, whatever it
    /// is), else the free low handle it was moved to. When no handle is free the actor is returned as it was, not 9999.
    /// </summary>
    // orig: actor_resolve_order_slot exe 0x21BDE
    // DIVERGENCE: the effect lists are rewritten through <see cref="IEffectReferences"/>, which has no effects to follow yet
    public int Resolve(int actor)
    {
        var old = (short)actor;
        if (old < OrderTable.Slots)
        {
            return old;
        }
        var slot = freeLists.Pop(CatalogList.OrderSlots);
        if (slot == ObjectStore.NoObject)
        {
            return old;
        }
        actors.CopyRecord(old, slot);
        objects.CopyEntry(old, slot);
        // BUG (changed): the original writes the owner through the far pointer DS:6690 at the actor's visible index
        // times 8, plus 6, for any index; for an actor without a visible object (index -1) the word lands 2 bytes before the
        // allocation, in no record. GPL 51:4471 / 51:5487 reach it, and the original runs on (recorded-session stages cr16-gpl051-e4471-fatal
        // and cr16-gpl051-e5487-fatal, 2026-11-22); here that write is skipped.
        if (actors.VisibleIndex(slot) is var visibleIndex and >= 0 and < VisibleObjects.Capacity)
        {
            visible.SetOwner(visibleIndex, (short)slot);
        }
        actors.Fill(old, 0xFF);
        // orig: the event actor, the target, the second target and the object result register (names 26, 27, 28, 2C)
        if (registers.EventActor == old)
        {
            registers.EventActor = (short)slot;
        }
        if (registers.Target == old)
        {
            registers.Target = (short)slot;
        }
        if (registers.SecondTarget == old)
        {
            registers.SecondTarget = (short)slot;
        }
        if (registers.Result == old)
        {
            registers.Result = (short)slot;
        }
        RewriteOrderTargets(old, (short)slot);
        effects.Rewrite(old, (short)slot);
        Release(old);
        return slot;
    }

    /// <summary>Repoints the orders and the selected actor that named a handle to the handle that replaces it.</summary>
    // orig: actor_rewrite_order_targets sub_2D275 exe 0x22675 matched: nothing happens unless the new handle is below 9999 and
    // occupied; the VM names are not touched here
    public void RewriteOrderTargets(short oldHandle, short newHandle)
    {
        if ((ushort)newHandle >= ObjectStore.NoObject || objects.Entry(newHandle).Kind == ObjectKind.None)
        {
            return;
        }
        orders.RewriteTargets(oldHandle, newHandle);
        if (registers.SelectedActor == oldHandle)
        {
            registers.SelectedActor = newHandle;
        }
    }

    /// <summary>Frees a handle: an order slot loses its record, any handle goes back on its free list, and the orders aimed at
    /// it (slots 5 to 47, coordinate orders excepted) lose their kind.</summary>
    // orig: sub_2A0A5 exe 0x1F4A5 matched
    // DIVERGENCE: a negative handle would index outside the order table; it is a fatal error
    public void Release(int handle)
    {
        var list = CatalogList.Actors;
        if (handle < OrderTable.Slots)
        {
            orders.Free(handle);
            list = CatalogList.OrderSlots;
        }
        else if (handle is >= 0x140 and < 0x208)
        {
            list = CatalogList.Reserved;
        }
        freeLists.Push(handle, list);
        orders.ClearOrdersAimedAt((short)handle);
    }
}
