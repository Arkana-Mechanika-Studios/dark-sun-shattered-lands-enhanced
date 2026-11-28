using System.Buffers.Binary;
using DarkSun.Content.Gff;

namespace DarkSun.Content.Tests;

public sealed class GffArchiveTests
{
    private static readonly GffTag Text = GffTag.Parse("TEXT");
    private static readonly GffTag Pal = GffTag.Parse("PAL ");

    [Fact]
    public void TagsReadAsTheirFourCharacters()
    {
        Assert.Equal("PAL ", Pal.ToString());
        Assert.Equal(GffTag.Parse("GFFI"), GffHeader.ArchiveMagic);
        Assert.Throws<ArgumentException>(() => GffTag.Parse("PAL"));
    }

    [Fact]
    public void BuiltArchivesFindEveryChunkAndWriteBackExactly()
    {
        var archive = new GffBuilder()
            .Add(Text, 1, [1, 2, 3])
            .Add(Pal, 7, [9])
            .Add(Text, -2, [4, 5])
            .Build();

        Assert.Equal([1, 2, 3], archive.ReadChunk(Text, 1));
        Assert.Equal([4, 5], archive.ReadChunk(Text, -2));
        Assert.Equal([9], archive.ReadChunk(Pal, 7));
        Assert.Null(archive.ReadChunk(Pal, 1));
        Assert.Equal([1, -2], archive.Chunks(Text).Select(c => c.Id));
        var bytes = archive.ToBytes();
        Assert.Equal(bytes, GffArchive.Parse(bytes).ToBytes());
        Assert.Equal(GffBuilder.Version, archive.Header.Version);
    }

    [Fact]
    public void RejectsWhatIsNotAnArchive()
    {
        Assert.Throws<InvalidDataException>(() => GffArchive.Parse(new byte[10]));
        Assert.Throws<InvalidDataException>(() => GffArchive.Parse(new byte[GffHeader.Size]));
    }

    [Fact]
    public void SegmentedIdsResolveThroughTheIndexChunk()
    {
        // runs (10, 2) and (20, 1): ids 10, 11, 20 at index positions 0, 1, 2
        var archive = GffArchive.Parse(Segmented([10, 11], [20], out var payloads));

        Assert.Equal(payloads[0], archive.ReadChunk(Text, 10));
        Assert.Equal(payloads[1], archive.ReadChunk(Text, 11));
        Assert.Equal(payloads[2], archive.ReadChunk(Text, 20));
        Assert.Null(archive.ReadChunk(Text, 12));
        Assert.Null(archive.ReadChunk(Text, 9));
        Assert.Equal([10, 11, 20], archive.Chunks(Text).Select(c => c.Id));
        Assert.Equal(archive.ToBytes(), GffArchive.Parse(archive.ToBytes()).ToBytes());
    }

    /// <summary>
    /// An archive with one segmented TEXT type of two runs: payloads, the GFFI index chunk (a leading dword,
    /// then one (offset, length) pair per id), then the directory.
    /// </summary>
    private static byte[] Segmented(int[] first, int[] second, out byte[][] payloads)
    {
        payloads = [[0xA1], [0xB1, 0xB2], [0xC1, 0xC2, 0xC3]];
        var body = new List<byte>(new byte[GffHeader.Size]);
        var offsets = new List<uint>();
        foreach (var p in payloads)
        {
            offsets.Add((uint)body.Count);
            body.AddRange(p);
        }
        var indexOffset = (uint)body.Count;
        var index = new byte[4 + 8 * payloads.Length];
        for (var k = 0; k < payloads.Length; k++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(index.AsSpan(4 + 8 * k), offsets[k]);
            BinaryPrimitives.WriteUInt32LittleEndian(index.AsSpan(8 + 8 * k), (uint)payloads[k].Length);
        }
        body.AddRange(index);

        using var dir = new MemoryStream();
        using (var w = new BinaryWriter(dir))
        {
            w.Write(8u);
            w.Write(0u);                      // free-list offset, patched below
            w.Write((ushort)2);
            w.Write(GffTag.Index.Value);      // ordinary GFFI type: the index chunk, id 5
            w.Write(1u);
            w.Write(5);
            w.Write(indexOffset);
            w.Write((uint)index.Length);
            w.Write(Text.Value);              // segmented TEXT
            w.Write(3u | 0x8000_0000);
            w.Write(0u);
            w.Write(5);
            w.Write(2u);
            w.Write(first[0]);
            w.Write((uint)first.Length);
            w.Write(second[0]);
            w.Write((uint)second.Length);
            var free = (uint)dir.Length;
            w.Write((ushort)0);
            w.Flush();
            dir.Position = 4;
            w.Write(free);
        }
        var directory = dir.ToArray();
        var directoryOffset = (uint)body.Count;
        body.AddRange(directory);
        var file = body.ToArray();
        GffHeader.ArchiveMagic.Write(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), GffBuilder.Version);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), GffHeader.Size);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), directoryOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), (uint)directory.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(24), 1);
        return file;
    }
}
