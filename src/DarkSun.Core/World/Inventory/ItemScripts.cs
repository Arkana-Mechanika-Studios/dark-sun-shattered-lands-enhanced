using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The services behind the items that run scripts or teach powers, and the use-with scripts, over the region's trigger lists and the party's spell memory.
/// </summary>
// orig: sub_1427A exe 0x967A (object capability flags), sub_13D0F exe 0x910F (use one object with another), sub_13C77 exe 0x9077 (trigger_notify_use: the
// held item is put down), sub_13CE9 exe 0x90E9 (039D:0319, trigger_notify_door: an item's script), and the learning calls 41E8:0039 / 0043, 41DD:0039 /
// 005C / 0093 and sub_67145 of overlays 160 and 159 (SpellMemory); tests: FrontPanelTests
public sealed class ItemScripts(GameWorld world, ScriptEvents events, SpellMemory memory) : IItemUseServices
{
    /// <summary>The capability bits of sub_1427A: the trigger lists that hold a script for an object.</summary>
    public const int UseBit = 1, AttackBit = 2, TalkBit = 4, LookBit = 8, DoorBit = 0x10, UseWithBit = 0x20;

    /// <summary>The spell memory the learning goes through.</summary>
    public SpellMemory Memory { get; } = memory ?? throw new ArgumentNullException(nameof(memory));

    /// <summary>Which scripts the object's external id has: use 1, attack 2, talk 4, look 8, door 0x10, use-with 0x20.</summary>
    // orig: sub_1427A exe 0x967A: 377B:0005 = the object's id (sub_2A6F1); each flag is the walk sub_14320 (capability_list_walk) of one trigger list
    public int ObjectFlags(int handle)
    {
        var id = (short)world.Objects.ReadField((short)handle, ObjectStore.ExternalIdField);
        var flags = 0;
        if (Walk(TriggerList.Talk, id))
        {
            flags |= TalkBit;
        }
        if (Walk(TriggerList.Use, id))
        {
            flags |= UseBit;
        }
        if (Walk(TriggerList.Attack, id))
        {
            flags |= AttackBit;
        }
        if (Walk(TriggerList.Look, id))
        {
            flags |= LookBit;
        }
        if (Walk(TriggerList.DoorAction, id))
        {
            flags |= DoorBit;
        }
        if (Walk(TriggerList.UseWith, id))
        {
            flags |= UseWithBit;
        }
        return flags;
    }

    // orig: sub_14320 exe 0x9720 (capability_list_walk): the list's nodes in order; a node matches when its first key is the id, and the node that is the head
    // of the use-with list also when its second key is
    // BUG: the second key is compared only for the use-with list's first node (the test is "the node is the use-with list's head"), so a later use-with node
    // whose second key is the id is not found
    private bool Walk(TriggerList list, short id)
    {
        var triggers = world.Triggers;
        var useWithHead = triggers.Head(TriggerList.UseWith);
        for (var node = (int)triggers.Head(list); node != TriggerTable.End; node = triggers.Next(node))
        {
            var bytes = triggers.Node(node);
            var key = BitConverter.ToInt16(bytes[4..6]);
            if (key == id)
            {
                return true;
            }
            if (ComparesSecondKey(list, node, useWithHead, world.Fixed) && BitConverter.ToInt16(bytes[6..8]) == id)
            {
                return true;
            }
        }
        return false;
    }

    // C: the original step of Walk (see its BUG): only the use-with list's head in the Classic mode
    internal static bool ComparesSecondKey(TriggerList list, int node, int useWithHead, bool fixedMode) =>
        // FIX(sub_14320-use-with-second-key): the second key is compared for every node of the use-with list
        fixedMode ? list == TriggerList.UseWith : node == useWithHead;

    /// <summary>Runs the use-with script of one object on another.</summary>
    // orig: sub_13D0F exe 0x910F (events.UseWith: 377B:0005 and 427C are the two ids, 3781:0367 / 0365 / 0363 the actor and both objects, then the matcher)
    public bool UseWith(int actor, int heldOwner, int target) => events.UseWith(actor, heldOwner, target);

    /// <summary>The held item is put down: the use script of the owner runs for the actor.</summary>
    // orig: sub_13C77 exe 0x9077 (trigger_notify_use): events.Use(actor, owner)
    public void PutDownHeld(int actor, int heldOwner) => events.Use(actor, heldOwner);

    /// <summary>Runs an item's script: the door list's script of the item's id for the actor.</summary>
    // orig: 039D:0319 = sub_13CE9 exe 0x90E9 (trigger_notify_door): events.DoorAction(actor, item)
    public bool RunItemScript(int handle, int actor) => events.DoorAction(actor, handle);

    /// <inheritdoc />
    public bool CanLearnSpell(int actor, int spell) => Memory.CanLearn(actor, spell);

    /// <inheritdoc />
    public void LearnSpell(int actor, int spell) => Memory.Learn(actor, spell);

    /// <inheritdoc />
    public bool KnowsPsionic(int actor, int power) => Memory.Knows(actor, power);

    /// <inheritdoc />
    public int EnhancePsionic(int actor, int power)
    {
        Memory.Enhance(actor, power);
        return Memory.Level(actor, power);
    }

    /// <inheritdoc />
    public void LearnPsionic(int actor, int power) => Memory.LearnPower(actor, power);

    /// <inheritdoc />
    public string PowerName(int power) => Memory.PowerName(power) ?? $"power {power}";
}
