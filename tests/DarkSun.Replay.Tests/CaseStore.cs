using System.Buffers.Binary;
using System.Text.Json;
using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Replay.Tests;

/// <summary>
/// What the replays share to rebuild the world a case recorded: the actor record's typed cells, the object store from the case's
/// catalog and object cells, and the reading and writing of cells at their widths. Moved out of <c>ActorReplayTests.Case</c>
/// unchanged in behaviour (ActorFields, Read, Write, the object store construction and FieldAt).
/// </summary>
internal static class CaseStore
{
    /// <summary>The actor record's typed cells (shared with the lockstep host: <see cref="WorldFieldTables"/>).</summary>
    public static readonly Dictionary<string, (int Offset, int Width, bool Signed)> ActorFields = WorldFieldTables.ActorFields;

    /// <summary>The case's projected object cells: name, kind, record, field.</summary>
    public static (string Name, int Kind, int Index, int Field)[] ObjectCells(JsonElement c) => c.TryGetProperty("object_cells", out var list)
        ? [.. list.EnumerateArray().Select(x => (Name: x.GetProperty("name").GetString()!, Kind: x.GetProperty("kind").GetInt32(),
            Index: x.GetProperty("index").GetInt32(), Field: x.GetProperty("field").GetInt32()))]
        : [];

    /// <summary>The object store of a case: the catalog it recorded, pools holding every record the cells name, and the cells' values written.</summary>
    public static ObjectStore Build(JsonElement input, FixtureValues values, ObjectLayout layout, (string Name, int Kind, int Index, int Field)[] cells)
    {
        var catalog = input.TryGetProperty("object_catalog", out _) ? values.Bytes(input, "object_catalog") : new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var pools = new byte[]?[ObjectLayout.Kinds];
        for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
        {
            var highest = cells.Where(x => x.Kind == kind).Select(x => x.Index)
                .Concat(Enumerable.Range(0, catalog.Length / 3).Where(h => catalog[h * 3] == kind)
                    .Select(h => (int)BinaryPrimitives.ReadInt16LittleEndian(catalog.AsSpan(h * 3 + 1))))
                .Where(i => i is >= 0 and < 4096).DefaultIfEmpty(0).Max();
            pools[kind - 1] = new byte[(highest + 1) * layout.Stride((ObjectKind)kind)];
        }
        var store = new ObjectStore(layout, catalog, pools);
        foreach (var (name, kind, index, field) in cells.Where(x => input.TryGetProperty(x.Name, out _)))
        {
            var offset = layout.Offset((ObjectKind)kind, field);
            if (offset >= 0)
            {
                Write(pools[kind - 1].AsSpan(index * layout.Stride((ObjectKind)kind) + offset), ObjectLayout.Width(layout.Type(field)),
                    values.Ints(input, name)[0]);
            }
        }
        return store;
    }

    /// <summary>A far pointer into a pool as (kind, record, offset), or null when it points elsewhere.</summary>
    public static (ObjectKind, int, int)? FieldAt(long far, JsonElement input, FixtureValues values, ObjectLayout layout)
    {
        if (far == 0 || !Enumerable.Range(1, ObjectLayout.Kinds).All(k => input.TryGetProperty($"pool_{k}_pointer", out _)))
        {
            return null;
        }
        var at = FixtureValues.Linear(far);
        var (kind, start) = Enumerable.Range(1, ObjectLayout.Kinds)
            .Select(k => (Kind: k, Start: FixtureValues.Linear(values.Ints(input, $"pool_{k}_pointer")[0])))
            .Where(p => p.Start <= at).OrderByDescending(p => p.Start).FirstOrDefault();
        if (kind == 0 || at - start >= 0x10000)
        {
            return null;
        }
        var stride = layout.Stride((ObjectKind)kind);
        return ((ObjectKind)kind, (at - start) / stride, (at - start) % stride);
    }

    public static long Read(ReadOnlySpan<byte> at, int width, bool signed) => WorldFieldTables.Read(at, width, signed);

    public static void Write(Span<byte> at, int width, long value)
    {
        switch (width)
        {
            case 1:
                at[0] = (byte)value;
                break;
            case 2:
                BinaryPrimitives.WriteUInt16LittleEndian(at, (ushort)value);
                break;
            default:
                BinaryPrimitives.WriteUInt32LittleEndian(at, (uint)value);
                break;
        }
    }
}
