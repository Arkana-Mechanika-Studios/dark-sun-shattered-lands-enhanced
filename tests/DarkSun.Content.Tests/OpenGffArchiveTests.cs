using System.Buffers.Binary;
using DarkSun.Content.Gff;

namespace DarkSun.Content.Tests;

/// <summary>
/// The archive held open for change: the free list (release and best fit), the directory reload, the chunk delete and the archive search order. The original has no
/// cases for these; the expectations are read from the matched C and the symbolic assembly of sub_3407B.
/// </summary>
public sealed class OpenGffArchiveTests
{
    private static readonly GffTag Text = GffTag.Parse("TEXT");
    private static readonly GffTag Pal = GffTag.Parse("PAL ");

    // chunk 1 at 28 (3 bytes), chunk 2 at 31 (5), chunk 3 at 36 (4), the directory at 40
    private static (OpenGffArchive Archive, MemoryStream File) Open(uint flags = 0, int capacity = 64, ushort archiveFlags = OpenGffArchive.Writable)
    {
        var built = new GffBuilder()
            .Add(Text, 1, new byte[3])
            .Add(Text, 2, new byte[5])
            .Add(Text, 3, new byte[4])
            .Add(Pal, 9, new byte[2])
            .Build(flags);
        var file = new MemoryStream();
        file.Write(built.ToBytes());
        return (OpenGffArchive.Open(file, capacity, archiveFlags), file);
    }

    private static GffArchive Reparse(MemoryStream file) => GffArchive.Parse(file.ToArray());

    [Fact]
    public void ReleasingTheLastRangeMovesTheDataEndDown()
    {
        var (archive, _) = Open(capacity: 0);
        var end = archive.Header.DirectoryOffset;
        var length = archive.Header.DirectoryLength;

        // PAL chunk 9 is the last: 2 bytes ending at the data end; no spare room is needed
        Assert.Equal(0, archive.ReleaseRange(end - 2, 2));

        Assert.Equal(end - 2, archive.Header.DirectoryOffset);
        Assert.Equal(length, archive.Header.DirectoryLength);
        Assert.Equal(0, archive.FreeCount);
        Assert.True(archive.Dirty);
    }

    [Fact]
    public void ARangeInTheMiddleBecomesASortedFreeEntry()
    {
        var (archive, _) = Open();
        var length = archive.Header.DirectoryLength;

        Assert.Equal(0, archive.ReleaseRange(300, 10));
        Assert.Equal(0, archive.ReleaseRange(100, 10));
        Assert.Equal(0, archive.ReleaseRange(200, 10));

        Assert.Equal(3, archive.FreeCount);
        Assert.Equal([(100u, 10u), (200u, 10u), (300u, 10u)], Enumerable.Range(0, 3).Select(archive.FreeRange));
        Assert.Equal(length + 24, archive.Header.DirectoryLength);
        Assert.Equal(64 - 24, archive.Capacity);
    }

    [Fact]
    public void ARangeJoinsTheEntryBeforeItWhenItContinuesIt()
    {
        var (archive, _) = Open();
        archive.ReleaseRange(100, 10);
        archive.ReleaseRange(300, 10);

        Assert.Equal(0, archive.ReleaseRange(110, 5));

        Assert.Equal([(100u, 15u), (300u, 10u)], Enumerable.Range(0, 2).Select(archive.FreeRange));
    }

    [Fact]
    public void ARangeJoinsTheEntryAfterItWhenItEndsWhereThatBegins()
    {
        var (archive, _) = Open();
        archive.ReleaseRange(100, 10);
        archive.ReleaseRange(300, 10);

        Assert.Equal(0, archive.ReleaseRange(290, 10));

        Assert.Equal([(100u, 10u), (290u, 20u)], Enumerable.Range(0, 2).Select(archive.FreeRange));
    }

    [Fact]
    public void ARangeBetweenTwoEntriesJoinsOnlyTheOneBeforeIt()
    {
        var (archive, _) = Open();
        archive.ReleaseRange(100, 10);
        archive.ReleaseRange(120, 10);

        Assert.Equal(0, archive.ReleaseRange(110, 10));

        Assert.Equal([(100u, 20u), (120u, 10u)], Enumerable.Range(0, 2).Select(archive.FreeRange));
    }

