using System.Text;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The number dialogs ReadBigNumber (sub_74890), ReadNumber (sub_7490B), ReadMoney (sub_748C7), Log (sub_74CA3) and the number reading they share,
/// from the original's code (no oracle capture holds them).
/// </summary>
public sealed class ScriptInputOpcodeTests
{
    private static readonly ScriptCell Long3 = new(CellKind.GlobalLong, 3);
    private static readonly ScriptCell Word1 = new(CellKind.GlobalWord, 1);

    private static (WorldRegisters Names, ScriptMachine Machine, SilentText Text) Game(params string[] lines)
    {
        var text = new SilentText();
        foreach (var line in lines)
        {
            text.Lines.Enqueue(Encoding.Latin1.GetBytes(line));
        }
        var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]);
        var names = new WorldRegisters();
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), names,
            new TriggerTable(0), new LoggedScriptWorld(_ => { }));
        var machine = new ScriptMachine(new ScriptMachineTests.Library([]), new ScriptHost(names, store, text, world, () => 0));
        return (names, machine, text);
    }

    [Theory]
    [InlineData("12345678", 12345678)]
    [InlineData("  -7", -7)]
    [InlineData("+9", 9)]
    [InlineData("12abc", 12)]
    [InlineData("abc", 0)]
    [InlineData("", 0)]
    [InlineData("-", 0)]
    [InlineData("- 5", 0)]
    [InlineData("\t\n 42", 42)]
    [InlineData("0042", 42)]
    [InlineData("2147483647", int.MaxValue)]
    [InlineData("-2147483648", int.MinValue)]
    [InlineData("4294967297", 1)]
    [InlineData("-4294967297", -1)]
    [InlineData("99999999999", 1215752191)]
    public void TheNumberIsReadLikeTheCLibraryDoes(string text, int expected) =>
        Assert.Equal(expected, LegacyNumber.ParseLong(Encoding.Latin1.GetBytes(text)));

    [Fact]
    public void TheNumberEndsAtTheFirstZeroByte() =>
        Assert.Equal(12, LegacyNumber.ParseLong([(byte)'1', (byte)'2', 0, (byte)'3']));

    [Fact]
    public void InputBignumStoresTheNumberInTheLongVariable()
    {
        var (_, machine, text) = Game("12345678");
        machine.ReadBigNumber(Long3);
        Assert.Equal(12345678, machine.Variables.GlobalLongs[3]);
        Assert.Equal(0, machine.Variables.GlobalLongs[2]);
        Assert.Empty(text.Lines);
    }

    [Fact]
    public void InputBignumKeepsAllThirtyTwoBitsOfANegativeNumber()
    {
        var (_, machine, _) = Game("-70000");
        machine.ReadBigNumber(Long3);
        Assert.Equal(-70000, machine.Variables.GlobalLongs[3]);
    }

    [Fact]
    public void InputNumberStoresTheLowWordOfTheNumber()
    {
        var (_, machine, _) = Game("70000");
        machine.ReadNumber(Word1);
        Assert.Equal(unchecked((short)70000), machine.Variables.GlobalWords[1]);          // 0x1170
    }

    [Fact]
    public void InputNumberWritesTheAccumulatorsLowWordLeavingTheRest()
    {
        var (_, machine, _) = Game("-2");
        machine.Memory.Accumulator = 0x12345678;
        machine.ReadNumber(ScriptCell.Accumulator);
        Assert.Equal(0x1234FFFE, machine.Accumulator);
    }

    [Theory]
    [InlineData(500, new[] { "300" }, 300)]
    [InlineData(500, new[] { "500" }, 500)]
    [InlineData(500, new[] { "501", "9999", "250" }, 250)]
    [InlineData(500, new[] { "-5" }, -5)]
    [InlineData(0, new[] { "1", "0" }, 0)]
    public void InputMoneyAsksAgainWhileTheNumberIsAboveTheMoney(int money, string[] lines, int expected)
    {
        var (names, machine, text) = Game(lines);
        names.Write(0x2A, money);
        machine.ReadMoney(Word1);
        Assert.Equal(expected, machine.Variables.GlobalWords[1]);
        Assert.Empty(text.Lines);                                                         // every line was asked, none was left
    }

    [Fact]
    public void InputMoneyComparesTheStoredWordNotTheTypedNumber()
    {
        // 65536 + 5 is stored as the word 5, which the money 10 allows
        var (names, machine, _) = Game("65541");
        names.Write(0x2A, 10);
        machine.ReadMoney(Word1);
        Assert.Equal(5, machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void InputMoneyReadsTheWordSignedSoALargeNumberCanFallBelowTheMoney()
    {
        // 40000 is the word -25536: below any money, so it passes
        var (names, machine, _) = Game("40000");
        names.Write(0x2A, 10);
        machine.ReadMoney(Word1);
        Assert.Equal(unchecked((short)40000), machine.Variables.GlobalWords[1]);
    }

    [Fact]
    public void InputMoneyStoresTheWordOnEveryPassAndLeavesTheLastOne()
    {
        var (names, machine, text) = Game("600", "700", "20");
        names.Write(0x2A, 100);
        machine.ReadMoney(Word1);
        Assert.Equal(20, machine.Variables.GlobalWords[1]);
        Assert.Empty(text.Lines);
    }
}
