using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Content.Gff;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the open-archive wave (the recorder (not published), contracts/differential/gff-v1, keys gff_*): the search step, the
/// write-back and the directory reload of the resource manager. Each case rebuilds the three archive records (A, T, B) as <see cref="OpenGffArchive"/> objects
/// linked by their previous links, the head, the active archive and the search mode as a <see cref="GffArchiveSet"/>, and T's file as a stream with the
/// harness's in-memory file semantics; it calls the product method and writes the archives back as records at their addresses (a reloaded archive at the
/// block the reload was given), the references as those addresses and the file as its length, position and bytes.
/// </summary>
// Checks the gff_* entries (sub_351E9 exe 0x2A5E9, sub_33ED5 exe 0x292D5, sub_33D56 exe 0x29156); tests: DifferentialGffTests
internal static class DifferentialGff
{
    private const uint Segment = 0x8000_0000;
    private const int RecordSize = 0x32;
    private static readonly (string Name, uint Address)[] Records = [("a", Segment | 0x0000), ("t", Segment | 0x0400), ("b", Segment | 0x0800)];

    public static bool Supports(string key) => key.StartsWith("gff_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var world = new World(s, key);
        switch (key)
        {
            case "gff_next_archive":
                return world.Address(world.Set.NextArchive(world.Archive(ReadUInt(a, "cursor"))));
            case "gff_flush":
            {
                var target = world.Archive(ReadUInt(a, "archive"))!;
                var result = world.Set.Flush(target);
                world.Store(result);
                return result;
            }
            case "gff_reload":
            case "gff_reload_kept":
            case "gff_reload_read_error":
            {
                var target = world.Archive(ReadUInt(s, "slot_value"))!;
                var result = world.Set.ReloadDirectory(target);
                if (result == 0)
                {
                    // the reloaded archive's record is the block the reload was given (the allocator's answer)
                    world.Move(target, ReadUInt(s, "alloc_answer"));
                }
                s["slot_value"] = world.Address(target);
                world.Store(result);
                return result;
            }
            default:
                throw new NotSupportedException(key);
        }
    }

    private sealed class World
    {
        private readonly JsonObject _s;
        private readonly Dictionary<uint, OpenGffArchive> _byAddress = [];
        private readonly Dictionary<OpenGffArchive, uint> _address = [];
        private readonly Dictionary<OpenGffArchive, string> _name = [];
        private readonly MemoryFile? _file;
        private readonly bool _oldReleased;

        public World(JsonObject s, string key)
        {
            _s = s;
            // the profiles' scratch records: a released old record (the reload's two failing-late and succeeding paths) is not compared
            _oldReleased = key is "gff_reload" or "gff_reload_read_error";
            if (s.ContainsKey("file_data"))
            {
                _file = new MemoryFile(Bytes(s, "file_data"), ReadUInt(s, "file_length"), ReadUInt(s, "file_position"), (int)ReadNumber(s, "file_fail"));
            }
            foreach (var (name, address) in Records)
            {
                var archive = name == "t" && _file is not null ? Target(name, _file) : Bare(name);
                _byAddress[address] = archive;
                _address[archive] = address;
                _name[archive] = name;
            }
            foreach (var (name, address) in Records)
            {
                _byAddress[address].Previous = Archive(ReadUInt(s, name + "_previous"));
            }
            Set = new GffArchiveSet
            {
                Head = Archive(ReadUInt(s, "head")),
                Active = Archive(ReadUInt(s, "active")),
                TraversalMode = ReadShort(s, "mode"),
            };
        }

        public GffArchiveSet Set { get; }

        public OpenGffArchive? Archive(uint pointer) => pointer == 0 ? null
            : _byAddress.TryGetValue(pointer, out var archive) ? archive : throw new InvalidDataException("A pointer outside the profile's records.");

        public uint Address(OpenGffArchive? archive) => archive is null ? 0 : _address[archive];

        public void Move(OpenGffArchive archive, uint address) => _address[archive] = address;