    [Fact]
    public void ARangeBeforeTheFirstEntryGoesToIndexZero()
    {
        var (archive, _) = Open();
        archive.ReleaseRange(200, 10);

        archive.ReleaseRange(100, 10);

        Assert.Equal([(100u, 10u), (200u, 10u)], Enumerable.Range(0, 2).Select(archive.FreeRange));
    }

    [Fact]
    public void WithoutSpareRoomOnlyTheDataEndCanMove()
    {
        var (archive, _) = Open(capacity: 4);
        archive.ReleaseRange(100, 10);
        // not even a joining range is accepted: the spare-room test comes first
        Assert.Equal(-1, archive.ReleaseRange(100, 10));
        Assert.Equal(-1, archive.ReleaseRange(110, 5));
        Assert.Equal(0, archive.FreeCount);
        Assert.False(archive.Dirty);
    }

    [Fact]
    public void ARangeWithRoomForOneMoreEntryStillFits()
    {
        var (archive, _) = Open(capacity: 8);

        Assert.Equal(0, archive.ReleaseRange(100, 10));
        Assert.Equal(0, archive.Capacity);
        // a second range that would need an entry is refused, and so is a join
        Assert.Equal(-1, archive.ReleaseRange(200, 10));
        Assert.Equal(-1, archive.ReleaseRange(110, 5));
    }

    [Fact]
    public void BestFitTakesAnExactSizeThenTheSmallestLarger()
    {
        var (archive, _) = Open();
        archive.ReleaseRange(100, 30);
        archive.ReleaseRange(200, 20);
        archive.ReleaseRange(300, 25);
        archive.ReleaseRange(400, 20);

        Assert.Equal(new FreeFit(200, true, 1), archive.FindFreeRange(20));
        Assert.Equal(new FreeFit(300, true, 2), archive.FindFreeRange(21));
        Assert.Equal(new FreeFit(100, true, 0), archive.FindFreeRange(26));
        Assert.Equal(new FreeFit(archive.Header.DirectoryOffset, false, 0), archive.FindFreeRange(31));
        Assert.Equal(4, archive.FreeCount);
    }

    [Fact]
    public void BestFitWithAnEmptyListIsTheDataEnd()
    {
        var (archive, _) = Open();
        Assert.Equal(new FreeFit(archive.Header.DirectoryOffset, false, 0), archive.FindFreeRange(1));
    }

    [Fact]
    public void BestFitRefusesAnArchiveWhoseHeaderIsNotGffi()
    {
        var (archive, _) = Open();
        var broken = new OpenGffArchive(new MemoryStream(), archive.Header with { Magic = Text }, archive.DirectoryBuffer, archive.Capacity);

        Assert.Equal(new FreeFit(0, false, 0), broken.FindFreeRange(1));
    }

    [Fact]
    public void DeletingAMiddleChunkFreesItsRangeAndShrinksTheDirectory()
    {
        var (archive, file) = Open();
        var set = new GffArchiveSet { Active = archive, Head = archive };
        var length = archive.Header.DirectoryLength;

        Assert.Equal(0, set.DeleteChunk(Text, 2));

        // the 5-byte range at 31 is a free entry (+8), the 12-byte chunk record is gone (-12)
        Assert.Equal(0, set.LastError);
        Assert.Equal(length - 4, archive.Header.DirectoryLength);
        Assert.Equal(64 - 8 + 12, archive.Capacity);
        Assert.Equal((31u, 5u), archive.FreeRange(0));
        Assert.True(archive.Dirty);
        // not a write-through archive: the file has not changed
        Assert.Equal([1, 2, 3], Reparse(file).Chunks(Text).Select(c => c.Id));
    }

    [Fact]
    public void DeletingTheLastChunkMovesTheDataEndAndLeavesTheFreeListEmpty()
    {
        var (archive, _) = Open();
        var set = new GffArchiveSet { Active = archive };
        var end = archive.Header.DirectoryOffset;

        Assert.Equal(0, set.DeleteChunk(Pal, 9));

        Assert.Equal(end - 2, archive.Header.DirectoryOffset);
        Assert.Equal(0, archive.FreeCount);
        // the PAL type stays, with no chunks
        Assert.Empty(((OrdinaryGffType)GffArchive.Parse(WriteBack(archive)).Types.Single(t => t.Tag == Pal)).Entries);
    }

