using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Scripting;
using DarkSun.Core.Scripting;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Reads the oracle fixtures' values: a scalar is an integer; {"value": key} refers to the
/// shared pool, where an array is a length, a default and the cells set, and a script text is rebuilt from the
/// player's scripts by its recipe and checked against its hash.
/// </summary>
internal sealed class FixtureValues(Dictionary<string, JsonElement> pool, ScriptLibrary library)
{
    public long[] Ints(JsonElement state, string field)
    {
        var value = state.GetProperty(field);
        if (value.ValueKind == JsonValueKind.Number)
        {
            return [value.GetInt64()];
        }
        var entry = pool[value.GetProperty("value").GetString()!];
        if (entry.GetProperty("kind").GetString() == "script_text")
        {
            return [.. Text(entry).Select(b => (long)b)];
        }
        if (entry.GetProperty("kind").GetString() == "player_bytes")
        {
            return [.. PlayerBytes(entry).Select(b => (long)b)];
        }
        var array = new long[entry.GetProperty("length").GetInt32()];
        Array.Fill(array, entry.GetProperty("default").GetInt64());
        foreach (var pair in entry.GetProperty("set").EnumerateArray())
        {
            array[pair[0].GetInt32()] = pair[1].GetInt64();
        }
        return array;
    }

    public int Int(JsonElement state, string field) => (int)Ints(state, field)[0];

    public byte[] Bytes(JsonElement state, string field) => [.. Ints(state, field).Select(x => (byte)x)];

    /// <summary>A text buffer rebuilt from its recipe: decoded script strings copied to their offsets, hash-checked.</summary>
    public byte[] Text(JsonElement recipe)
    {
        var buffer = new byte[recipe.GetProperty("length").GetInt32()];
        var scratch = new byte[ScriptMemory.StringBufferSize];
        foreach (var slice in recipe.GetProperty("slices").EnumerateArray())
        {
            var bytes = library.Load(slice.GetProperty("chunk").GetInt32(), slice.GetProperty("type").GetInt32())
                ?? throw new InvalidDataException("a text recipe names a missing chunk");
            var code = new ScriptCode(bytes) { Ip = slice.GetProperty("ip").GetInt32() };
            Array.Clear(scratch);
            switch (code.ReadByte())
            {
                case 5:
                    ScriptText.Unpack(code, scratch);
                    break;
                case 2:
                    ScriptText.ReadBytes(code, scratch);
                    break;
                default:
                    throw new InvalidDataException("a text recipe does not start at a string marker");
            }
            scratch.AsSpan(slice.GetProperty("start").GetInt32(), slice.GetProperty("count").GetInt32())
                .CopyTo(buffer.AsSpan(slice.GetProperty("at").GetInt32()));
        }
        if (Convert.ToHexStringLower(SHA256.HashData(buffer)) != recipe.GetProperty("sha256").GetString())
        {
            throw new InvalidDataException("a rebuilt text buffer does not match its hash");
        }
        return buffer;
    }

    private static readonly Dictionary<string, byte[]> GameFiles = [];

    /// <summary>
    /// Bytes copied from the player's files: zeros, the slices copied from their files (the file's hash checked), then the cells
    /// set; the result is checked against its hash.
    /// </summary>
    // orig: restore_player_recipe of the oracle; no game bytes are stored in the fixtures
    private static byte[] PlayerBytes(JsonElement entry)
    {
        var buffer = new byte[entry.GetProperty("length").GetInt32()];
        foreach (var slice in entry.GetProperty("slices").EnumerateArray())
        {
            var name = slice.GetProperty("file").GetString()!;
            if (!GameFiles.TryGetValue(name, out var file))
            {
                // shared read, as TestInputs.ReadGameFile (this file is also compiled into oracle/replay, which has no TestInputs):
                // another process holding the game file open must not fail the read
                using (var stream = new FileStream(Path.Combine(GameDirectory.Locate() ?? throw new InvalidOperationException("no game folder"), name),
                    FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    file = new byte[stream.Length];
                    stream.ReadExactly(file);
                }
                if (Convert.ToHexStringLower(SHA256.HashData(file)) != slice.GetProperty("file_sha256").GetString())
                {
                    throw new InvalidDataException($"{name} is not the file the fixture was captured from");
                }
                GameFiles[name] = file;
            }
            file.AsSpan(slice.GetProperty("start").GetInt32(), slice.GetProperty("count").GetInt32())
                .CopyTo(buffer.AsSpan(slice.GetProperty("at").GetInt32()));
        }
        foreach (var pair in entry.GetProperty("set").EnumerateArray())
        {
            buffer[pair[0].GetInt32()] = (byte)pair[1].GetInt64();
        }
        if (Convert.ToHexStringLower(SHA256.HashData(buffer)) != entry.GetProperty("sha256").GetString())
        {
            throw new InvalidDataException("rebuilt player bytes do not match their hash");
        }
        return buffer;
    }

    /// <summary>A DOS far pointer (segment in the high word) as a linear address.</summary>
    public static int Linear(long far) => (int)((far >> 16) & 0xFFFF) * 16 + (int)(far & 0xFFFF);

    public static Dictionary<string, JsonElement> Pool(string path)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        return json.RootElement.GetProperty("values").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    /// <summary>The rewrite folder (where DarkSun.slnx is), found upward from the test binaries.</summary>
    public static string RewriteRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return dir.FullName;
            }
            if (File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return Path.Combine(dir.FullName);
            }
        }
        throw new DirectoryNotFoundException("DarkSun.slnx");
    }
}
