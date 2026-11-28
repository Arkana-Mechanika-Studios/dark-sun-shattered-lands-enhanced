using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;

namespace DarkSun.Persistence;

/// <summary>
/// The state a new game starts from, as the blocks of a bank 0: every table empty, the region <see cref="NewGame.StartRegion"/>, the trigger pool as `_main`'s
/// new-game branch builds it. Restoring it (<see cref="SavedWorld.Restore"/>) gives the world the title's Start opens a scene on.
/// </summary>
// orig: `_main` exe 0x1A521, seg 1512 (the restart branch after the title: the global stores cleared, money 0, the 200 trigger nodes filled with 0xFF and their link words
// (+0x0B) set to index + 1, the free head 3781:032D = 0, the ten list heads 0xFFFF); the cold boot's tables are zero (the maintainers' notes (not published), cold-title-create)
// DIVERGENCE: the catalog's free lists, the order table's links and the clocks are not set here: the actor creation rebuilds the lists (CatalogFreeLists.Rebuild)
// and the queues start empty
public static class NewGameBank
{
    private const int OrderRecords = 48;
    private const int OrderRecordSize = 19;
    private const int OrderUnlinkedAt = 17;
    private const int TriggerNodeSize = 13;
    private const int TriggerLinkAt = 0x0B;

    /// <summary>The bank.</summary>
    public static SaveBank Create()
    {
        var blocks = new Dictionary<int, byte[]>();
        foreach (var block in SaveBlocks.All)
        {
            blocks[block.Number] = block.Number == SaveBlocks.VisibleObjects ? [] : new byte[block.Capacity];
        }
        // the free lists and the order head are the catalog's: left absent, so the world rebuilds them
        foreach (var number in new[] { 10, 11, 12, 13, 14, 15, 16, 24, 26, 27, 28 })
        {
            blocks.Remove(number);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(blocks[SavedWorld.Region], NewGame.StartRegion);
        var orders = blocks[SavedWorld.Orders];
        for (var slot = 0; slot < OrderRecords; slot++)
        {
            orders[slot * OrderRecordSize + OrderUnlinkedAt] = 0xFF;
            orders[slot * OrderRecordSize + OrderUnlinkedAt + 1] = 0xFF;
        }
        var triggers = blocks[SavedWorld.TriggerPool];
        Array.Fill(triggers, (byte)0xFF);
        for (var node = 0; node < GameWorld.TriggerCapacity; node++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(triggers.AsSpan(node * TriggerNodeSize + TriggerLinkAt), (short)(node + 1));
        }
        BinaryPrimitives.WriteInt16LittleEndian(blocks[SavedWorld.TriggerFreeHead], 0);
        for (var list = 0; list < 10; list++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(blocks[SavedWorld.FirstTriggerHead + list], -1);
        }
        return new SaveBank(0, blocks);
    }

    /// <summary>The working save a new game runs on: no region banks.</summary>
    // orig: the private working archive DARKRUN.GFF, copied from DARKSAVE.GFF (an archive with no save chunks) by `_main`'s save_copy_file
    public static SaveGame WorkingSave() => new(new Dictionary<int, SaveBank>(), null, [], [], 0, 0);
}