    [Fact]
    public void AWriteThroughArchiveIsWrittenBackAtOnce()
    {
        var (archive, file) = Open(flags: OpenGffArchive.WriteThrough);
        var set = new GffArchiveSet { Active = archive };

        Assert.Equal(0, set.DeleteChunk(Text, 2));

        Assert.False(archive.Dirty);
        var reread = Reparse(file);
        Assert.Equal([1, 3], reread.Chunks(Text).Select(c => c.Id));
        Assert.Null(reread.ReadChunk(Text, 2));
        Assert.Equal(new byte[2], reread.ReadChunk(Pal, 9));
        Assert.Equal(new byte[4], reread.ReadChunk(Text, 3));
    }

    [Fact]
    public void ADeleteThatCannotBeWrittenBackFailsWithError21()
    {
        var (_, file) = Open(flags: OpenGffArchive.WriteThrough);
        var readOnly = new MemoryStream(file.ToArray(), writable: false);
        var set = new GffArchiveSet { Active = OpenGffArchive.Open(readOnly, 64) };

        Assert.Equal(-1, set.DeleteChunk(Text, 1));

        Assert.Equal(21, set.LastError);
        Assert.True(set.Active.Dirty);
    }

    [Fact]
    public void DeleteNamesWhatIsWrong()
    {
        var (archive, _) = Open();
        var set = new GffArchiveSet();

        Assert.Equal(-1, set.DeleteChunk(Text, 1));
        Assert.Equal(GffArchiveSet.ErrorNoActiveArchive, set.LastError);

        set.Active = archive;
        archive.Flags = 0;
        Assert.Equal(-1, set.DeleteChunk(Text, 1));
        Assert.Equal(GffArchiveSet.ErrorReadOnly, set.LastError);

        archive.Flags = OpenGffArchive.Writable;
        Assert.Equal(-1, set.DeleteChunk(GffTag.Parse("NONE"), 1));
        Assert.Equal(GffArchiveSet.ErrorNoType, set.LastError);

        Assert.Equal(-1, set.DeleteChunk(Text, 77));
        Assert.Equal(GffArchiveSet.ErrorNoChunk, set.LastError);

        // a successful call clears the error again
        Assert.Equal(0, set.DeleteChunk(Text, 1));
        Assert.Equal(0, set.LastError);
    }

    [Fact]
    public void ARangeThatCannotBeReleasedLeavesTheDirectoryAlone()
    {
        var (archive, _) = Open(capacity: 4);
        var set = new GffArchiveSet { Active = archive };
        var before = archive.DirectoryBytes.ToArray();

        // chunk 2 is in the middle of the data, so it needs a free entry and there are 4 spare bytes
        Assert.Equal(-1, set.DeleteChunk(Text, 2));

        Assert.Equal(GffArchiveSet.ErrorRangeRelease, set.LastError);
        Assert.Equal(before, archive.DirectoryBytes.ToArray());
        Assert.False(archive.Dirty);
    }

