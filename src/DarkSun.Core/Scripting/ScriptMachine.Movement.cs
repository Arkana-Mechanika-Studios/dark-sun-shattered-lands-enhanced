using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Core.Scripting;

public sealed partial class ScriptMachine
{
    // orig: FleeOrder exe 0xAD27 matched (actor_issue_order(eval, 1, 0, 0)), ReadOrderKind exe 0xAEF8 matched (the low byte of sub_2A44A's
    // answer, zero-extended), WaitOrder exe 0xB776 matched (actor_issue_order(eval, 17, 0, 0)); the other handlers follow
    private void RegisterMovementHandlers()
    {
        void On(ScriptOpcode opcode, Action handler) => _handlers[(int)opcode] = handler;

        On(ScriptOpcode.ChaseOrder, Hunt);
        On(ScriptOpcode.FetchOrder, Fetch);
        On(ScriptOpcode.FleeOrder, () => _world.IssueOrder((short)Eval(), OrderKind.Flee, 0, 0));
        On(ScriptOpcode.FollowOrder, Follow);
        On(ScriptOpcode.GoToObject, Go);
        On(ScriptOpcode.GoToTile, GoToTile);
        On(ScriptOpcode.ReadOrderKind, () => Memory.Accumulator = (byte)_world.ReadOrderKind((short)Eval()));
        On(ScriptOpcode.Teleport, Teleport);
        On(ScriptOpcode.WaitOrder, () => _world.IssueOrder((short)Eval(), OrderKind.Wait, 0, 0));
    }

    /// <summary>Hunt actor: the actor attacks the selected object (name slot 0x25).</summary>
    // orig: ChaseOrder exe 0xA3E3 matched: actor_issue_order(eval, 18, name 0x25, 0)
    // C: the call pushes its arguments right to left, so the selected object is read before the actor expression is evaluated
    private void Hunt()
    {
        var target = Names.Read(ScriptNameSlot.SelectedObject);
        _world.IssueOrder((short)Eval(), OrderKind.Hunt, target, 0);
    }

    /// <summary>Follow target, actor: the actor follows the target.</summary>
    // orig: FollowOrder exe 0xAD44: vm_get_params(2), actor_issue_order(P1, 11, P0, 0)
    private void Follow()
    {
        GetParams(2);
        _world.IssueOrder((short)_params[1], OrderKind.Follow, (short)_params[0], 0);
    }

    /// <summary>Fetch target, actor: the actor fetches the target (the order kind 10).</summary>
    // orig: FetchOrder exe 0xAB8E (sub_1578E, matched C): vm_get_params(2), actor_issue_order(P1, 10, P0, 0), the same shape as Follow (kind 11)
    private void Fetch()
    {
        GetParams(2);
        _world.IssueOrder((short)_params[1], OrderKind.Fetch, (short)_params[0], 0);
    }

    /// <summary>Go target, actor: the actor walks to where the target stands.</summary>
    // orig: GoToObject exe 0xAE59 matched: vm_get_params(2), actor_issue_order(P1, 13, P0, 0)
    private void Go()
    {
        GetParams(2);
        _world.IssueOrder((short)_params[1], OrderKind.Go, (short)_params[0], 0);
    }

    /// <summary>GoToTile x, y, actor: the actor walks to a tile.</summary>
    // orig: GoToTile exe 0xAEC4 matched: vm_get_params(3), actor_issue_order(P2, 15, P0, P1)
    private void GoToTile()
    {
        GetParams(3);
        _world.IssueOrder((short)_params[2], OrderKind.Coordinate, (short)_params[0], (short)_params[1]);
    }

    /// <summary>
    /// Teleport actor, region, x, y, search: moves the actor, or the party (actor 32766), to a tile; the accumulator is the last
    /// attempt's result byte, and stays as it is when the actor names nobody.
    /// </summary>
    // orig: Teleport exe 0xB67E (named symbolic assembly, read against the disassembly): a dword actor operand of 32766 calls
    // actor_teleport_party; a word of 0 or more calls actor_teleport; a negative one enumerates by external id
    // C: the operand after the tile is the search mode (the call pushes it as the last argument; the post-placement service
    // argument is a constant 0), not the post-placement service the maintainers' notes (not published) names it
    private void Teleport()
    {
        GetParams(5);
        if (_params[0] == ScriptSelector.Party)
        {
            Memory.Accumulator = (byte)_world.TeleportParty((short)_params[1], (short)_params[2], (short)_params[3]);
        }
        else if (_world.Teleport((short)_params[0], (short)_params[1], (short)_params[2], (short)_params[3], (byte)_params[4]) is { } result)
        {
            Memory.Accumulator = (byte)result;
        }
    }
}
