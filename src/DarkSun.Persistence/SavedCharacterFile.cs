using System.Buffers.Binary;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Persistence;

/// <summary>
/// The saved-character file (CHARSAVE.GFF) as the roster and the character export work on it: the characters' id chunks (CACT), their graphs (CHAR) and their spell tables (SPST, PSST, PSIN),
/// held in memory while the file is open and written to the player's save folder when it is closed after a change. A file the save folder lacks starts as a copy of the game's own, which is
/// only read.
/// </summary>
/// <param name="world">the world a loaded character is instantiated into</param>
/// <param name="path">the file in the save folder (read, and written when something changed)</param>
/// <param name="seed">the game's CHARSAVE.GFF, copied to <paramref name="path"/> the first time, or null</param>
// orig: the file wrapper sub_71419 (open) and sub_71455 (close) around the archive CHARSAVE.GFF, vm_resource_read for the CACT, SPST, PSST and PSIN reads, gpldisk_ictrl_check
// exe 0x68000 (RdffInstantiator.Instantiate of the CHAR chunk into the slot's handle at priority 7), sub_33554 exe 0x28954 (the archive selected), sub_33BA0 / sub_336C4 (GffArchiveSet.DeleteChunk /
// WriteChunk on it); tests: SavedCharacterFileTests
// DIVERGENCE: the original keeps the file open (a stream) and every change is written through at once (the archive's flag 8, which CHARSAVE.GFF carries); the rewrite works on a copy in memory and writes
// it back at the close that ends the outermost open; the file is in the player's save folder, never the game's. An instantiation takes the pools of its own (as the region transfer does) and does not
// reclaim objects
public sealed class SavedCharacterFile(GameWorld world, string path, string? seed = null) : ISavedCharacterFile, ICharacterChunks
{
    private const int LoadPriority = 7;
    private const int Spare = 0x300;

    private static readonly GffTag Id = GffTag.Parse("CACT");
    private static readonly GffTag Character = GffTag.Parse("CHAR");

    private readonly GffArchiveSet _set = new();
    private MemoryStream? _stream;
    private OpenGffArchive? _archive;
    private int _opened;
    private bool _changed;

    /// <summary>The file in the save folder.</summary>
    public string FilePath { get; } = path;

    /// <summary>Whether the file holds an archive (the save folder's or the seed's).</summary>
    public bool Exists => SourcePath is not null;

    // the file the archive is read from: the save folder's copy, else the seed, else none
    private string? SourcePath => File.Exists(FilePath) ? FilePath : seed is not null && GameFiles.Exists(Path.GetDirectoryName(seed) ?? "", Path.GetFileName(seed)) ? seed : null;

    // the bytes of the source: the save folder's copy as it is, the game's file as the active mods change it (GameFiles)
    private byte[] ReadSource(string source) =>
        source == FilePath ? File.ReadAllBytes(source) : GameFiles.Read(Path.GetDirectoryName(source) ?? "", Path.GetFileName(source));

    /// <summary>The file is opened (nested opens count).</summary>
    // orig: sub_71419
    public void Open()
    {
        if (_opened++ == 0)
        {
            Load();
        }
    }

    /// <summary>The file is closed; the outermost close writes it when something changed.</summary>
    // orig: sub_71455
    public void Close()
    {
        if (_opened == 0)
        {
            return;
        }
        if (--_opened == 0)
        {
            if (_changed && _stream is not null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
                File.WriteAllBytes(FilePath, _stream.ToArray());
            }
            (_changed, _archive, _stream) = (false, null, null);
            _set.Active = null;
        }
    }

    /// <inheritdoc />
    // orig: vm_resource_read (CACT, n) into a word
    public short? ReadId(int resource) => Chunk(Id, resource) is { Length: >= 2 } bytes ? BinaryPrimitives.ReadInt16LittleEndian(bytes) : null;

    /// <inheritdoc />
    // orig: gpldisk_ictrl_check (slot, 'CHAR', resource, 7): only the answer -1 (the resource cannot be read) is a failure
    public bool Load(int slot, int resource)
    {
        if (Chunk(Character, resource) is not { } bytes)
        {
            return false;
        }
        var freeLists = world.Resolver.FreeLists;
        var pools = new RecordPools(world.Objects);
        var graphs = new ObjectGraphs(world.Objects, freeLists, pools);
        var instantiator = new RdffInstantiator(world.Objects, freeLists, pools, graphs, new ItemSlots(pools, graphs), new Source(bytes), NoReclaimer.Instance, world.Paths);
        return instantiator.Instantiate(slot, resource, LoadPriority) != RdffInstantiator.Unreadable;
    }

    /// <inheritdoc />
    // orig: sub_33554: 0 is success
    public bool Select()
    {
        if (_archive is null)
        {
            return false;
        }
        _set.Active = _archive;
        return true;
    }

    /// <inheritdoc />
    // orig: sub_33BA0 (CACT, n)
    public void DeleteChunk(int resource) => Delete(Id.Value, resource);

    /// <inheritdoc />
    // orig: sub_336C4 (the word, 2, CACT, n)
    public void WriteId(int resource, short value)
    {
        Span<byte> word = stackalloc byte[2];
        BinaryPrimitives.WriteInt16LittleEndian(word, value);
        Write(Id.Value, resource, word);
    }

    /// <inheritdoc />
    public byte[]? Read(uint tag, int id) => Chunk(new GffTag(tag), id);

    /// <inheritdoc />
    public void Delete(uint tag, int id)
    {
        if (Select())
        {
            // a missing chunk is no error: the answer of the original is not used
            _ = _set.DeleteChunk(new GffTag(tag), id);
            _changed = true;
            Flush();
        }
    }

    /// <inheritdoc />
    public bool Write(uint tag, int id, ReadOnlySpan<byte> bytes)
    {
        if (!Select())
        {
            return false;
        }
        _changed = true;
        var written = _set.WriteChunk(new GffTag(tag), id, bytes) == 0;
        Flush();
        return written;
    }

    // the header and the directory written back into the stream after a change. An archive whose header carries the write-through flag 8 (the game's CHARSAVE.GFF as
    // this project's copy has it) is written back by the change itself; one without it (a CHARSAVE.GFF of one TEXT chunk, flags 0 / 1, as another installation has it)
    // kept the old header and directory, the new chunk over the old directory, so the next read of the file failed ("GFF directory offsets out of range", GitHub issue #11)
    // orig: gff_flush sub_33ED5 exe 0x292D5, which the archive's close runs for a changed archive
    private void Flush()
    {
        if (_archive is not null)
        {
            _ = _set.Flush(_archive);
        }
    }

    // the archive's file bytes, read on the first open
    private void Load()
    {
        var source = SourcePath;
        if (source is null)
        {
            return;
        }
        var bytes = ReadSource(source);
        _stream = new MemoryStream();
        _stream.Write(bytes);
        _archive = OpenGffArchive.Open(_stream, Spare);
    }

    // a chunk of the open archive: the stream is parsed again after a change, so a read sees what was written
    private byte[]? Chunk(GffTag tag, int id)
    {
        if (_stream is null)
        {
            if (_opened != 0 || SourcePath is not { } source)
            {
                return null;
            }
            // a read outside an open pair reads the file as it is
            var bytes = ReadSource(source);
            return GffArchive.Parse(bytes).ReadChunk(tag, id);
        }
        return GffArchive.Parse(_stream.ToArray()).ReadChunk(tag, id);
    }

    private sealed class Source(byte[] record) : IResourceSource
    {
        public byte[]? Read(ResourceKind kind, int resource) => kind == ResourceKind.Records ? record : null;
    }
}
