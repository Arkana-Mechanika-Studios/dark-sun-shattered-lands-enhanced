using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the 44 original cases of <c>oracle/contracts/presentation_gaps/primitives.json</c> (30: the drawing lists, the UI font, the bitmap dimensions) and
/// <c>surface-geometry.json</c> (14: surface creation, the eight geometry leaves, the release) against the managed shapes (the maintainers' notes (not published),
/// the maintainers' notes (not published)). AX is the contractual return; DX and the carry after argument cleanup are diagnostics and are not compared (the
/// fixtures say so); the setters' AX is not a return and is not compared, the getters that follow establish each change. The six font cases and
/// the executable bindings need the player's files; without them they are reported NOT REPLAYABLE and do not count.
/// </summary>
public sealed class PrimitivesReplayTests(ITestOutputHelper output)
{
    private static string Contracts() => Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "presentation_gaps");

    private static JsonElement Load(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Contracts(), file)));
        return document.RootElement.Clone();
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The executable and archive bindings of a fixture against the player's files; null when they hold (or the files are absent: then "no game").</summary>
    private static string? Binding(JsonElement fixture, string? folder, out bool present)
    {
        present = folder is not null && File.Exists(Path.Combine(folder, "DSUN.EXE"));
        if (!present)
        {
            return null;
        }
        var exe = File.ReadAllBytes(Path.Combine(folder!, "DSUN.EXE"));
        if (Hash(exe) != fixture.GetProperty("exe_sha256").GetString())
        {
            return "DSUN.EXE is not the executable the cases were captured from";
        }
        foreach (var function in fixture.GetProperty("functions").EnumerateArray())
        {
            var (offset, size) = (function.GetProperty("file_offset").GetInt32(), function.GetProperty("size").GetInt32());
            if (Hash(exe[offset..(offset + size)]) != function.GetProperty("sha256").GetString())
            {
                return $"{function.GetProperty("name").GetString()}: the function bytes differ from the captured ones";
            }
        }
        var resource = Path.Combine(folder!, "RESOURCE.GFF");
        if (File.Exists(resource) && Hash(File.ReadAllBytes(resource)) != fixture.GetProperty("archives").GetProperty("RESOURCE.GFF").GetString())
        {
            return "RESOURCE.GFF is not the archive the cases were captured from";
        }
        return null;
    }

    /// <summary>The generated two-frame numeric header of the original capture: count 2, displacements 14 and 30, dimensions (13,7) and (31,17).</summary>
    // the original buffer has zero bytes after the dimensions; the typed reader needs an end-of-frame marker, which the dimension readers never look at
    private static Bitmap DimensionBitmap()
    {
        var data = new byte[64];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(6), 14);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(10), 30);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(14), 13);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(16), 7);
        data[18] = 0xFF;
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(30), 31);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(32), 17);
        data[34] = 0xFF;
        return Bitmap.Read(data);
    }

    private static void Expect(List<string> failures, string id, string what, long original, long actual)
    {
        if (original != actual)
        {
            failures.Add($"{id}: {what} original {original}, C# {actual}");
        }
    }

    [Fact]
    public void ThePrimitiveCasesReplay()
    {
        var fixture = Load("primitives.json");
        var folder = GameDirectory.Locate();
        var binding = Binding(fixture, folder, out var present);
        Assert.Null(binding);
        UiFont? font = null;
        if (present)
        {
            var archive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder!, "RESOURCE.GFF")));
            font = new UiFont(archive.ReadChunk(Font.FontType, Font.UiFontId)!);
        }
        var bitmap = DimensionBitmap();
        var failures = new List<string>();
        PairList? pairs = null;
        var (replayed, notReplayable) = (0, 0);
        foreach (var c in fixture.GetProperty("cases").EnumerateArray())
        {
            var id = c.GetProperty("id").GetString()!;
            var (inputs, expected) = (c.GetProperty("inputs"), c.GetProperty("output"));
            long ax = c.GetProperty("returned").GetProperty("ax").GetInt64();
            if (id.StartsWith("pair-create-", StringComparison.Ordinal))
            {
                Expect(failures, id, "AX", ax, GuiLists.CreatePairList(out pairs, inputs.GetProperty("requested_capacity").GetInt32()));
                Assert.NotNull(pairs);
                Expect(failures, id, "capacity", expected.GetProperty("capacity").GetInt64(), pairs!.Capacity);
                Expect(failures, id, "count", expected.GetProperty("count").GetInt64(), pairs.Count);
                var first = expected.GetProperty("first_pair");
                Expect(failures, id, "first pair", first[0].GetInt64() * 65536 + first[1].GetInt64(), pairs[0].X * 65536L + pairs[0].Y);
            }
            else if (id.Contains("-set-", StringComparison.Ordinal))
            {
                var result = pairs!.Set((ushort)inputs.GetProperty("index").GetInt32(), (short)inputs.GetProperty("value").GetInt32());
                Expect(failures, id, "AX", ax, (ushort)result);
                Expect(failures, id, "capacity", expected.GetProperty("capacity").GetInt64(), pairs.Capacity);
                Expect(failures, id, "count", expected.GetProperty("count").GetInt64(), pairs.Count);
                foreach (var sample in expected.GetProperty("samples").EnumerateObject())
                {
                    var pair = pairs[int.Parse(sample.Name)];
                    Expect(failures, id, "sample " + sample.Name, sample.Value[0].GetInt64() * 65536 + sample.Value[1].GetInt64(), pair.X * 65536L + pair.Y);
                }
            }
            else if (id.StartsWith("record-create-", StringComparison.Ordinal) || id.StartsWith("point-create-", StringComparison.Ordinal))
            {
                var capacity = (ushort)inputs.GetProperty("capacity").GetInt32();
                GuiList? list;
                int result;
                if (id.StartsWith("record", StringComparison.Ordinal))
                {
                    result = GuiLists.CreateRecordList(out var record, capacity);
                    list = record;
                }
                else
                {
                    result = GuiLists.CreatePointList(out var point, capacity);
                    list = point;
                }
                Expect(failures, id, "AX", ax, result);
                Assert.NotNull(list);
                Expect(failures, id, "capacity", expected.GetProperty("capacity").GetInt64(), list!.Capacity);
                Expect(failures, id, "count", expected.GetProperty("count").GetInt64(), list.Count);
            }
            else if (id.StartsWith("font-", StringComparison.Ordinal))
            {
                if (font is null)
                {
                    notReplayable++;
                    output.WriteLine($"NOT REPLAYABLE {id}: the player's RESOURCE.GFF (FONT/100) is not available");
                    continue;
                }
                var actual = id == "font-height" ? font.Height : font.GlyphWidth((sbyte)inputs.GetProperty("character").GetInt32());
                Expect(failures, id, "AX", ax, (ushort)actual);
            }
            else if (id.StartsWith("bitmap-", StringComparison.Ordinal))
            {
                var frame = bitmap.Frame((ushort)inputs.GetProperty("frame").GetInt32());
                var actual = frame is null ? 0xFFFF : id.StartsWith("bitmap-width", StringComparison.Ordinal) ? frame.Width : frame.Height;
                Expect(failures, id, "AX", ax, actual);
            }
            else
            {
                failures.Add($"{id}: unknown case");
                continue;
            }
            replayed++;
        }
        output.WriteLine($"primitives: {replayed} replayed, {notReplayable} not replayable");
        Assert.Empty(failures);
        Assert.Equal(30, replayed + notReplayable);
    }

    [Fact]
    public void TheSurfaceGeometryCasesReplay()
    {
        var fixture = Load("surface-geometry.json");
        Assert.Null(Binding(fixture, GameDirectory.Locate(), out _));
        // the original allocated handle 12 for the diagnostic surface: ten other surfaces (handles 2..11) were live
        var surfaces = new GraphicsSurfaces(0x1000, 0x4000);
        for (var k = 2; k < 12; k++)
        {
            Assert.Equal(k, surfaces.Create(0, 0, 3, 0));
        }
        ushort handle = 0xFFFF;
        var failures = new List<string>();
        var replayed = 0;
        foreach (var c in fixture.GetProperty("cases").EnumerateArray())
        {
            var id = c.GetProperty("id").GetString()!;
            var inputs = c.GetProperty("inputs");
            var ax = c.GetProperty("returned").GetProperty("ax").GetInt64();
            if (id == "surface-create")
            {
                var r = inputs.GetProperty("rectangle");
                handle = surfaces.Create((short)r[0].GetInt32(), (short)r[1].GetInt32(), (short)r[2].GetInt32(), (short)r[3].GetInt32());
                Assert.NotEqual((ushort)0xFFFF, handle);
                Assert.True(c.GetProperty("output").GetProperty("allocated").GetBoolean());
                Expect(failures, id, "handle (a diagnostic; allocator selected)", ax, handle);
            }
            else if (id is "left-set" or "right-set" or "top-set" or "bottom-set")
            {
                var value = (short)inputs.GetProperty("value").GetInt32();
                switch (id[..^4])
                {
                    case "left": surfaces.SetLeft(handle, value); break;
                    case "right": surfaces.SetRight(handle, value); break;
                    case "top": surfaces.SetTop(handle, value); break;
                    case "bottom": surfaces.SetBottom(handle, value); break;
                    default: failures.Add($"{id}: unknown setter"); break;
                }
            }
            else if (id == "surface-release")
            {
                Expect(failures, id, "AX", ax, (ushort)surfaces.Release((short)handle));
                Assert.False(surfaces.IsAllocated(handle));
            }
            else
            {
                Assert.True(c.GetProperty("return_contract").GetBoolean(), id);
                var actual = id.Split('-')[0] switch
                {
                    "left" => surfaces.Left(handle),
                    "right" => surfaces.Right(handle),
                    "top" => surfaces.Top(handle),
                    "bottom" => surfaces.Bottom(handle),
                    _ => throw new InvalidDataException(id),
                };
                Expect(failures, id, "AX", ax, (ushort)actual);
            }
            replayed++;
        }
        output.WriteLine($"surface geometry: {replayed} replayed");
        Assert.Empty(failures);
        Assert.Equal(14, replayed);
    }
}
