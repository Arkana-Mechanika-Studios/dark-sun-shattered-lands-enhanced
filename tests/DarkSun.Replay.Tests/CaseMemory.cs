using System.Text.Json;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The memory a case recorded, by linear address: every cell of the case's memory map with the bytes of its input value. A
/// far pointer argument (a resource buffer, an object graph, a header) is read through it, so the C# is run on the bytes the
/// original saw; the cells that a case names for those bytes carry the player's own resource bytes (recipes of
/// <see cref="FixtureValues"/>), never bytes stored in the fixture.
/// </summary>
internal sealed class CaseMemory
{
    private readonly List<(string Name, int Linear, int Size, Lazy<byte[]> Bytes)> _cells = [];

    public CaseMemory(JsonElement c, JsonElement state, FixtureValues values)
    {
        foreach (var cell in c.GetProperty("memory_map").EnumerateArray())
        {
            var name = cell.GetProperty("name").GetString()!;
            if (!state.TryGetProperty(name, out _))
            {
                continue;
            }
            var (linear, size) = (cell.GetProperty("linear").GetInt32(), cell.GetProperty("size").GetInt32());
            _cells.Add((name, linear, size, new Lazy<byte[]>(() => CellBytes(values, state, name, size))));
        }
    }

    /// <summary>A cell's value as the bytes it occupies: the elements, each the same number of bytes wide, little-endian.</summary>
    public static byte[] CellBytes(FixtureValues values, JsonElement state, string name, int size) =>
        CellBytes(values.Ints(state, name), size);

    /// <summary>The same for the elements of a cell already read.</summary>
    public static byte[] CellBytes(long[] elements, int size)
    {
        var width = elements.Length > 0 ? size / elements.Length : size;
        var bytes = new byte[size];
        for (var i = 0; i < elements.Length && width > 0; i++)
        {
            for (var b = 0; b < width && i * width + b < size; b++)
            {
                bytes[i * width + b] = (byte)(elements[i] >> (8 * b));
            }
        }
        return bytes;
    }

    /// <summary>The bytes of a range, zero where no cell was recorded.</summary>
    public byte[] Read(int linear, int count)
    {
        var result = new byte[count];
        foreach (var (_, start, size, lazy) in _cells)
        {
            var from = Math.Max(start, linear);
            var to = Math.Min(start + size, linear + count);
            if (from < to)
            {
                lazy.Value.AsSpan(from - start, to - from).CopyTo(result.AsSpan(from - linear));
            }
        }
        return result;
    }

    /// <summary>Whether every byte of a range lies in a recorded cell.</summary>
    public bool Covers(int linear, int count)
    {
        var covered = new bool[count];
        foreach (var (_, start, size, _) in _cells)
        {
            for (var at = Math.Max(start, linear); at < Math.Min(start + size, linear + count); at++)
            {
                covered[at - linear] = true;
            }
        }
        return covered.All(x => x);
    }

    /// <summary>The linear address of a far pointer (segment in the high word).</summary>
    public static int Linear(long far) => FixtureValues.Linear(far);
}