        // the archive T over its file: the header at +0x10, the dirty word +0x2C, the spare count +0x2E, the directory at +0x32
        private OpenGffArchive Target(string name, Stream file)
        {
            var body = Bytes(_s, name + "_body");
            var toc = Bytes(_s, name + "_toc");
            var header = GffHeader.Read(body);
            var capacity = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(0x2E - 0x10)));
            var directory = new byte[header.DirectoryLength + capacity];
            toc.AsSpan(0, Math.Min(toc.Length, directory.Length)).CopyTo(directory);
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(Bytes(_s, name + "_head").AsSpan(6));
            var dirty = BinaryPrimitives.ReadInt16LittleEndian(body.AsSpan(0x2C - 0x10)) != 0;
            return new OpenGffArchive(file, header, directory, capacity, flags, dirty);
        }

        // an archive the calls only walk through: its previous link (the other cells are carried)
        private static OpenGffArchive Bare(string name) => new(Stream.Null, default, [], 0);

        /// <summary>Writes the exit state: the records at their addresses, the references, the file and the error code.</summary>
        public void Store(int result)
        {
            if (result != 0)
            {
                _s["error"] = Set.LastError;
            }
            _s["head"] = Address(Set.Head);
            _s["active"] = Address(Set.Active);
            foreach (var (name, address) in Records)
            {
                var archive = _byAddress[address];
                var previous = Address(archive.Previous);
                if (_file is not null && name == "t")
                {
                    var at = _address[archive];
                    if (at == address)
                    {
                        if (!_oldReleased)
                        {
                            StoreRecord(name, name, archive, previous);
                        }
                    }
                    else
                    {
                        StoreRecord(name, "fresh", archive, previous);
                    }
                    continue;
                }
                _s[name + "_previous"] = previous;
            }
            if (_file is not null)
            {
                _s["file_length"] = _file.Length;
                _s["file_position"] = (uint)_file.Position;
                PutNumbers(_s, "file_data", _file.Data.Select(b => (int)b));
            }
        }

        // the record of an archive: the marker and handle (+0) and the next link (+8) carried from the old record, the flags word +6, the previous link
        // +0x0C, the header +0x10, the dirty word +0x2C, the spare count +0x2E and the directory bytes +0x32 from the product's archive
        private void StoreRecord(string from, string to, OpenGffArchive archive, uint previous)
        {
            var head = Bytes(_s, from + "_head");
            BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(6), archive.Flags);
            var oldBody = Bytes(_s, from + "_body");
            var dirtyBefore = BinaryPrimitives.ReadInt16LittleEndian(oldBody.AsSpan(0x2C - 0x10));
            var body = new byte[0x22];
            archive.Header.Write(body);
            BinaryPrimitives.WriteInt16LittleEndian(body.AsSpan(0x2C - 0x10), archive.Dirty ? dirtyBefore : (short)0);
            BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(0x2E - 0x10), (uint)archive.Capacity);
            var next = ReadUInt(_s, from + "_next");
            if (to == "fresh")
            {
                var record = new byte[RecordSize];
                head.CopyTo(record, 0);
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(8), next);
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(0x0C), previous);
                body.CopyTo(record, 0x10);
                PutNumbers(_s, "fresh_head", record.Select(b => (int)b));
                var toc = Bytes(_s, "fresh_toc");
                archive.DirectoryBytes.CopyTo(toc);
                PutNumbers(_s, "fresh_toc", toc.Select(b => (int)b));
                return;
            }
            PutNumbers(_s, to + "_head", head.Select(b => (int)b));
            _s[to + "_previous"] = previous;
            PutNumbers(_s, to + "_body", body.Select(b => (int)b));
            var directory = Bytes(_s, to + "_toc");
            archive.DirectoryBytes.CopyTo(directory);
            PutNumbers(_s, to + "_toc", directory.Select(b => (int)b));
        }
    }

    private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();

    /// <summary>
    /// The harness's in-memory DOS file (fequiv_rt.c fakefile): a fixed capacity, a length and a position; a failing call (the fail mask: seek 1, read 2,
    /// write 4, commit 8) throws before it moves anything; a write stops at the capacity and then throws (a short count); a write past the length fills the gap
    /// with zeros; a read past the length reads nothing.
    /// </summary>
    internal sealed class MemoryFile(byte[] data, uint length, uint position, int fail) : Stream
    {
        private long _position = position;
        private long _length = length;

        public byte[] Data { get; } = data;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => true;

        public override long Length => _length;

        public override long Position { get => _position; set => Seek(value, SeekOrigin.Begin); }

        public override void Flush()
        {
            if ((fail & 8) != 0)
            {
                throw new IOException("The commit fails.");
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if ((fail & 2) != 0)
            {
                throw new IOException("The read fails.");
            }
            var n = (int)Math.Min(count, Math.Max(0, _length - _position));
            if (n == 0)
            {
                return 0;
            }
            Data.AsSpan((int)_position, n).CopyTo(buffer.AsSpan(offset));
            _position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            if ((fail & 1) != 0)
            {
                throw new IOException("The seek fails.");
            }
            _position = (uint)((origin == SeekOrigin.Current ? _position : origin == SeekOrigin.End ? _length : 0) + offset);
            return _position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if ((fail & 4) != 0)
            {
                throw new IOException("The write fails.");
            }
            var n = (int)Math.Min(count, Math.Max(0, Data.Length - _position));
            if (n > 0)
            {
                if (_position > _length)
                {
                    Data.AsSpan((int)_length, (int)(_position - _length)).Clear();
                }
                buffer.AsSpan(offset, n).CopyTo(Data.AsSpan((int)_position));
                _length = Math.Max(_length, _position + n);
                _position += n;
            }
            if (n < count)
            {
                throw new IOException("The file is full.");
            }
        }
    }
}
