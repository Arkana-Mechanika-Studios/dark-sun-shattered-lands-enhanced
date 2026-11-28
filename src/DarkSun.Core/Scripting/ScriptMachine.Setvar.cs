namespace DarkSun.Core.Scripting;

// The debug opcode AssignVariable: sets the script variables from typed numbers.
public sealed partial class ScriptMachine
{
    // the kinds of global variable Setvar asks for, as the table of cs:2644 orders its four cases
    private enum SetvarKind : short
    {
        Word = 1,
        Long = 2,
        Flag = 3,
        String = 4,
    }

    /// <summary>The bytes of a global string Setvar types over: the string variable holds 42, the original takes 10.</summary>
    private const int SetvarStringBytes = 10;

    // orig: opcode table DS:00C0: entry 0x0D is Setvar (sub_168E0)
    private void RegisterSetvarHandler() => _handlers[(int)ScriptOpcode.AssignVariable] = Setvar;

    /// <summary>
    /// Setvar: asks for a kind (1 word, 2 long, 3 flag, 4 string), then an index, then the value, and stores the value in the global variable of that
    /// kind; asks again until the machine is stopped. A kind outside 1 to 4 (0 too) stores nothing.
    /// </summary>
    // orig: AssignVariable exe 0xBCE0 (sub_168E0, named symbolic assembly): a byte local cleared and never changed; the loop's test (the stop flag 3781:0326 and that
    // byte both 0) comes first and after every pass; each pass reads the kind and the index as words with sub_7490B (ReadNumber), then a jump table
    // on the kind less 1 (unsigned, 0 to 3): the word array at 3781:0347 (index * 2) takes sub_7490B, the long array at 3781:0343 (index * 4)
    // sub_74890 (ReadBigNumber), the flag bits at 3781:034B take a third word (0 clears the bit with the mask of DS:00B8, else sets it with the mask of
    // DS:00B0) and the strings at 3781:033F (index * 42) take sub_7493D (ReadLineInto) with the limit 10
    // C: the kind and the index are signed words, the index of a flag is divided and reduced with a signed division, and the offsets of the arrays
    // are 16-bit products
    // DIVERGENCE: an index outside the variable's array writes into whatever lies around it in the original; it is a fatal script error here
    private void Setvar()
    {
        while (!Stopped)
        {
            var kind = (short)AskNumber();
            if (kind == 0)
            {
                continue;
            }
            var index = (short)AskNumber();
            switch ((SetvarKind)kind)
            {
                case SetvarKind.Word:
                    ReadNumber(new ScriptCell(CellKind.GlobalWord, CheckedIndex(index)));
                    break;
                case SetvarKind.Long:
                    ReadBigNumber(new ScriptCell(CellKind.GlobalLong, CheckedIndex(index)));
                    break;
                case SetvarKind.Flag:
                    var value = (short)AskNumber();
                    Memory.Store((int)VariableKind.GlobalFlag, CheckedIndex(index), value);
                    break;
                case SetvarKind.String:
                    ReadLineInto(new ScriptCell(CellKind.GlobalString, CheckedIndex(index)), SetvarStringBytes);
                    break;
            }
        }
    }

    // the index of a variable Setvar was asked for; a negative one reaches before the array
    private static int CheckedIndex(short index) =>
        index >= 0 ? index : throw new ScriptFatalException($"Script Setvar names the variable {index}.");
}
