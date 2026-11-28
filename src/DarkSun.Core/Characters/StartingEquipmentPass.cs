using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Characters;

/// <summary>
/// The equipment pass of a new party member: the items the member carries are cleared when it has no status yet, the class equipment is given, and every item
/// whose body slot the class cannot use is moved into the pack (a storage position), the held item making way when the pack is full.
/// </summary>
// orig: sub_70C51 exe 0x67401 (member; named symbolic assembly, overlay 168, read against it and the jump targets 1F81+ of its overlay); calls sub_70A18
// (StartingEquipment.Give, exe 0x671C8), sub_7801C (CharacterInventory.BasicFilter), 4281:0061 (sub_7C549, FreeStoragePosition), 4281:004D (sub_7C458, ItemTrade.DropHeld),
// 4281:006B (sub_7C5F0, ItemTrade.GiveHeldToMember), sub_7BEE0 (ItemTrade.HasHeldItem), sub_2BACD / sub_2BD76 / sub_2C18C (the object graph); tests: StartingEquipmentPassTests
// UNCERTAIN: the stubs 4281:004D and 4281:006B are read from the overlay table (their targets are the first and the tail of overlay 177), not from a traced caller
public sealed class StartingEquipmentPass(GameWorld world, StartingEquipment equipment)
{
    private const int NoEdit = -1;
    private const int ItemKind = (int)ObjectKind.Item;
    private const int SlotBias = 4;
    private const int SlotLimit = 0x12;
    private const int NoPosition = -1;
    private const int HeldLink = -1;

    private CombatRecords Records => world.CombatRecords;

    /// <summary>
    /// Runs the pass for a member: with the combat status byte 0 every item of the member is first released; with that status or a new character (no edit slot) the
    /// class equipment is made; then each item that has a body slot the member cannot use goes to the first free storage position, or, when there is none, takes the
    /// place of the held item, which is dropped or released, and is handed to the first member who can carry it.
    /// </summary>
    /// <param name="member">the party member's combat record index and handle (0..3)</param>
    /// <param name="editSlot">the slot of the character being edited, or -1 for a new one</param>
    // orig: sub_70C51 exe 0x67401 (member): when the combat record's byte +28 (the status) is 0, each node of kind 1 of the member's list (sub_2BACD) is released with
    // sub_2BD76 and the list is collected again and the walk restarts at its second node; when DS:0E9C (the edit slot) is -1 or the status is 0, sub_70A18; the list is
    // collected, the nodes of kind 1 are counted and none ends it; for each node of kind 1 whose item's body slot (record +17) plus 4 is below 0x12 and which
    // sub_7801C (item, message 0, member) refuses (answers 0): the position 4281:0061; at a free one sub_2C18C (list, node, position, list, link 0x4F) moves it, none:
    // a held item (sub_7BEE0) is dropped (4281:004D at the selected actor's place, x DS:669D and y DS:669F, not in a scene) when DS:0BC9 is not 0, else released
    // (sub_2BD76 on the held list and DS:17A0); the held owner (DS:179E) is collected, sub_2C18C (list, node, -1, held list, link -1) moves the node there, 4281:006B (0)
    // hands the held item to member 0; either way the list is collected again and the walk goes on from its second node
    // C: after a release or a move the index restarts at 0 and is incremented before the next test, so the first node is not looked at again; the answer of the move is
    // not looked at; the hand-over is to member 0 whoever the member is
    // C: the status byte is a signed char; the test is for 0
    // DIVERGENCE: the held item is dropped or released as ItemTrade and the object graph do; a record pool or a catalog that cannot hold them is their fatal error
    public void Run(int member, int editSlot)
    {
        var graph = new byte[ObjectGraphs.BufferSize];
        var contents = world.Contents;
        var list = contents.Gather(member, graph);
        if (Records.Combatant(member)[CombatRecords.Status] == (byte)World.Combat.CombatStatus.New)
        {
            for (var node = 0; node < list.Count;)
            {
                if ((int)list[node].Kind == ItemKind)
                {
                    contents.Graphs.Release(graph, node);
                    list = contents.Gather(member, graph);
                    node = 0;
                }
                node++;
            }
        }
        if (editSlot == NoEdit || Records.Combatant(member)[CombatRecords.Status] == (byte)World.Combat.CombatStatus.New)
        {
            equipment.Give(member);
        }
        list = contents.Gather(member, graph);
        var items = 0;
        for (var node = 0; node < list.Count; node++)
        {
            if ((int)list[node].Kind == ItemKind)
            {
                items++;
            }
        }
        if (items == 0)
        {
            return;
        }
        for (var node = 0; node < list.Count; node++)
        {
            if ((int)list[node].Kind != ItemKind)
            {
                continue;
            }
            var item = list[node].Index;
            if ((uint)((sbyte)Records.Item(item)[CombatRecords.ItemSlot] + SlotBias) >= SlotLimit
                || world.Inventory.BasicFilter(item, 0, member) != 0)
            {
                continue;
            }
            var position = world.Inventory.FreeStoragePosition(member);
            if (position != NoPosition)
            {
                contents.Move(list, node, position, list, ObjectContents.PackField);
            }
            else
            {
                MakeRoom();
                contents.Move(list, node, NoPosition, contents.Gather(world.Inventory.State.HeldOwner, world.Inventory.State.HeldGraph), HeldLink);
                world.ItemTrade.GiveHeldToMember(0);
            }
            list = contents.Gather(member, graph);
            node = 0;
        }
    }

    // the held item makes way: dropped at the selected actor's place in a running scene, else released
    private void MakeRoom()
    {
        var trade = world.ItemTrade;
        if (!trade.HasHeldItem)
        {
            return;
        }
        if (world.SceneMode != 0)
        {
            var at = world.Actors.CachedPosition(world.Registers.SelectedActor);
            trade.DropHeld((short)at.X, (short)at.Y, false);
        }
        else
        {
            var state = world.Inventory.State;
            world.Contents.Graphs.Release(state.HeldGraph, state.HeldNode);
        }
    }
}
