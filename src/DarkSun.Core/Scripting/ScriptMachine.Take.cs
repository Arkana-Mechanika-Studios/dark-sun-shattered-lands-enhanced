using DarkSun.Core.Objects;

namespace DarkSun.Core.Scripting;

// The opcode TakeItems: takes items from a character, or from the party in turn.
public sealed partial class ScriptMachine
{
    // orig: opcode table DS:00C0: entry 0x5C is Take (sub_161B9)
    private void RegisterTakeHandler() => _handlers[(int)ScriptOpcode.TakeItems] = Take;

    /// <summary>
    /// Take count, item, giver, receiver: moves up to a count of the items with an id from the giver to the receiver; the accumulator is how many
    /// moved. For the party selector (32766) the members give in turn, each asked for the whole count, until the sum moved reaches it.
    /// </summary>
    // orig: TakeItems exe 0xB5B9 (sub_161B9, named symbolic assembly): the cursor register starts at 9999; vm_get_params(4); the third parameter, a dword,
    // is compared with 32766; if it differs one call of the far routine 4251:00A2 (sub_7445D exe 0x6B0CD) with the four parameters' low words, its
    // answer sign-extended into the accumulator; if it is the party, the accumulator (a dword) is cleared and each member sub_2A385 (exe 0x1F785)
    // gives while the accumulator, as a signed dword, is below the first parameter, adding its answer sign-extended
    // C: the count is tested against the sum as signed dwords; each member is asked for the whole count, not for what is left
    private void Take()
    {
        GetParams(4);
        if (_params[2] != ScriptSelector.Party)
        {
            Memory.Accumulator = (short)_world.Take((short)_params[0], (short)_params[1], (short)_params[2], (short)_params[3]);
            return;
        }
        Memory.Accumulator = 0;
        foreach (var member in PartyMembers())
        {
            if (Memory.Accumulator >= _params[0])
            {
                break;
            }
            Memory.Accumulator += (short)_world.Take((short)_params[0], (short)_params[1], member, (short)_params[3]);
        }
    }
}
