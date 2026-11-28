using DarkSun.Core.World;

namespace DarkSun.Core.Scripting;

// The opcodes that change the party: its money and its members.
public sealed partial class ScriptMachine
{
    // orig: AdjustMoney exe 0xBC94, PartyJoin exe 0xB202, PartyLeave exe 0xB228
    private void RegisterPartyHandlers()
    {
        void On(ScriptOpcode opcode, Action handler) => _handlers[(int)opcode] = handler;

        On(ScriptOpcode.AdjustMoney, AdjustMoney);
        On(ScriptOpcode.PartyJoin, PartyJoin);
        On(ScriptOpcode.PartyLeave, PartyLeave);
    }

    /// <summary>AdjustMoney amount: adds the amount, which is negative to take, to the party's money.</summary>
    // orig: AdjustMoney exe 0xBC94 (sub_16894, matched C): sub_2C996 (exe 0x21D96, WorldRegisters.AddMoney) is called with the evaluated
    // expression, a dword; the accumulator is not touched
    private void AdjustMoney() => _world.ChangeMoney(Eval());

    /// <summary>PartyJoin character: the answer of the party service, a byte, becomes the accumulator.</summary>
    // orig: PartyJoin exe 0xB202 (sub_15E02, matched C): sub_73A90 (exe 0x6A700, PartyMembership.Join) with the expression's low word;
    // its answer is stored as an unsigned byte
    private void PartyJoin() => Memory.Accumulator = (byte)PartyMembership.Join((short)Eval());

    /// <summary>PartyLeave character: as PartyJoin, with the leaving service.</summary>
    // orig: PartyLeave exe 0xB228 (sub_15E28, matched C): sub_73AA0 (exe 0x6A710, PartyMembership.Leave)
    private void PartyLeave() => Memory.Accumulator = (byte)PartyMembership.Leave((short)Eval());
}
