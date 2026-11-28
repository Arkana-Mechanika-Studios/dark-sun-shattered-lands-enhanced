namespace DarkSun.Core.Scripting;

// The number dialogs of the input opcodes: the same typed-line dialog as ReadText (TextWindow.ReadLine, sub_74975), read as a number.
public sealed partial class ScriptMachine
{
    /// <summary>The bytes of the dialog buffer the number functions read: the edit control copies 79 characters and a terminator.</summary>
    private const int NumberBytes = 0x4F;

    /// <summary>Asks the player for a line and stores the number it reads in a cell as a long (ReadBigNumber).</summary>
    // orig: sub_74890 exe 0x6B500 (matched, overlay 173; the handler sub_15A88 calls it unless its result cell is the accumulator): sub_74975 (the
    // dialog), a copy of 80 bytes of its buffer to a local string and sub_1231D (atol, LegacyNumber.ParseLong), stored through the pointer as a long
    public void ReadBigNumber(ScriptCell cell) => Memory.Write(cell, CellWidth.Long, AskNumber());

    /// <summary>Asks the player for a line and stores the low word of the number it reads in a cell (ReadNumber).</summary>
    // orig: sub_7490B exe 0x6B57B (matched, overlay 173; the handler sub_15DB8 calls it with any result cell, the accumulator too): the same
    // dialog and atol as sub_74890, stored through the pointer as a word
    public void ReadNumber(ScriptCell cell) => Memory.Write(cell, CellWidth.Word, AskNumber());

    /// <summary>Asks the player for a line and stores the low word of the number it reads in a cell, again and again while it is above the party's money.</summary>
    // orig: sub_748C7 exe 0x6B537 (matched, overlay 173; the handler sub_15DDD calls it): the dialog, atol and word store of sub_7490B in a do/while
    // whose condition is the stored word, read back as a signed word, above the dword at 3781:0357 (the party's money)
    // C: the word is stored on every pass, over the limit or not; a negative number always passes
    public void ReadMoney(ScriptCell cell)
    {
        do
        {
            Memory.Write(cell, CellWidth.Word, AskNumber());
        }
        while ((short)Memory.Read(cell, CellWidth.Word) > Memory.Names.Read(ScriptNameSlot.Money));
    }

    /// <summary>The Log opcode's output for a string: none.</summary>
    // orig: sub_74CA3 exe 0x6B913 (matched, overlay 173; the handler sub_1564D passes it the string it read): the string's first byte goes to the
    // overlay-resident sub_res_1a2f1, an empty routine, so nothing is logged
    public static void Log(ReadOnlySpan<byte> text)
    {
    }

    // the dialog and the number of sub_74890, sub_7490B and sub_748C7 (sub_74975, then atol)
    private int AskNumber()
    {
        var line = _text.ReadLine();
        return LegacyNumber.ParseLong(line.AsSpan(0, Math.Min(line.Length, NumberBytes)));
    }
}
