using DarkSun.Core.Objects;

namespace DarkSun.Core.Scripting;

// The opcodes that hurt the objects a selector names: DamagePercent (a percentage of their hit points) and Damage (a fixed amount). Both are one
// handler body with a flag that chooses the service.
public sealed partial class ScriptMachine
{
    // orig: the two selectors of the table at cs:0D5A (exe 0xA52A), 32766 (the party) and 32767 (nobody), and their jump targets
    private const int NoDamage = ScriptSelector.Any;

    // orig: opcode table DS:00C0: entry 0x0B is DamagePercent (sub_15036), entry 0x2D is Damage (sub_15048)
    private void RegisterDamageHandlers()
    {
        _handlers[(int)ScriptOpcode.DamagePercent] = DamagePercent;
        _handlers[(int)ScriptOpcode.DamageObject] = Damage;
    }

    /// <summary>DamagePercent selector, percent: every creature the selector names loses a percentage of its hit points.</summary>
    // orig: DamagePercent exe 0xA436 (sub_15036, matched C): sub_1505A with the flag 1
    private void DamagePercent() => DamageSelected(true);

    /// <summary>Damage selector, amount: every object the selector names takes a fixed amount of damage.</summary>
    // orig: DamageObject exe 0xA448 (sub_15048, matched C): sub_1505A with the flag 0
    private void Damage() => DamageSelected(false);

    /// <summary>
    /// The body of both: two parameters, then the damage service for each object the first names. The party selector (32766) walks the party
    /// from 9999; 32767 names nobody; any other nonnegative value is the one object (its low word); a negative value is an external id, and each
    /// object with it is hit in turn.
    /// </summary>
    // orig: sub_1505A exe 0xA45A (named symbolic assembly): the cursor register starts at 9999; vm_get_params(2); the first parameter, a dword, is
    // compared with the two selectors of cs:0D5A; the party case enters the walk of sub_2A385 (exe 0x1F785) at its fetch, so the first call of
    // the service is for the first member; for any other value, a dword test for a negative sign decides between one call with the parameter's
    // low word and the walk of sub_2A3ED (exe 0x1F7ED) from the cursor, which passes the handle it found and asks again from the next one
    // C: the amount is the second parameter's low word, whichever the service reads it as; the sign test is on the whole dword, the handle is its low word
    internal void DamageSelected(bool percent)
    {
        GetParams(2);
        var amount = (short)_params[1];
        switch (_params[0])
        {
            case ScriptSelector.Party:
                foreach (var member in PartyMembers())
                {
                    HurtObject(percent, member, amount);
                }
                break;
            case NoDamage:
                break;
            case >= 0:
                HurtObject(percent, (short)_params[0], amount);
                break;
            default:
                for (var cursor = _objects.NextWithExternalId(ObjectStore.NoObject, (short)_params[0]); cursor != ObjectStore.NoObject;
                    cursor = _objects.NextWithExternalId(cursor + 1, (short)_params[0]))
                {
                    HurtObject(percent, cursor, amount);
                }
                break;
        }
    }

    /// <summary>The service one object is hurt by: the percentage service with the flag, the fixed one without.</summary>
    // orig: sub_15136 exe 0xA536 (named symbolic assembly; the flag, then three words, the last of them 0 and unused): the overlay stub 4251:003E
    // (sub_74A82, PercentDamage.Apply) when the flag is not 0, else 4251:0039 (sub_749EA, ScriptDamage.Apply), each with the selector, the amount
    // and the word
    private void HurtObject(bool percent, int target, short amount)
    {
        if (percent)
        {
            _world.PercentDamage(target, amount);
        }
        else
        {
            _world.Damage(target, amount);
        }
    }
}
