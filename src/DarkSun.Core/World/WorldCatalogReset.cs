using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// The one-time reset of the world's catalog and tables at start-up: no orders, an empty catalog whose free handles are listed again, the
/// party's four slots in the active order list, the scratch handles at their start values and the story characters' statuses all 1.
/// </summary>
// orig: sub_742A5 exe 0x6AF15 (matched C, overlay 173, far entry 4251:00D4), called by the start-up routine sub_6AA78; tests: WorldCatalogResetTests
public sealed class WorldCatalogReset(GameWorld world)
{
    /// <summary>The first handle the free lists hold above the party and the order slots (the actors of the second list).</summary>
    private const int FirstActor = 0x30;


    /// <summary>One past the last listed handle.</summary>
    private const int EndListed = 0x208;

    private const int FirstOrderSlot = 4;
    private const short ReferenceStart = 0x209;
    private const int GuestStart = 0x20B;

    /// <summary>
    /// Resets the world's tables. Always answers 1.
    /// </summary>
    // orig: sub_742A5, in the order of its statements: the order list's head DS:4D78 = -1, the engine mode 377E:0019 = 0, the callback word
    // DS:00AC, the three list heads DS:4D70, 4D72 and 4D74 = 9999, the order records cleared and unlinked, the catalog (0x624 bytes at
    // 3972:0C36) cleared; the handles 0x30 to 0x13F released through sub_2A0A5 (OrderSlotResolver.Release: the actors' list), 0x140 to 0x207
    // through sub_2A8D1 (CatalogFreeLists.Free: the reserved list), 4 to 0x2F pushed on the order slot list with sub_2A901; the party's four
    // slots: order kind 0, path direction FF, put at the head of the active list (sub_2A793, OrderTable.Prepend); the selected actor
    // 3781:0369 = 0; the scratch handles DS:5378 = 0x208, 3781:035F = 0x209, 3972:000C = 0x20A, the guest DS:179E = 0x20B and the held
    // node DS:17A0 = -1; the guest's object graph collected (sub_2BACD into 3B6A:0040); the 51 status bytes at 3972:0333 = 1; the two
    // in-use counts DS:4C4A and DS:4C48 = 0
    // C: the whole body runs only while the word DS:15E6 is 0, and nothing writes that word (it keeps its start value 0), so the reset runs
    // every time it is called
    // DORMANT: the skip when DS:15E6 is not 0: nothing sets it
    // DIVERGENCE: not modelled, as in LoadRebuild: the callback word DS:00AC (set to the code offset 1A0A:2D80, an idle hook of the original's
    // timer service), the scratch word 3972:000C (0x20A), the held node DS:17A0 and the guest's collected object graph (held by the
    // inventory screens, which a host builds), and the guest handle's inventory-state copy of DS:179E (the same cell as PartyRoster.GuestHandle)
    public int Run()
    {
        var objects = world.Objects;
        var freeLists = world.Resolver.FreeLists;
        world.Orders.Reset();
        world.Registers.Mode = CombatMode.None;
        foreach (var list in Enum.GetValues<CatalogList>())
        {
            freeLists.SetHead(list, ObjectStore.NoObject);
        }
        objects.ClearCatalog();
        for (var handle = FirstActor; handle < ObjectStore.ActorHandles; handle++)
        {
            world.Resolver.Release(handle);
        }
        for (var handle = ObjectStore.ActorHandles; handle < EndListed; handle++)
        {
            freeLists.Free(handle);
        }
        for (var handle = FirstOrderSlot; handle < FirstActor; handle++)
        {
            freeLists.Push(handle, CatalogList.OrderSlots);
        }
        for (var slot = 0; slot < PartyRoster.Size; slot++)
        {
            world.Orders.SetKind(slot, 0);
            world.Paths.SetDirection(slot, PathTable.NoDirection);
            world.Orders.Prepend(slot);
        }
        world.Registers.SelectedActor = 0;
        world.Registers.Reference = ReferenceStart;
        objects.Party.GuestHandle = GuestStart;
        world.Statuses.Fill(1);
        freeLists.SetCount(CatalogList.Actors, 0);
        freeLists.SetCount(CatalogList.Reserved, 0);
        return 1;
    }
}