    [Fact]
    public void ASegmentedTypeIsNotDeleted()
    {
        // type list at 8: one segmented TEXT type (a header word, an index id, one run), then an empty free list
        var directory = new byte[64];
        var span = directory.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], 38);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], 1);
        Text.Write(span[10..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[14..], 0x8000_0001);
        BinaryPrimitives.WriteUInt32LittleEndian(span[30..], 1); // the run count
        var header = new GffHeader(GffHeader.ArchiveMagic, GffBuilder.Version, GffHeader.Size, 100, 40, 0, 1);
        var set = new GffArchiveSet { Active = new OpenGffArchive(new MemoryStream(), header, directory, 24) };

        Assert.Equal(-1, set.DeleteChunk(Text, 5));
        Assert.Equal(GffArchiveSet.ErrorSegmentedType, set.LastError);
    }

    [Fact]
    public void ReloadingGivesAFreshDirectoryWithRoomToGrow()
    {
        var (archive, _) = Open(capacity: 0);
        var directory = archive.DirectoryBytes.ToArray();
        var set = new GffArchiveSet { Active = archive };

        Assert.Equal(0, set.ReloadDirectory(archive));

        Assert.Equal(OpenGffArchive.SpareAfterReload, archive.Capacity);
        Assert.Equal(directory.Length + OpenGffArchive.SpareAfterReload, archive.DirectoryBuffer.Length);
        Assert.Equal(directory, archive.DirectoryBytes.ToArray());
        // the room is usable at once
        Assert.Equal(0, archive.ReleaseRange(100, 10));
    }

    [Fact]
    public void ReloadingWritesPendingChangesFirst()
    {
        var (archive, file) = Open(capacity: 0);
        archive.ReleaseRange(archive.Header.DirectoryOffset - 2, 2);
        var set = new GffArchiveSet();

        Assert.Equal(0, set.ReloadDirectory(archive));

        Assert.False(archive.Dirty);
        Assert.Equal(archive.Header.DirectoryOffset, GffHeader.Read(file.ToArray()).DirectoryOffset);
        Assert.Equal(new byte[4], Reparse(file).ReadChunk(Text, 3));
    }

    [Fact]
    public void ReloadingRefusesACallerSuppliedDirectory()
    {
        var (archive, _) = Open();
        var supplied = new OpenGffArchive(new MemoryStream(), archive.Header with { Flags = OpenGffArchive.CallerBuffer }, archive.DirectoryBuffer, archive.Capacity);
        var set = new GffArchiveSet();

        Assert.Equal(-1, set.ReloadDirectory(supplied));
        Assert.Equal(10, set.LastError);
    }

    [Fact]
    public void ReloadingReportsAnUnreadableDirectoryAndKeepsTheOldOne()
    {
        var (archive, file) = Open(capacity: 0);
        var directory = archive.DirectoryBuffer;
        file.SetLength(archive.Header.DirectoryOffset + 4);
        var set = new GffArchiveSet();

        Assert.Equal(-1, set.ReloadDirectory(archive));

        Assert.Equal(14, set.LastError);
        Assert.Same(directory, archive.DirectoryBuffer);
    }

    [Fact]
    public void ReloadingReportsAWriteBackThatFailsAsError21()
    {
        var (archive, file) = Open();
        archive.ReleaseRange(100, 10);
        var readOnly = OpenGffArchive.Open(new MemoryStream(file.ToArray(), writable: false), 64);
        readOnly.ReleaseRange(100, 10);
        var set = new GffArchiveSet();

        Assert.Equal(-1, set.ReloadDirectory(readOnly));
        Assert.Equal(21, set.LastError);
    }

    [Fact]
    public void ModeZeroNeverMovesOn()
    {
        var (_, second, set) = Chain();
        set.TraversalMode = 0;
        Assert.Null(set.NextArchive(second));
        Assert.Null(set.NextArchive(null));
    }

    [Fact]
    public void ModeOneFollowsThePreviousLinks()
    {
        var (first, second, set) = Chain();
        Assert.Same(first, set.NextArchive(second));
        Assert.Null(set.NextArchive(first));
        Assert.Null(set.NextArchive(null));
    }

    [Fact]
    public void ModeTwoWrapsToTheHeadAndStopsAtTheActiveArchive()
    {
        var (first, second, set) = Chain();
        set.TraversalMode = 2;

        // nothing active: the search goes round the whole list
        Assert.Same(first, set.NextArchive(second));
        Assert.Same(second, set.NextArchive(first));

        // the oldest archive is the active one: the search stops before it
        set.Active = first;
        Assert.Null(set.NextArchive(second));
        Assert.Same(second, set.NextArchive(first));

        // the head is the active one: the wrap stops
        set.Active = second;
        Assert.Same(first, set.NextArchive(second));
        Assert.Null(set.NextArchive(first));
    }

    // ---- removing a free range (exe 0x2939C)

    private static OpenGffArchive WithThreeFreeRanges()
    {
        var (archive, _) = Open();
        archive.ReleaseRange(100, 10);
        archive.ReleaseRange(200, 20);
        archive.ReleaseRange(300, 30);
        return archive;
    }

    [Fact]
    public void RemovingAMiddleEntryMovesTheLaterOnesDownAndShrinksTheDirectory()
    {
        var archive = WithThreeFreeRanges();
        Assert.Equal(0, new GffArchiveSet().ReloadDirectory(archive));          // writes the directory back: the archive is clean again
        Assert.False(archive.Dirty);
        var length = archive.Header.DirectoryLength;
        var capacity = archive.Capacity;

        Assert.Equal(0, archive.RemoveFreeRange(1));

        Assert.Equal(2, archive.FreeCount);
        Assert.Equal([(100u, 10u), (300u, 30u)], Enumerable.Range(0, 2).Select(archive.FreeRange));
        Assert.Equal(length - 8, archive.Header.DirectoryLength);
        Assert.Equal(capacity + 8, archive.Capacity);
        Assert.True(archive.Dirty);
    }

    [Fact]
    public void RemovingTheFirstEntryMovesTheRest()
    {
        var archive = WithThreeFreeRanges();

        Assert.Equal(0, archive.RemoveFreeRange(0));

        Assert.Equal([(200u, 20u), (300u, 30u)], Enumerable.Range(0, 2).Select(archive.FreeRange));
    }

    [Fact]
    public void RemovingTheLastEntryMovesNothingAndStillCountsOneOff()
    {
        var archive = WithThreeFreeRanges();
        var before = archive.DirectoryBuffer.ToArray();
        var list = archive.FreeListOffset;

        Assert.Equal(0, archive.RemoveFreeRange(2));

        Assert.Equal([(100u, 10u), (200u, 20u)], Enumerable.Range(0, 2).Select(archive.FreeRange));
        Assert.Equal(2, archive.FreeCount);
        // only the count word differs: the removed entry's bytes stay where they were, past the shortened directory
        var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != archive.DirectoryBuffer[i]).ToList();
        Assert.Equal([list], changed);
    }

    [Fact]
    public void AnEmptyFreeListIsRefusedWithoutAChange()
    {
        var (archive, _) = Open();
        var header = archive.Header;
        var capacity = archive.Capacity;

        Assert.Equal(-1, archive.RemoveFreeRange(0));

        Assert.Equal(header, archive.Header);
        Assert.Equal(capacity, archive.Capacity);
        Assert.False(archive.Dirty);
    }

    [Fact]
    public void AnIndexPastTheListIsRefusedBecauseItsMoveLeavesTheBuffer()
    {
        var archive = WithThreeFreeRanges();

        // DIVERGENCE (see the method): the original copies over whatever follows the directory
        Assert.Throws<InvalidDataException>(() => archive.RemoveFreeRange(1000));
    }

    // ---- writing a chunk (exe 0x28AC4, sub_336C4)

    // the file as a flush would leave it: the data written so far, the header and the directory at the data end
    private static GffArchive Image(OpenGffArchive archive, MemoryStream file)
    {
        var written = WriteBack(archive);
        var bytes = file.ToArray();
        Array.Resize(ref bytes, written.Length);
        written.AsSpan(0, GffHeader.Size).CopyTo(bytes);
        written.AsSpan((int)archive.Header.DirectoryOffset).CopyTo(bytes.AsSpan((int)archive.Header.DirectoryOffset));
        return GffArchive.Parse(bytes);
    }

    private static byte[] Bytes(int length, byte fill) => Enumerable.Repeat(fill, length).ToArray();

    [Fact]
    public void ANewTypeGoesFirstAndItsBytesGoToTheDataEnd()
    {
        var (archive, file) = Open();
        var set = new GffArchiveSet { Active = archive };
        var end = archive.Header.DirectoryOffset;
        var length = archive.Header.DirectoryLength;
        var freeList = archive.FreeListOffset;

        Assert.Equal(0, set.WriteChunk(GffTag.Parse("NEW "), 7, Bytes(5, 0xAB)));

        Assert.Equal(end + 5, archive.Header.DirectoryOffset);
        Assert.Equal(length + 20, archive.Header.DirectoryLength);
        Assert.Equal(64 - 20, archive.Capacity);
        Assert.Equal(freeList + 20, archive.FreeListOffset);
        Assert.True(archive.Dirty);
        var reparsed = Image(archive, file);
        Assert.Equal(Bytes(5, 0xAB), reparsed.ReadChunk(GffTag.Parse("NEW "), 7)!);
        Assert.Equal(new byte[3], reparsed.ReadChunk(Text, 1));
        Assert.Equal(new byte[4], reparsed.ReadChunk(Text, 3));
        Assert.Equal(new byte[2], reparsed.ReadChunk(Pal, 9));
        Assert.Equal(GffTag.Parse("NEW "), GffTag.Read(archive.DirectoryBytes[10..]));
    }

    [Fact]
    public void AChunkOfAKnownTypeSortsByIdAtTheFrontMiddleAndEnd()
    {
        var built = new GffBuilder().Add(Text, 10, [10]).Add(Text, 20, [20]).Add(Text, 30, [30]).Add(Text, 40, [40]).Build();
        var file = new MemoryStream();
        file.Write(built.ToBytes());
        var archive = OpenGffArchive.Open(file, 200);
        var set = new GffArchiveSet { Active = archive };

        Assert.Equal(0, set.WriteChunk(Text, 25, [25]));
        Assert.Equal(0, set.WriteChunk(Text, 5, [5]));
        Assert.Equal(0, set.WriteChunk(Text, 50, [50]));
        Assert.Equal(0, set.WriteChunk(Text, 35, [35]));

        var reparsed = Image(archive, file);
        foreach (var id in new[] { 5, 10, 20, 25, 30, 35, 40, 50 })
        {
            Assert.Equal([(byte)id], reparsed.ReadChunk(Text, id)!);
        }
        Assert.Equal(200 - 4 * 12, archive.Capacity);
    }

    [Fact]
    public void ADuplicateIdIsRefusedAndNothingChanges()
    {
        var (archive, _) = Open();
        var set = new GffArchiveSet { Active = archive };
        var before = archive.DirectoryBytes.ToArray();

        Assert.Equal(-1, set.WriteChunk(Text, 2, [1, 2]));

        Assert.Equal(GffArchiveSet.ErrorDuplicateId, set.LastError);
        Assert.Equal(before, archive.DirectoryBytes.ToArray());
        Assert.False(archive.Dirty);
    }

    [Fact]
    public void AFreedRangeOfTheSameSizeIsTakenWholeAndALargerOneShrinksFromItsFront()
    {
        var (archive, file) = Open();
        var set = new GffArchiveSet { Active = archive };
        Assert.Equal(0, set.DeleteChunk(Text, 2));        // 5 bytes at 31
        Assert.Equal(1, archive.FreeCount);
        var end = archive.Header.DirectoryOffset;

        Assert.Equal(0, set.WriteChunk(Text, 6, Bytes(3, 0x11)));          // smaller: the entry becomes (34, 2)
        Assert.Equal((34u, 2u), archive.FreeRange(0));
        Assert.Equal(end, archive.Header.DirectoryOffset);
        Assert.Equal(0, set.WriteChunk(Pal, 8, Bytes(2, 0x22)));           // exact: the entry goes
        Assert.Equal(0, archive.FreeCount);

        var reparsed = Image(archive, file);
        Assert.Equal(Bytes(3, 0x11), reparsed.ReadChunk(Text, 6)!);
        Assert.Equal(Bytes(2, 0x22), reparsed.ReadChunk(Pal, 8)!);
        Assert.Equal(new byte[4], reparsed.ReadChunk(Text, 3));
    }

    [Fact]
    public void ADirectoryWithoutSpareRoomIsReloadedFirst()
    {
        var (archive, file) = Open(capacity: 0);
        var set = new GffArchiveSet { Active = archive };

        Assert.Equal(0, set.WriteChunk(Text, 4, Bytes(2, 0x33)));

        Assert.Equal(OpenGffArchive.SpareAfterReload - 12, archive.Capacity);
        Assert.Equal(Bytes(2, 0x33), Image(archive, file).ReadChunk(Text, 4)!);
    }

    [Fact]
    public void ACallerSuppliedDirectoryThatIsTooSmallFailsWithError10AndIsMarkedChanged()
    {
        var (archive, _) = Open(capacity: 0);
        var supplied = new OpenGffArchive(new MemoryStream(), archive.Header with { Flags = OpenGffArchive.CallerBuffer }, archive.DirectoryBuffer, 0);
        var set = new GffArchiveSet { Active = supplied };

        Assert.Equal(-1, set.WriteChunk(Text, 4, [1]));

        Assert.Equal(GffArchiveSet.ErrorNoDirectoryRoom, set.LastError);
        Assert.True(supplied.Dirty);
    }

    [Fact]
    public void WriteNamesWhatIsWrong()
    {
        var (archive, _) = Open();
        var set = new GffArchiveSet();

        Assert.Equal(-1, set.WriteChunk(Text, 4, [1]));
        Assert.Equal(GffArchiveSet.ErrorNoActiveArchive, set.LastError);

        set.Active = archive;
        archive.Flags = 0;
        Assert.Equal(-1, set.WriteChunk(Text, 4, [1]));
        Assert.Equal(GffArchiveSet.ErrorReadOnly, set.LastError);

        archive.Flags = OpenGffArchive.Writable;
        Assert.Equal(0, set.WriteChunk(Text, 4, [1]));
        Assert.Equal(0, set.LastError);
    }

    [Fact]
    public void ASegmentedTypeIsNotWrittenTo()
    {
        var directory = new byte[64];
        var span = directory.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], 38);
        BinaryPrimitives.WriteUInt16LittleEndian(span[8..], 1);
        Text.Write(span[10..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[14..], 0x8000_0001);
        BinaryPrimitives.WriteUInt32LittleEndian(span[30..], 1);
        var header = new GffHeader(GffHeader.ArchiveMagic, GffBuilder.Version, GffHeader.Size, 100, 40, 0, 1);
        var set = new GffArchiveSet { Active = new OpenGffArchive(new MemoryStream(), header, directory, 24) };

        Assert.Equal(-1, set.WriteChunk(Text, 5, [1]));
        Assert.Equal(GffArchiveSet.ErrorSegmentedType, set.LastError);
    }

    [Fact]
    public void AFailedFileWriteLeavesTheRecordInTheDirectoryAndTheFreeSpaceAlone()
    {
        var (_, file) = Open();
        var readOnly = OpenGffArchive.Open(new MemoryStream(file.ToArray(), writable: false), 64);
        var set = new GffArchiveSet { Active = readOnly };
        var end = readOnly.Header.DirectoryOffset;

        Assert.Equal(-1, set.WriteChunk(Text, 6, [1, 2, 3]));

        Assert.Equal(21, set.LastError);
        Assert.Equal(end, readOnly.Header.DirectoryOffset);
        Assert.True(readOnly.Dirty);
        Assert.Equal(64 - 12, readOnly.Capacity);
    }

    [Fact]
    public void AWrittenChunkOfAWriteThroughArchiveIsWrittenBackAtOnce()
    {
        var (archive, file) = Open(flags: OpenGffArchive.WriteThrough);
        var set = new GffArchiveSet { Active = archive };

        Assert.Equal(0, set.WriteChunk(Text, 6, Bytes(3, 0x44)));

        Assert.False(archive.Dirty);
        Assert.Equal(Bytes(3, 0x44), Reparse(file).ReadChunk(Text, 6)!);
    }

    private static (OpenGffArchive First, OpenGffArchive Second, GffArchiveSet Set) Chain()
    {
        var (first, _) = Open();
        var (second, _) = Open();
        second.Previous = first;
        return (first, second, new GffArchiveSet { Head = second });
    }

    // the file as the archive would write it: the stream of a flush
    private static byte[] WriteBack(OpenGffArchive archive)
    {
        var bytes = new byte[archive.Header.DirectoryOffset + archive.Header.DirectoryLength];
        archive.Header.Write(bytes);
        archive.DirectoryBytes.CopyTo(bytes.AsSpan((int)archive.Header.DirectoryOffset));
        return bytes;
    }
}
