namespace DarkSun.Core.Scripting;

// The handlers of the opcodes that ask the player for a number or log a text: ReadBigNumber, ReadNumber, ReadMoney and Log. The dialogs they open
// are in ScriptMachine.InputNumbers.
public sealed partial class ScriptMachine
{
    // orig: opcode table DS:00C0: entry 0x2C is Log (sub_1564D), 0x3B ReadBigNumber (sub_15A88), 0x43 ReadNumber (sub_15DB8), 0x44 ReadMoney (sub_15DDD)
    private void RegisterInputHandlers()
    {
        _handlers[(int)ScriptOpcode.WriteLog] = LogText;
        _handlers[(int)ScriptOpcode.ReadBigNumber] = ReadBigNumberOpcode;
        _handlers[(int)ScriptOpcode.ReadNumber] = ReadNumberOpcode;
        _handlers[(int)ScriptOpcode.ReadMoney] = ReadMoneyOpcode;
    }

    /// <summary>Log text: reads the text operand and hands it to the log, which shows nothing.</summary>
    // orig: WriteLog exe 0xAA4D (sub_1564D, matched C): the string reader (ReadString, sub_16F87) fills the string buffer and its address goes to sub_74CA3
    private void LogText()
    {
        ReadString();
        Log(Memory.StringBuffer);
    }

    /// <summary>ReadBigNumber variable: asks for a number and stores it as a long, unless the operand is no variable (its result cell is the accumulator).</summary>
    // orig: ReadBigNumber exe 0xAE88 (sub_15A88, matched C): vm_get_params(1); sub_74890 (ReadBigNumber) when the first result cell is not the accumulator's address
    private void ReadBigNumberOpcode()
    {
        GetParams(1);
        if (_parameterCells[0] != ScriptCell.Accumulator)
        {
            ReadBigNumber(_parameterCells[0]);
        }
    }

    /// <summary>ReadNumber variable: asks for a number and stores its low word in the operand's cell.</summary>
    // orig: ReadNumber exe 0xB1B8 (sub_15DB8, matched C): vm_get_params(1); sub_7490B (ReadNumber) with the first result cell, the accumulator's too
    private void ReadNumberOpcode()
    {
        GetParams(1);
        ReadNumber(_parameterCells[0]);
    }

    /// <summary>ReadMoney variable: as ReadNumber, again and again while the number is above the party's money.</summary>
    // orig: ReadMoney exe 0xB1DD (sub_15DDD, matched C): vm_get_params(1); sub_748C7 (ReadMoney) with the first result cell
    private void ReadMoneyOpcode()
    {
        GetParams(1);
        ReadMoney(_parameterCells[0]);
    }
}
