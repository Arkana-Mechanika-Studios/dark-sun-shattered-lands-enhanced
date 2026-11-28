using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Regions;

namespace DarkSun.Core.Tests;

/// <summary>
/// The export of a party member to the saved-character file (sub_70113 exe 0x668C3), worked out from the matched C over <see cref="PartsWorld"/>, a fake file and a
/// fake chunk store that log every call; the original has no captured case for it.
/// </summary>
public sealed class CharacterExportTests
{
    private const int Slot = 1;
    private const short Id = -5;

    private sealed class File(List<string> log) : ISavedCharacterFile
    {
        public Dictionary<int, short> Ids { get; } = [];

        public bool Selectable { get; set; } = true;

        public void Open() => log.Add("open");

        public void Close() => log.Add("close");

        public short? ReadId(int resource) => Ids.TryGetValue(resource, out var id) ? id : null;

        public bool Load(int slot, int resource) => false;

        public bool Select()
        {
            log.Add("select");
            return Selectable;
        }

        public void DeleteChunk(int resource)
        {
            log.Add($"delete CACT {resource}");
            Ids.Remove(resource);
        }

        public void WriteId(int resource, short value)
        {
            log.Add($"write CACT {resource} {value}");
            Ids[resource] = value;
        }
    }

    private sealed class Chunks(List<string> log) : ICharacterChunks
    {
        public Dictionary<(uint Tag, int Id), byte[]> Held { get; } = [];

        public bool Failing { get; set; }

        public byte[]? Read(uint tag, int id) => Held.GetValueOrDefault((tag, id));

        public void Delete(uint tag, int id)
        {
            log.Add($"delete {tag:X8} {id}");
            Held.Remove((tag, id));
        }

        public bool Write(uint tag, int id, ReadOnlySpan<byte> bytes)
        {
            log.Add($"write {tag:X8} {id} {bytes.Length}");
            if (Failing)
            {
                return false;
            }
            Held[(tag, id)] = bytes.ToArray();
            return true;
        }
    }

    private sealed class Rig
    {
        public Rig()
        {
            World = new PartsWorld();
            File = new File(Log);
            Chunks = new Chunks(Log);
            BinaryPrimitives.WriteInt16LittleEndian(World.Combat.AsSpan(Slot * 58 + 6), Id);
            Export = new CharacterExport(World.World, File, Chunks, new SlotSpellChunks(World.World, Chunks));
        }

        public PartsWorld World { get; }
        public List<string> Log { get; } = [];
        public File File { get; }
        public Chunks Chunks { get; }
        public CharacterExport Export { get; }

        /// <summary>Every chunk 1..19 holds another character's id, except the ones named.</summary>
        public void Others(params int[] except)
        {
            for (var resource = 1; resource < 0x14; resource++)
            {
                if (!except.Contains(resource))
                {
                    File.Ids[resource] = (short)(1000 + resource);
                }
            }
        }
    }

    [Fact]
    public void AMemberWhoseIdIsInTheFileTakesItsChunkAndWritesTheCharacterAndTheSpellTables()
    {
        var rig = new Rig();
        rig.Others();
        rig.File.Ids[6] = Id;
        rig.Export.Export(Slot);
        var blob = GraphBlob.Build(rig.World.World, rig.World.World.Contents.Graphs, Slot);
        Assert.Equal(["open", "select", "delete CACT 6", "write CACT 6 -5", "select", "delete 52414843 6", $"write 52414843 6 {blob.Length}",
            "delete 54535053 6", "write 54535053 6 138", "delete 54535350 6", "write 54535350 6 34", "delete 4E495350 6", "write 4E495350 6 7", "close"], rig.Log);
        Assert.Equal(blob, rig.Chunks.Held[(CharacterExport.CharacterTag, 6)]);
    }

    [Fact]
    public void TheCharacterIsTheGraphOfTheSlotEntriesWithTheirRecordsAndTheEndHeader()
    {
        var rig = new Rig();
        rig.File.Ids[1] = Id;
        rig.Export.Export(Slot);
        var blob = rig.Chunks.Held[(CharacterExport.CharacterTag, 1)];
        Assert.True(blob.Length >= 2 * RdffHeader.Size);
        Assert.Equal(RdffHeader.EndOperation, blob[^RdffHeader.Size]);
        Assert.Equal((byte)ObjectKind.Combatant, blob[2]);                          // the first entry is the member's combat record
        Assert.Equal(58, BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(8)));
        Assert.Equal(Id, BinaryPrimitives.ReadInt16LittleEndian(blob.AsSpan(RdffHeader.Size + 6)));
    }

    [Fact]
    public void WithoutTheIdTheLastFreeChunkBeforeTheEndIsTaken()
    {
        var rig = new Rig();
        rig.Others(3, 7);                                                           // 3 holds 0 (free), 7 cannot be read (free)
        rig.File.Ids[3] = 0;
        rig.Export.Export(Slot);
        Assert.Contains("write CACT 7 -5", rig.Log);
        Assert.DoesNotContain("write CACT 3 -5", rig.Log);
        Assert.True(rig.Chunks.Held.ContainsKey((CharacterExport.CharacterTag, 7)));
        Assert.True(rig.Chunks.Held.ContainsKey((SlotSpellChunks.SpellTag, 7)));
    }

    [Fact]
    public void TheSearchEndsAtTheChunkThatHoldsTheIdSoTheFreeChunksAfterItAreNotLookedAt()
    {
        var rig = new Rig();
        rig.Others(2, 9);
        rig.File.Ids[2] = 0;
        rig.File.Ids[5] = Id;
        rig.Export.Export(Slot);
        Assert.Contains("write CACT 5 -5", rig.Log);                                // the holder, not the free chunk 2 before it nor 9 after it
        Assert.DoesNotContain("write CACT 2 -5", rig.Log);
        Assert.DoesNotContain("write CACT 9 -5", rig.Log);
    }

    [Fact]
    public void WhenNoChunkIsFreeAndNoneHoldsTheIdNothingIsWritten()
    {
        var rig = new Rig();
        rig.Others();
        rig.Export.Export(Slot);
        Assert.Equal(["open", "close"], rig.Log);
        Assert.Empty(rig.Chunks.Held);
    }

    [Fact]
    public void AFileThatCannotBeSelectedGetsNoIdAndNoCharacterAndNoSpellTables()
    {
        var rig = new Rig();
        rig.File.Selectable = false;
        rig.Export.Export(Slot);
        Assert.Equal(["open", "select", "select", "close"], rig.Log);
        Assert.Empty(rig.Chunks.Held);
        Assert.Empty(rig.File.Ids);
    }

    [Fact]
    public void ACharacterThatCannotBeWrittenLeavesTheSpellTablesUnwritten()
    {
        var rig = new Rig();
        rig.Chunks.Failing = true;
        rig.Export.Export(Slot);
        Assert.Contains("write CACT 19 -5", rig.Log);                               // every chunk is free: the last one is taken
        Assert.Contains("delete 52414843 19", rig.Log);
        Assert.DoesNotContain(rig.Log, line => line.Contains("54535053"));
        Assert.Equal("close", rig.Log[^1]);
    }
}
