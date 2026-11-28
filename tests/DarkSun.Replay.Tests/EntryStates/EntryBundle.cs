using System.IO.Compression;
using System.Text.Json;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>A read the entry-state loader refuses: the bytes are outside the observed ranges, so they are not captured values.</summary>
internal sealed class UnobservedEntryException(string message) : Exception(message);

/// <summary>
/// A 20-bit RAM image of a captured call (entry or exit) with the ranges that hold captured values. Bytes outside the observed ranges are
/// whatever the producer's base image had and must not be used as input: every read here is checked against the ranges.
/// </summary>
internal sealed class EntryRam
{
    private readonly (int Start, int End)[] _merged;

    public EntryRam(byte[] bytes, IEnumerable<(int Start, int Length)> observed)
    {
        Bytes = bytes;
        var list = new List<(int Start, int End)>();
        foreach (var (start, end) in observed.Select(o => (o.Start, End: o.Start + o.Length)).OrderBy(o => o.Start))
        {
            if (list.Count > 0 && start <= list[^1].End)
            {
                list[^1] = (list[^1].Start, Math.Max(list[^1].End, end));
            }
            else
            {
                list.Add((start, end));
            }
        }
        _merged = [.. list];
    }

    public byte[] Bytes { get; }

    /// <summary>The same image with a span no longer observed (for the tests of the loader's refusals).</summary>
    public EntryRam Without(int linear, int length) => new(Bytes, _merged.SelectMany(r => new[]
    {
        (Start: r.Start, Length: Math.Max(0, Math.Min(r.End, linear) - r.Start)),
        (Start: Math.Max(r.Start, linear + length), Length: Math.Max(0, r.End - Math.Max(r.Start, linear + length))),
    }).Where(r => r.Length > 0));

    /// <summary>The same observed ranges over other bytes (a mutated copy).</summary>
    public EntryRam WithBytes(byte[] bytes) => new(bytes, _merged.Select(r => (r.Start, r.End - r.Start)));

    public int ObservedBytes => _merged.Sum(r => r.End - r.Start);

    /// <summary>Whether every byte of the span was captured.</summary>
    public bool Covers(int linear, int length) => _merged.Any(r => r.Start <= linear && linear + length <= r.End);

    public byte[] Read(int linear, int length, string what)
    {
        if (!Covers(linear, length))
        {
            throw new UnobservedEntryException($"{what} at {linear:X5} ({length} bytes) is outside the observed ranges");
        }
        return Bytes.AsSpan(linear, length).ToArray();
    }

    /// <summary>A little-endian integer of 1, 2 or 4 bytes.</summary>
    public long Integer(int linear, int width, bool signed, string what)
    {
        var bytes = Read(linear, width, what);
        ulong value = 0;
        for (var i = width - 1; i >= 0; i--)
        {
            value = (value << 8) | bytes[i];
        }
        if (signed)
        {
            var shift = 64 - 8 * width;
            return (long)(value << shift) >> shift;
        }
        return (long)value;
    }
}

/// <summary>Far pointers and the executable's load segment.</summary>
internal static class Far
{
    /// <summary>A far pointer cell (offset word, then segment word, read as one little-endian dword) as a linear address.</summary>
    public static int Linear(long pointer) => (int)((pointer >> 16) & 0xFFFF) * 16 + (int)(pointer & 0xFFFF);

    /// <summary>
    /// The runtime segment of a segment the image names is 0x810 paragraphs on from the image's own numbering
    /// (the VM segment 3781 is 3F91, the data segment 4356 is 4B66, the code segment 1A0A is 221A).
    /// </summary>
    public const int ImageToRuntime = 0x810;

    public static int Image(int segment, int offset) => (segment + ImageToRuntime) * 16 + offset;
}

/// <summary>One captured call of an original function: its entry and exit states and the effects the producer recorded.</summary>
internal sealed class EntryState
{
    public required string Function { get; init; }
    public required int FileOffset { get; init; }
    public required string Id { get; init; }
    public required EntryRam Entry { get; init; }
    public required EntryRam Exit { get; init; }
    public required JsonElement Payload { get; init; }

    public EntryState With(EntryRam? entry = null, EntryRam? exit = null) => new()
    {
        Function = Function, FileOffset = FileOffset, Id = Id, Entry = entry ?? Entry, Exit = exit ?? Exit, Payload = Payload,
    };

    public JsonElement Effects => Payload.GetProperty("effects");

    /// <summary>The 32-bit EAX the original returned (only the width the function returns is defined).</summary>
    public long ReturnedEax => Effects.GetProperty("eax").GetInt64();

    /// <summary>The writes outside the stack frame: linear address, bytes before, bytes after.</summary>
    public IEnumerable<(int Linear, byte[] Before, byte[] After)> Writes() => Effects.GetProperty("effects").EnumerateArray()
        .Select(w => (w[0].GetInt32(), Convert.FromHexString(w[1].GetString()!), Convert.FromHexString(w[2].GetString()!)));

