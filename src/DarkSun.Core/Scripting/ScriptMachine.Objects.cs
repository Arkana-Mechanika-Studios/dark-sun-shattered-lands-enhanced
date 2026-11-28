using DarkSun.Core.Objects;

namespace DarkSun.Core.Scripting;

// The opcodes that change several objects or give out experience: SetRecordField and Award.
// orig: sub_17166 exe 0xC566 (gap-audit mapped)
public sealed partial class ScriptMachine
{
    private const int NameSlotReferences = 0x8000;
    private const int NoAward = ScriptSelector.Any;

    /// <summary>
    /// SetRecordField reference, value: stores the value at a field path of an object. A reference word above 0x8000 names the object
    /// in a name slot; a word of 0 stores it for each party member after the one the reference names (handle 0); any other word
    /// below 0x8000 stores it for every object whose external id is the word's negative. A word of exactly 0x8000 does nothing
    /// (and reads no operands).
    /// </summary>
    // orig: SetRecordField exe 0xAF1E matched; the reference reader exe 0xC79C and the store exe 0xC750 (the ones LoadCell's
    // complex destination uses), the party walk exe 0x1F785, the id walk exe 0x1F7ED
    // C: the value is read after the reference, and left in the accumulator
    // C: the party store starts from the object the reference names (object 0 for a word of 0), so the first member is skipped
    // DIVERGENCE: a reference word that names a name slot holding no object leaves the original's locals unset; it is fatal here
    private void SetRecord()
    {
        var word = Peek(0) * 256 + Peek(1);
        if (word == NameSlotReferences)
        {
            return;
        }
        var (obj, fields) = ReadComplexReference() ?? throw new ScriptFatalException("Script SetRecordField names a name slot that holds no object.");
        Memory.Accumulator = Eval();
        var value = Memory.Accumulator;
        if (word > NameSlotReferences)
        {
            StoreObject(obj, fields, value);
        }
        else if (word == 0)
        {
            foreach (var member in PartyMembers(obj))
            {
                StoreObject(member, fields, value);
            }
        }
        else
        {
            for (obj = _objects.NextWithExternalId(obj, -word); obj != ObjectStore.NoObject; obj = _objects.NextWithExternalId(obj + 1, -word))
            {
                StoreObject(obj, fields, value);
            }
        }
    }

    /// <summary>The party members in the world's order, after <paramref name="after"/> (the first when it is <see cref="ObjectStore.NoObject"/>); each next one is asked for only when the loop asks for it.</summary>
    private IEnumerable<int> PartyMembers(int after = ObjectStore.NoObject)
    {
        for (var member = _world.NextPartyMember(after); member != ObjectStore.NoObject; member = _world.NextPartyMember(member))
        {
            yield return member;
        }
    }

    /// <summary>Give count, item, receiver, giver: moves items between objects; the answer is how many moved.</summary>
    // orig: GiveItems exe 0xADCE matched (sub_159CE): the four parameters' low words and -2 go to sub_744B1 exe 0x6B121, whose result is
    // the accumulator, sign-extended
    private void Give()
    {
        GetParams(4);
        Memory.Accumulator = (short)_world.Give((short)_params[0], (short)_params[1], (short)_params[2], (short)_params[3]);
    }

    /// <summary>NextHeldItem container, previous: finds the next item the container holds; the answer is 1 when there is one.</summary>
    // orig: NextHeldItem exe 0xABDA matched (sub_157DA): the answer of sub_2C6BE exe 0x21ABE is compared with 9999
    private void NextHeldItem()
    {
        GetParams(2);
        Memory.Accumulator = _world.NextThing((short)_params[0], (short)_params[1]) != ObjectStore.NoObject ? 1 : 0;
    }

    /// <summary>
    /// Award who, points: gives experience to an actor, or to each party member when who is 32766; 32767 gives none.
    /// </summary>
    // orig: GrantExperience exe 0xA8BC (symbolic assembly: a dword compare of P0 against the pair 32766, 32767, then the award routine
    // with the member and P1's low word)
    private void Award()
    {
        GetParams(2);
        switch (_params[0])
        {
            case ScriptSelector.Party:
                foreach (var member in PartyMembers())
                {
                    _world.AwardExperience(member, (short)_params[1]);
                }
                break;
            case NoAward:
                break;
            default:
                _world.AwardExperience((short)_params[0], (short)_params[1]);
                break;
        }
    }
}
