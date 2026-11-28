using DarkSun.Core.Objects;

namespace DarkSun.Core.Scripting;

// The opcodes that ask the world a yes or no: NearestObject, the two rolls and Drop.
public sealed partial class ScriptMachine
{
    private const int AllItems = ScriptSelector.Any;
    private const int NoDrop = ScriptSelector.Any;

    // orig: NearestObject exe 0xA639, RollSkill exe 0xB367, RollAbility exe 0xB413, DropItems exe 0xAA75
    private void RegisterRollHandlers()
    {
        void On(ScriptOpcode opcode, Action handler) => _handlers[(int)opcode] = handler;

        On(ScriptOpcode.NearestObject, NearestObject);
        On(ScriptOpcode.DropItems, Drop);
        On(ScriptOpcode.RollSkill, RollSkill);
        On(ScriptOpcode.RollAbility, RollAbility);
    }

    /// <summary>NearestObject a, b: 1 when the two objects are next to each other (the distance between them is 0 or 1), else 0.</summary>
    // orig: NearestObject exe 0xA639 (sub_15239, named symbolic assembly): vm_get_params(2), then the near helper sub_17C52 exe 0xD052 with the
    // two parameters' low words; its answer (AL, zero-extended) is the accumulator
    private void NearestObject()
    {
        GetParams(2);
        Memory.Accumulator = NextTo((short)_params[0], (short)_params[1]) ? 1 : 0;
    }

    /// <summary>Whether the distance world_get_range gives from an object to the nearest object a selector names is 1 or less.</summary>
    // orig: sub_17C52 exe 0xD052 (matched C): world_get_range (exe 0x1F640) compared as an unsigned word, so 999 (none) is not near
    internal bool NextTo(int source, int selector) => (ushort)_world.GetRange(source, selector) <= 1;

    /// <summary>
    /// RollSkill actor, difficulty, skill: a skill roll of the actor, or of each party member in turn (actor 32766) until one succeeds;
    /// the accumulator is the last roll's byte (1 for a success).
    /// </summary>
    // orig: RollSkill exe 0xB367 (sub_15F67, named symbolic assembly): the accumulator is cleared before the parameters are read; the
    // party walk starts from 9999 and stops at the first success or at 9999
    private void RollSkill() => Roll(_world.SkillRoll);

    /// <summary>RollAbility actor, difficulty, ability: as RollSkill, with an ability roll.</summary>
    // orig: RollAbility exe 0xB413 (sub_16013): the same body as RollSkill with the far routine 4251:0093 (exe 0x6AA2D)
    private void RollAbility() => Roll(_world.StatRoll);

    // the parameters are passed on as words, the answer is a byte
    private void Roll(Func<int, int, int, int> roll)
    {
        Memory.Accumulator = 0;
        GetParams(3);
        if (_params[0] != ScriptSelector.Party)
        {
            Memory.Accumulator = (byte)roll((short)_params[0], (short)_params[1], (short)_params[2]);
            return;
        }
        var member = ObjectStore.NoObject;
        while (Memory.Accumulator == 0 && (member = _world.NextPartyMember(member)) != ObjectStore.NoObject)
        {
            Memory.Accumulator = (byte)roll(member, (short)_params[1], (short)_params[2]);
        }
    }

    /// <summary>
    /// Drop count, item, selector: puts items on the ground. For a selector of 32766 each party member in turn drops until the count is
    /// met (every member when the count is 0x7FFF); 32767 drops nothing; any other selector is the one to drop. The accumulator is the
    /// last answer's byte.
    /// </summary>
    // orig: DropItems exe 0xAA75 (sub_15675, named symbolic assembly): a dword switch on the third parameter with the cases 32766 (the party
    // walk, from 9999) and 32767 (nothing), else one call of the far routine 4251:0066 (exe 0x6A720) with the three low words; in the
    // walk a member is asked while the accumulator is still 0, or always when the count is 0x7FFF
    private void Drop()
    {
        Memory.Accumulator = 0;
        GetParams(3);
        switch (_params[2])
        {
            case ScriptSelector.Party:
                foreach (var member in PartyMembers())
                {
                    if (Memory.Accumulator != 0 && _params[0] != AllItems)
                    {
                        break;
                    }
                    Memory.Accumulator = (byte)_world.Drop((short)_params[0], (short)_params[1], member);
                }
                break;
            case NoDrop:
                break;
            default:
                Memory.Accumulator = (byte)_world.Drop((short)_params[0], (short)_params[1], (short)_params[2]);
                break;
        }
    }
}
