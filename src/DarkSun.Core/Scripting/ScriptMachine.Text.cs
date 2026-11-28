namespace DarkSun.Core.Scripting;

// The opcodes that ask a question of two texts: CompareText and MatchText.
public sealed partial class ScriptMachine
{
    // orig: MatchText exe 0xB53C
    private void RegisterTextHandlers()
    {
        _handlers[(int)ScriptOpcode.CompareText] = CompareText;
        _handlers[(int)ScriptOpcode.MatchText] = MatchText;
    }

    /// <summary>
    /// CompareText a, b: 1 when the two texts are the same, else 0. A parameter that is the accumulator itself is not a text: the answer
    /// stays 0.
    /// </summary>
    // orig: CompareText exe 0xB4BF (sub_160BF, matched C): the accumulator is cleared before vm_get_params(2); each result sink is compared
    // with the accumulator's address (3781:031B) as a far pointer; the libc strcmp (<c>_strcmp_0</c>) answering 0 sets the accumulator to 1
    // C: strcmp compares up to the first zero byte, so two texts are the same exactly when their bytes up to it are
    private void CompareText()
    {
        Memory.Accumulator = 0;
        GetParams(2);
        if (_parameterCells[0] == ScriptCell.Accumulator || _parameterCells[1] == ScriptCell.Accumulator)
        {
            return;
        }
        if (Memory.Text(_parameterCells[0]).SequenceEqual(Memory.Text(_parameterCells[1])))
        {
            Memory.Accumulator = 1;
        }
    }

    /// <summary>
    /// MatchText a, b: 1 when the text of the first parameter contains the text of the second, else 0. A parameter that is the
    /// accumulator itself is not a text: the answer stays 0.
    /// </summary>
    // orig: MatchText exe 0xB53C (sub_1613C, named symbolic assembly): the accumulator is cleared before vm_get_params(2); each result
    // sink is compared with the accumulator's address (3781:031B) as a far pointer; the libc _strstr (exe 0x393E, <c>strstr(first, second)</c>)
    // decides, and the accumulator is stored as a dword
    // C: strstr with an empty second text finds it at the start, so an empty text is contained in any text
    private void MatchText()
    {
        Memory.Accumulator = 0;
        GetParams(2);
        if (_parameterCells[0] == ScriptCell.Accumulator || _parameterCells[1] == ScriptCell.Accumulator)
        {
            return;
        }
        if (Memory.Text(_parameterCells[0]).IndexOf(Memory.Text(_parameterCells[1])) >= 0)
        {
            Memory.Accumulator = 1;
        }
    }
}
