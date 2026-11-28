using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Host.Sdl;

namespace DarkSun.Host.Tests;

/// <summary>
/// The SDL keyboard and mouse translation into the original's input driver records, read back through the ported queue as GuiPoll reads them. The record layouts are worked out
/// from the driver code (keyboard handler exe 0x35625, mouse callback exe 0x3573D); no capture of the ring exists.
/// </summary>
public sealed class SdlInputTests
{
    private const int A = 4, Enter = 40, Esc = 41, Tab = 43, Space = 44, F1 = 58, F11 = 68, Right = 79, Up = 82, Digit1 = 30, Keypad4 = 92, Keypad5 = 93;
    private const ushort LShift = 0x1, LCtrl = 0x40, LAlt = 0x100, Caps = 0x2000, Num = 0x1000;

    private static ushort[] Next(InputQueue queue)
    {
        var buffer = new byte[32];
        var kind = queue.Dequeue(buffer);
        Assert.NotEqual(0, kind);
        var words = new ushort[BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(2)) / 2];
        for (var k = 0; k < words.Length; k++)
        {
            words[k] = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(2 * k));
        }
        return words;
    }

    private static ushort Key(int scancode, ushort mod = 0)
    {
        var queue = new InputQueue(500);
        var input = new SdlInput(queue, SdlInput.ShiftState(mod));
        Assert.True(input.Key(scancode, mod, true));
        var record = Next(queue);
        Assert.Equal(new ushort[] { 1, 10, 0 }, record[..3]);
        Assert.Equal(SdlInput.ShiftState(mod), record[4]);
        return record[3];
    }

    [Fact]
    public void AKeyIsAScanCodeAndAsciiRecordOfTenBytes()
    {
        var queue = new InputQueue(500);
        var input = new SdlInput(queue);

        Assert.True(input.Key(A, 0, true));

        Assert.Equal(new ushort[] { 1, 10, 0, 0x1E61, 0 }, Next(queue));
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void AKeyReleaseMakesNoRecord()
    {
        var queue = new InputQueue(500);
        Assert.False(new SdlInput(queue).Key(A, 0, false));
        Assert.True(queue.IsEmpty);
    }

    [Theory]
    [InlineData(Esc, 0, 0x011B)]
    [InlineData(Enter, 0, 0x1C0D)]
    [InlineData(Space, 0, 0x3920)]
    [InlineData(Tab, 0, 0x0F09)]
    [InlineData(Tab, LShift, 0x0F00)]
    [InlineData(A, LShift, 0x1E41)]
    [InlineData(A, Caps, 0x1E41)]
    [InlineData(A, Caps | LShift, 0x1E61)]
    [InlineData(A, LCtrl, 0x1E01)]
    [InlineData(A, LAlt, 0x1E00)]
    [InlineData(Digit1, 0, 0x0231)]
    [InlineData(Digit1, LShift, 0x0221)]
    [InlineData(Digit1, LAlt, 0x7800)]
    [InlineData(F1, 0, 0x3B00)]
    [InlineData(F1, LShift, 0x5400)]
    [InlineData(F1, LCtrl, 0x5E00)]
    [InlineData(F1, LAlt, 0x6800)]
    [InlineData(F11, 0, 0x8500)]
    [InlineData(Up, 0, 0x4800)]
    [InlineData(Right, 0, 0x4D00)]
    [InlineData(Right, LCtrl, 0x7400)]
    [InlineData(Keypad4, 0, 0x4B00)]
    [InlineData(Keypad4, Num, 0x4B34)]
    [InlineData(Keypad5, 0, 0x4C00)]
    public void KeysGetTheBiosKeyWord(int scancode, int mod, int expected) => Assert.Equal(expected, Key(scancode, (ushort)mod));

    [Fact]
    public void ModifierKeysMakeShiftChangeRecordsOfPressAndRelease()
    {
        var queue = new InputQueue(500);
        var input = new SdlInput(queue);

        Assert.True(input.Key(225, LShift, true));           // left shift down
        Assert.Equal(new ushort[] { 1, 10, 0, 0x0002, 2 }, Next(queue));
        Assert.True(input.Key(225, 0, false));               // and up
        Assert.Equal(new ushort[] { 1, 10, 0, 0x0802, 0 }, Next(queue));
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void ALetterWithAShiftChangeAppendsTheShiftRecordFirst()
    {
        var queue = new InputQueue(500);
        var input = new SdlInput(queue);

        input.Key(A, LShift, true);

        Assert.Equal(0x0002, Next(queue)[3]);
        Assert.Equal(0x1E41, Next(queue)[3]);
    }

    [Fact]
    public void AKeyWithNoBiosValueMakesNoRecord()
    {
        var queue = new InputQueue(500);
        Assert.False(new SdlInput(queue).Key(70, 0, true));  // print screen
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void TheMouseRecordIsFourteenBytesWithPositionAndCondition()
    {
        var queue = new InputQueue(500);
        var input = new SdlInput(queue);

        Assert.True(input.Button(SdlNative.ButtonLeft, true, 101, 50));

        // the pointer moved with the press: x on the granularity of 2, the condition in both words the callback saves
        Assert.Equal(new ushort[] { 2, 14, 0, 100, 50, SdlInput.LeftPress | SdlInput.Moved, SdlInput.LeftPress | SdlInput.Moved }, Next(queue));
        Assert.True(input.Button(SdlNative.ButtonLeft, false, 100, 50));
        Assert.Equal(new ushort[] { 2, 14, 0, 100, 50, SdlInput.LeftRelease, SdlInput.LeftRelease }, Next(queue));
    }

    [Fact]
    public void MotionAndRightButtonConditions()
    {
        var queue = new InputQueue(500);
        var input = new SdlInput(queue);

        Assert.True(input.Move(10, 20));
        Assert.Equal(SdlInput.Moved, Next(queue)[6]);
        Assert.False(input.Move(11, 20));                    // the same reported position
        Assert.True(input.Button(SdlNative.ButtonRight, true, 10, 20));
        Assert.Equal(SdlInput.RightPress, Next(queue)[6]);
        Assert.True(input.Button(SdlNative.ButtonRight, false, 10, 20));
        Assert.Equal(SdlInput.RightRelease, Next(queue)[6]);
    }

    [Fact]
    public void ThePointerIsClampedToTheScreen()
    {
        var queue = new InputQueue(500);
        var input = new SdlInput(queue);

        input.Move(-30, 999);
        var record = Next(queue);
        Assert.Equal(0, record[3]);
        Assert.Equal(199, record[4]);
        input.Move(5000, -4);
        record = Next(queue);
        Assert.Equal(318, record[3]);
        Assert.Equal(0, record[4]);
    }

    [Fact]
    public void RecordsOfDifferentLengthsShareTheQueueInOrderAndAFullQueueDropsTheRest()
    {
        var queue = new InputQueue(30);
        var input = new SdlInput(queue);

        Assert.True(input.Key(A, 0, true));                  // 10
        Assert.True(input.Move(4, 4));                       // 14
        Assert.False(input.Key(A, 0, true));                 // 10 does not fit in the 6 left
        Assert.Equal(1, input.Dropped);
        Assert.Equal(0x1E61, Next(queue)[3]);
        Assert.Equal(SdlInput.Moved, Next(queue)[6]);
    }

    [Fact]
    public void DisabledDeliveryAppendsNothing()
    {
        var queue = new InputQueue(500);
        var input = new SdlInput(queue) { KeysEnabled = false, MouseEnabled = false };

        Assert.False(input.Key(A, 0, true));
        Assert.False(input.Move(50, 50));
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void PlacingThePointerMovesItWithoutARecordAndSoTheNextMoveIsRelativeToIt()
    {
        var queue = new InputQueue(500);
        var input = new SdlInput(queue);
        Assert.Equal((160, 100), input.Pointer);

        input.Place(41, 300);

        Assert.Equal((40, 199), input.Pointer);   // x on the driver's granularity of 2, y held to the screen
        Assert.True(queue.IsEmpty);
        Assert.True(input.Move(50, 50));
        Assert.Equal(1, Next(queue)[5] & 1);
    }
}
