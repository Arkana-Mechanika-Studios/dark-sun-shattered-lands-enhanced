namespace DarkSun.Core.Scripting;

// The opcodes that register scripts to run on an event: key, tile and box triggers, the no-orders and visibility scripts, and the use-with list.
public sealed partial class ScriptMachine
{
    /// <summary>Whether a trigger registered now persists: the running chunk is master script 99.</summary>
    // orig: vm_build_trigger exe 0xC94A (377C:0012 == 99 and 377C:0014 == 2)
    // orig: sub_175B5 exe 0xC9B5 (gap-audit mapped)
    private bool FromMasterScript => _code is not null && _active == (MasterScript, Mas);

    /// <summary>A one-key trigger (entry, chunk, key) in its list.</summary>
    // orig: AttackList exe 0xB946, LookList exe 0xB97E, PickupList exe 0xB90E (the use list),
    // UseList exe 0xB9B6 (the door-action list), TalkList exe 0xB9EE; the packet exe 0xC94A
    // orig: sub_1650E exe 0xB90E (gap-audit mapped)
    // orig: sub_165B6 exe 0xB9B6 (gap-audit mapped)
    // orig: sub_165EE exe 0xB9EE (gap-audit mapped)
    private void KeyTrigger(TriggerList list)
    {
        GetParams(3);
        _world.RegisterTrigger(list, new TriggerRegistration((ushort)_params[0], (short)_params[1], (short)_params[2], 0, 0, 0, 0,
            FromMasterScript));
    }

    /// <summary>NoOrdersList entry, chunk, actor: the script an actor runs when it has no orders.</summary>
    // orig: vm_op_noorderstrigger exe 0xBA26 matched (the packet exe 0xC94A, then the by-value wrapper sub_2A5DE exe 0x1F9DE:
    // mode 0, extra 0, flags 0). Unlike the other trigger opcodes it adds nothing to the trigger table, and the master
    // script 99 byte of the packet is not read by the order writer, so nothing persists differently.
    private void NoOrdersTrigger()
    {
        GetParams(3);
        _world.WriteOrderScript(OrderPacket(), OrderScriptMode.Idle, 0, 0);
    }

    /// <summary>VisibleTrigger / HiddenTrigger entry, chunk, actor, radius: the script run while the actor is (or is not) seen.</summary>
    // orig: VisibleTrigger exe 0xAC65 and HiddenTrigger exe 0xACA5 matched, both through sub_2A5C5 exe 0x1F9C5 (mode 1, extra
    // = the visibility mode 1 or 2, flags = the radius narrowed to a byte)
    private void VisibilityTrigger(int visibilityMode)
    {
        GetParams(4);
        _world.WriteOrderScript(OrderPacket(), OrderScriptMode.Visibility, visibilityMode, (byte)_params[3]);
    }

    /// <summary>The packet vm_build_trigger leaves in 3781:00FD: the low words of the first three parameters.</summary>
    // orig: vm_build_trigger exe 0xC94A
    private OrderScriptPacket OrderPacket() =>
        new((ushort)_params[0], (short)_params[1], (short)_params[2], FromMasterScript);

    /// <summary>UseWithList first, second, entry, chunk.</summary>
    // orig: UseWithList exe 0xBA5A; the packet exe 0xC9B5
    private void UseWithTrigger()
    {
        GetParams(4);
        _world.RegisterTrigger(TriggerList.UseWith, UseWithPacket());
    }

    /// <summary>The use-with trigger the four parameters make: entry and chunk (parameters 2 and 3), the two keys (0 and 1), persistence.</summary>
    // orig: sub_175B5 exe 0xC9B5 copies the low words of parameters 0..3 (3781:00B4 + 4 * i) to 3781:00F8, 00FA, 00F4 and 00F6,
    // then sets 3781:00FC = (377C:0012 == 99 && 377C:0014 == 2)
    internal TriggerRegistration UseWithPacket() => new((ushort)_params[2], (short)_params[3], (short)_params[0], (short)_params[1], 0, 0, 0,
        FromMasterScript);

    /// <summary>A tile trigger: x, y, entry, chunk, priority.</summary>
    // orig: MoveTileList exe 0xB7FA, DoorTileList exe 0xB83F; the packet exe 0xC89A
    // orig: sub_1643F exe 0xB83F (gap-audit mapped)
    // orig: sub_1749A exe 0xC89A (gap-audit mapped)
    private void TileTrigger(TriggerList list)
    {
        GetParams(5);
        _world.RegisterTrigger(list, new TriggerRegistration((ushort)_params[2], (short)_params[3], (short)_params[0], (short)_params[1],
            0, 0, (byte)_params[4], false));
    }

    /// <summary>A box trigger: x, y, width, height, entry, chunk, priority.</summary>
    // orig: MoveBoxList exe 0xB884, DoorBoxList exe 0xB8C9; the packet exe 0xC8EB
    // orig: sub_164C9 exe 0xB8C9 (gap-audit mapped)
    // orig: sub_174EB exe 0xC8EB (gap-audit mapped)
    private void BoxTrigger(TriggerList list)
    {
        GetParams(7);
        _world.RegisterTrigger(list, new TriggerRegistration((ushort)_params[4], (short)_params[5], (short)_params[0], (short)_params[1],
            (byte)_params[2], (byte)_params[3], (byte)_params[6], false));
    }
}