    public IEnumerable<(int Linear, int Length)> Reads() => Effects.GetProperty("reads").EnumerateArray().Select(r => (r[0].GetInt32(), r[1].GetInt32()));

    /// <summary>The producer's contract, re-checked here: every read the original made was captured, and every write is a captured exit value.</summary>
    /// <returns>what is wrong, or null</returns>
    public string? ContractProblem()
    {
        if (Payload.GetProperty("status").GetString() != "ret" || !Effects.GetProperty("exit_pc_is_return_boundary").GetBoolean())
        {
            return "the call did not end at its return boundary";
        }
        foreach (var (linear, length) in Reads())
        {
            if (!Entry.Covers(linear, length))
            {
                return $"the original read {linear:X5} ({length} bytes) outside the observed entry ranges";
            }
        }
        foreach (var (linear, _, after) in Writes())
        {
            if (!Exit.Covers(linear, after.Length))
            {
                return $"the original wrote {linear:X5} ({after.Length} bytes) outside the observed exit ranges";
            }
        }
        return null;
    }
}

/// <summary>The index of oracle/contracts/entries and its private bundles.</summary>
internal sealed class EntryIndex
{
    public sealed record Function(string Name, string Subsystem, string Backend, int FileOffset, IReadOnlyList<(string Id, string BundleSha256)> Cases, string Batch = "cr17-entry-batch01");

    public const int RamSize = 1179648;

    public IReadOnlyList<Function> Functions { get; private init; } = [];

    public static EntryIndex Load()
    {
        var path = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "entries", "index.json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var functions = new List<Function>(Read(json.RootElement, "cr17-entry-batch01"));
        // every batch the index advertises (it names the file by its repository path; the batch files sit beside the index)
        if (json.RootElement.TryGetProperty("additional_batches", out var more))
        {
            foreach (var batch in more.EnumerateArray())
            {
                var file = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileName(batch.GetProperty("path").GetString()!));
                using var other = JsonDocument.Parse(File.ReadAllText(file));
                functions.AddRange(Read(other.RootElement, batch.GetProperty("id").GetString()!));
            }
        }
        return new EntryIndex { Functions = functions };
    }

    private static IEnumerable<Function> Read(JsonElement root, string batch) => root.GetProperty("functions").EnumerateArray().Select(f => new Function(
        f.GetProperty("name").GetString()!, f.GetProperty("subsystem").GetString()!, f.GetProperty("backend").GetString()!, f.GetProperty("file_offset").GetInt32(),
        [.. f.GetProperty("cases").EnumerateArray().Select(c => (c.GetProperty("id").GetString()!, c.GetProperty("bundle").GetProperty("sha256").GetString()!))], batch));

    public (string Function, string Id)[] AllCases() => [.. Functions.SelectMany(f => f.Cases.Select(c => (f.Name, c.Id)))];

    /// <returns>the state, or null with the reason the private objects are not here</returns>
    public (EntryState? State, string? Missing) Open(string function, string id)
    {
        // a function may appear in several batches (sub_2D3E5 in batches 1 and 3); the case id is unique across them
        var f = Functions.Where(x => x.Name == function).Single(x => x.Cases.Any(c => c.Id == id));
        var sha = f.Cases.Single(c => c.Id == id).BundleSha256;
        if (TestInputs.Cr17Object(sha, "payload.json") is not { } bundlePath)
        {
            return (null, $"recorded-entry object {sha[..12]} is not in any the maintainers' private object store (not published)");
        }
        var payload = JsonDocument.Parse(File.ReadAllText(bundlePath)).RootElement.Clone();
        EntryRam? Ram(string side, out string? missing)
        {
            var ram = payload.GetProperty(side).GetProperty("ram");
            var ramSha = ram.GetProperty("compressed_sha256").GetString()!;
            missing = null;
            if (TestInputs.Cr17Object(ramSha, "payload.ram.gz") is not { } ramPath)
            {
                missing = $"recorded-entry object {ramSha[..12]} is not in any the maintainers' private object store (not published)";
                return null;
            }
            using var gz = new GZipStream(File.OpenRead(ramPath), CompressionMode.Decompress);
            using var all = new MemoryStream();
            gz.CopyTo(all);
            if (all.Length != RamSize)
            {
                throw new InvalidDataException($"{ramSha[..12]}: the RAM image is {all.Length} bytes, not {RamSize}");
            }
            return new EntryRam(all.ToArray(), ram.GetProperty("observed_ranges").EnumerateArray().Select(r => (r[0].GetInt32(), r[1].GetInt32())));
        }
        var entry = Ram("entry", out var why1);
        var exit = Ram("exit", out var why2);
        return entry is null || exit is null ? (null, why1 ?? why2)
            : (new EntryState { Function = function, FileOffset = f.FileOffset, Id = id, Entry = entry, Exit = exit, Payload = payload }, null);
    }
}
