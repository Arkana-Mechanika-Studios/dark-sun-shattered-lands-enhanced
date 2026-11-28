using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DarkSun.Host.Tests;

/// <summary>
/// One of the recording track's original indexed frames (the maintainers' notes (not published), contracts/presentation_frames/interface-first/index.json): 64,000 palette indices and the active
/// 256-entry palette as RGB bytes. The files are private (build/runtime, never committed); a replay prints NOT REPLAYABLE when one is absent or does not match its hash.
/// </summary>
internal sealed class OriginalFrame
{
    public const int Width = 320;
    public const int Height = 200;
    public const string Delivery = "2026-10-24-original-frames-v4";

    private OriginalFrame(string id, byte[] indices, byte[] palette)
    {
        Id = id;
        Indices = indices;
        Palette = palette;
    }

    public string Id { get; }

    /// <summary>320 x 200 palette indices, row-major.</summary>
    public byte[] Indices { get; }

    /// <summary>768 RGB8 bytes (the six-bit DAC replicated).</summary>
    public byte[] Palette { get; }

    /// <summary>The checkout's build/runtime folder (found upward from the test binaries), or null.</summary>
    public static string? RuntimeFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "build", "runtime");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    /// <summary>The rewrite folder (contracts live under oracle/).</summary>
    public static string? RewriteFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return Path.Combine(dir.FullName);
            }
        }
        return null;
    }

    /// <summary>The frame, or null (with the reason) when the private file is absent or differs from the committed hashes.</summary>
    public static OriginalFrame? Load(string id, out string reason)
    {
        reason = "";
        var rewrite = RewriteFolder();
        if (rewrite is null)
        {
            reason = "the checkout's contracts are not at hand";
            return null;
        }
        var indexPath = Path.Combine(rewrite, "oracle", "contracts", "presentation_frames", "interface-first", "index.json");
        if (!File.Exists(indexPath))
        {
            reason = "the frame index is not in this checkout: presentation_frames/interface-first";
            return null;
        }
        using var index = JsonDocument.Parse(File.ReadAllText(indexPath));
        var entry = index.RootElement.GetProperty("frames").EnumerateArray().Single(f => f.GetProperty("id").GetString() == id);
        // this checkout, the project folder or a sibling checkout (the main checkout has no capture of its own)
        var relative = Path.Combine("build", "runtime", Delivery, id, id + ".frame.gz");
        var file = FrameReplayKit.Roots().Select(root => Path.Combine(root, relative)).FirstOrDefault(File.Exists);
        if (file is null)
        {
            reason = "the private frame has expired or was never captured here: " + relative;
            return null;
        }
        var compressed = File.ReadAllBytes(file);
        if (Hex(SHA256.HashData(compressed)) != entry.GetProperty("compressed_sha256").GetString())
        {
            reason = "the compressed frame does not match its committed hash";
            return null;
        }
        using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
        var payload = new byte[Width * Height + 768];
        gzip.ReadExactly(payload);
        if (Hex(SHA256.HashData(payload)) != entry.GetProperty("payload_sha256").GetString())
        {
            reason = "the payload does not match its committed hash";
            return null;
        }
        return new OriginalFrame(id, payload[..(Width * Height)], payload[(Width * Height)..]);
    }

    private static string Hex(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();
}

/// <summary>A difference between two indexed frames: the count, the connected regions and the PNG writer for the diff images (build/runtime only).</summary>
internal sealed class FrameDiff
{
    public sealed record Region(int Left, int Top, int Right, int Bottom, int Pixels)
    {
        public override string ToString() => $"({Left},{Top})-({Right},{Bottom}) {Right - Left + 1}x{Bottom - Top + 1}, {Pixels} px";
    }

    public FrameDiff(byte[] original, byte[] actual)
    {
        Mask = new bool[OriginalFrame.Width * OriginalFrame.Height];
        for (var i = 0; i < Mask.Length; i++)
        {
            Mask[i] = original[i] != actual[i];
            Count += Mask[i] ? 1 : 0;
        }
        Regions = Components(Mask);
    }

    public bool[] Mask { get; }

    public int Count { get; }

