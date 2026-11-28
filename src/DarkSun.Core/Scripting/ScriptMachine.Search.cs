using DarkSun.Core.Objects;

namespace DarkSun.Core.Scripting;

public sealed partial class ScriptMachine
{
    private const byte SearchNext = 0x53;
    private const int SearchPathWords = 16;

    /// <summary>Search: the accumulator becomes the object system's answer to the operands' query.</summary>
    // orig: vm_op_search exe 0xABBD matched (assigns the dword result of vm_search_fields exe 0xA0C8)
    private void Search() => Memory.Accumulator = _objects.Search(ReadSearchQuery());

    /// <summary>
    /// The operands: an object expression, two raw bytes (the range's first and last field), then segments of a field
    /// byte and a test byte, each followed by an expression when the test is 4, 5 or 6 and the field's type is 0x10,
    /// 0x12, 0x13 or 0x14, with a 0x53 byte between segments.
    /// </summary>
    // orig: vm_search_fields exe 0xA0C8 (symbolic assembly; the type dispatch is the jump table cs:0B12)
    // C: a comparison test on a field of any other type still uses the value last evaluated by an earlier segment
    // (0 when none was): the original keeps it in an uninitialised local
    // C: the first segment's value is the comparison; a later segment's is appended to the path as a word
    // DIVERGENCE: the original's path array holds 16 words and a longer one overruns its locals; here that is fatal
    private ObjectSearchQuery ReadSearchQuery()
    {
        var obj = (short)Eval();
        var start = ReadByte();
        var end = ReadByte();
        var path = new List<ushort>();
        var comparison = 0;
        var pending = 0;
        var segments = 0;
        byte test;
        do
        {
            if (Peek(0) == SearchNext)
            {
                Ip++;
            }
            path.Add(ReadByte());
            test = ReadByte();
            if (ScriptSearchSyntax.IsValueTest(test))
            {
                if (ScriptSearchSyntax.ReadsExpression(_objects.FieldType(path[^1])))
                {
                    pending = Eval();
                }
                if (segments == 0)
                {
                    comparison = pending;
                }
                else
                {
                    path.Add((ushort)pending);
                }
            }
            segments++;
            if (path.Count > SearchPathWords)
            {
                throw new ScriptFatalException("Script Search has more than 16 path words.");
            }
        }
        while (Peek(0) == SearchNext);
        return new ObjectSearchQuery(obj, start, end, path, 1 - segments, test, comparison);
    }
}
