using System.Buffers.Binary;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>
/// The input event queue (sub_3FE5A, sub_3FF0E, sub_3FFAC, sub_3FCAD and the thunk sub_29325): records of different lengths in one ring of bytes. The expectations
/// are worked out from the original's code; its callers' traced calls (the mouse driver's seven-word packets) have no captured ring contents.
/// </summary>
public sealed class InputQueueTests
{
    // a record: the kind word, the length word (header included), then the payload bytes
    private static byte[] Record(ushort kind, int length, byte first = 1)
    {
        var record = new byte[length];
        BinaryPrimitives.WriteUInt16LittleEndian(record, kind);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(2), (short)length);
        for (var k = 4; k < length; k++)
        {
            record[k] = (byte)(first + k);
        }
        return record;
    }

    private static byte[] Take(InputQueue queue, out short kind)
    {
        var buffer = new byte[64];
        kind = queue.Dequeue(buffer);
        return buffer[..BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(2))];
    }

    [Fact]
    public void ARecordComesBackAsItWentInWithItsKindAsTheAnswer()
    {
        var queue = new InputQueue(500);
        var mouse = Record(2, 14, 40);
        Assert.Equal(0, queue.Append(mouse));
        Assert.Equal(486, queue.Free);
        var back = Take(queue, out var kind);
        Assert.Equal(2, kind);
        Assert.Equal(mouse, back);
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void AnEmptyQueueAnswersZeroAndLeavesTheBufferAlone()
    {
        var queue = new InputQueue(100);
        var buffer = new byte[] { 9, 9, 9, 9 };
        Assert.Equal(0, queue.Dequeue(buffer));
        Assert.Equal(new byte[] { 9, 9, 9, 9 }, buffer);
    }

    [Fact]
    public void RecordsOfDifferentLengthsComeBackInOrder()
    {
        var queue = new InputQueue(100);
        var records = new[] { Record(1, 10, 1), Record(2, 14, 2), Record(3, 4, 3), Record(4, 20, 4) };
        foreach (var record in records)
        {
            Assert.Equal(0, queue.Append(record));
        }
        foreach (var record in records)
        {
            var back = Take(queue, out var kind);
            Assert.Equal(BinaryPrimitives.ReadUInt16LittleEndian(record), (ushort)kind);
            Assert.Equal(record, back);
        }
    }

    [Fact]
    public void ARecordThatDoesNotFitBeforeTheEndOfTheRingWrapsToItsStart()
    {
        var queue = new InputQueue(20);
        Assert.Equal(0, queue.Append(Record(1, 14)));
        Take(queue, out _);                              // head and tail at 14: six bytes to the end
        var second = Record(2, 14, 77);
        Assert.Equal(0, queue.Append(second));
        Assert.Equal(6, queue.Free);
        Assert.Equal(second, Take(queue, out var kind));
        Assert.Equal(2, kind);
    }

    [Fact]
    public void ARecordsHeaderMayStraddleTheEndOfTheRing()
    {
        var queue = new InputQueue(17);
        Assert.Equal(0, queue.Append(Record(1, 14)));
        Take(queue, out _);                              // head and tail at 14: the header's bytes lie at 14, 15, 16 and 0
        var second = Record(0x0201, 14, 5);
        Assert.Equal(0, queue.Append(second));
        Assert.Equal(second, Take(queue, out var kind));
        Assert.Equal(0x0201, kind);
    }

    [Fact]
    public void WhenTheHeadLiesBeyondTheTailARecordIsWrittenInOnePiece()
    {
        var queue = new InputQueue(30);
        var (a, b, c, d) = (Record(1, 14), Record(2, 10), Record(3, 8), Record(4, 10));
        queue.Append(a);
        queue.Append(b);                                 // the tail at 24
        Take(queue, out _);                              // the head at 14
        queue.Append(c);                                 // six bytes to the end, two at the start: the tail at 2
        Assert.Equal(0, queue.Append(d));                // the head (14) is beyond the tail (2): ten bytes at 2..11
        Assert.Equal(2, queue.Free);
        Assert.Equal(b, Take(queue, out _));
        Assert.Equal(c, Take(queue, out _));
        Assert.Equal(d, Take(queue, out _));
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void ARecordThatFillsTheRingToItsEndStartsTheTailOverAtZero()
    {
        var queue = new InputQueue(14);
        Assert.Equal(0, queue.Append(Record(1, 14)));
        Assert.Equal(0, queue.Free);
        Take(queue, out _);
        var next = Record(2, 14, 9);
        Assert.Equal(0, queue.Append(next));
        Assert.Equal(next, Take(queue, out _));
    }

    [Fact]
    public void ARecordLongerThanTheFreeSpaceIsRefusedAndTheQueueUnchanged()
    {
        var queue = new InputQueue(20);
        var first = Record(1, 14);
        queue.Append(first);
        Assert.Equal(-1, queue.Append(Record(2, 14)));
        Assert.Equal(InputQueue.FullError, queue.Error);
        Assert.Equal(6, queue.Free);
        Assert.Equal(first, Take(queue, out _));
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void AQueueThatIsNotInstalledRefusesBothWaysWithItsOwnError()
    {
        var appending = new InputQueue(100) { Installed = false };
        Assert.Equal(-1, appending.Append(Record(1, 10)));
        Assert.Equal(InputQueue.NotInstalledError, appending.Error);
        Assert.Equal(100, appending.Free);
        var reading = new InputQueue(100);
        reading.Append(Record(1, 10));
        reading.Installed = false;
        Assert.Equal(0, reading.Error);
        Assert.Equal(-1, reading.Dequeue(new byte[16]));
        Assert.Equal(InputQueue.NotInstalledError, reading.Error);
        Assert.Equal(90, reading.Free);
    }

    [Fact]
    public void AFlushEmptiesTheQueueAndStartsTheRingOver()
    {
        var queue = new InputQueue(30);
        queue.Append(Record(1, 14));
        queue.Append(Record(2, 10));
        Take(queue, out _);
        queue.Flush();
        Assert.True(queue.IsEmpty);
        Assert.Equal(30, queue.Free);
        Assert.Equal(0, queue.Dequeue(new byte[16]));
        // the tail is at the start again: a 30-byte record fits in one piece
        var whole = Record(3, 30);
        Assert.Equal(0, queue.Append(whole));
        Assert.Equal(whole, Take(queue, out _));
    }

    [Fact]
    public void AFlushWorksOnAQueueThatIsNotInstalledAndTheScreensThunkIsTheSameFlush()
    {
        var queue = new InputQueue(30);
        queue.Append(Record(1, 14));
        queue.Installed = false;
        queue.FlushInput();
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void TheStagedRecordIsAppendedFromTheStagingArea()
    {
        var queue = new InputQueue(100);
        var event1 = Record(5, 14, 60);
        event1.CopyTo(queue.Staged, 0);
        Assert.Equal(0, queue.AppendStaged());
        Assert.Equal(event1, Take(queue, out var kind));
        Assert.Equal(5, kind);
    }
}