    /// <summary>The connected regions (8-neighbourhood) of differing pixels, largest first.</summary>
    public IReadOnlyList<Region> Regions { get; }

    private static List<Region> Components(bool[] mask)
    {
        var seen = new bool[mask.Length];
        var regions = new List<Region>();
        var stack = new Stack<int>();
        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start])
            {
                continue;
            }
            int left = OriginalFrame.Width, top = OriginalFrame.Height, right = 0, bottom = 0, pixels = 0;
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                int x = p % OriginalFrame.Width, y = p / OriginalFrame.Width;
                (left, top, right, bottom, pixels) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y), pixels + 1);
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if ((uint)nx < OriginalFrame.Width && (uint)ny < OriginalFrame.Height && mask[ny * OriginalFrame.Width + nx] && !seen[ny * OriginalFrame.Width + nx])
                        {
                            seen[ny * OriginalFrame.Width + nx] = true;
                            stack.Push(ny * OriginalFrame.Width + nx);
                        }
                    }
                }
            }
            regions.Add(new Region(left, top, right, bottom, pixels));
        }
        return [.. regions.OrderByDescending(r => r.Pixels)];
    }

    /// <summary>The text of the report: count, top regions.</summary>
    public string Report(string name, bool palettesEqual, int top = 10)
    {
        var text = new StringBuilder();
        text.AppendLine($"{name}: {(Count == 0 ? "equal" : Count + " differing pixels")} (frame of {Mask.Length}); palette {(palettesEqual ? "equal" : "DIFFERENT")}; {Regions.Count} regions");
        foreach (var region in Regions.Take(top))
        {
            text.AppendLine("  " + region);
        }
        return text.ToString();
    }

    /// <summary>Writes a 320 x 200 RGB PNG (private diagnostics under build/runtime).</summary>
    public static void WritePng(string path, byte[] rgb)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var row = 1 + OriginalFrame.Width * 3;
        var raw = new byte[OriginalFrame.Height * row];
        for (var y = 0; y < OriginalFrame.Height; y++)
        {
            Array.Copy(rgb, y * OriginalFrame.Width * 3, raw, y * row + 1, OriginalFrame.Width * 3);
        }
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, true))
        {
            z.Write(raw);
        }
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, OriginalFrame.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), OriginalFrame.Height);
        header[8] = 8;
        header[9] = 2;
        Chunk(file, "IHDR", header);
        Chunk(file, "IDAT", compressed.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        var word = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        stream.Write(word);
        var body = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        stream.Write(body);
        var crc = 0xFFFFFFFFu;
        foreach (var b in body)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        stream.Write(word);
    }

    /// <summary>The original, the C# frame and the mask as three PNGs in build/runtime/&lt;date&gt;-framereplay/ (private diagnostics, never committed).</summary>
    public void WriteImages(string name, byte[] originalIndices, byte[] originalPalette, byte[] actualIndices, byte[] actualPalette, bool palettesEqual)
    {
        var runtime = OriginalFrame.RuntimeFolder();
        if (runtime is null)
        {
            return;
        }
        var folder = Path.Combine(runtime, "2026-10-24-framereplay");
        static byte[] Rgb(byte[] indices, byte[] palette)
        {
            var rgb = new byte[indices.Length * 3];
            for (var i = 0; i < indices.Length; i++)
            {
                Array.Copy(palette, indices[i] * 3, rgb, i * 3, 3);
            }
            return rgb;
        }
        WritePng(Path.Combine(folder, name + "-original.png"), Rgb(originalIndices, originalPalette));
        WritePng(Path.Combine(folder, name + "-csharp.png"), Rgb(actualIndices, actualPalette));
        var mask = new byte[Mask.Length * 3];
        for (var i = 0; i < Mask.Length; i++)
        {
            mask[i * 3] = mask[i * 3 + 1] = mask[i * 3 + 2] = (byte)(Mask[i] ? 255 : 0);
        }
        WritePng(Path.Combine(folder, name + "-mask.png"), mask);
        File.WriteAllText(Path.Combine(folder, name + "-report.txt"), Report(name, palettesEqual, 40));
    }
}
