using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Host.Sdl;

namespace DarkSun.Host.Tests;

/// <summary>
/// The screen witness of a sweep packet (screen-witness.json, dsun.cr16-screen-witness.v1, written by the recorder (not published)): per witnessed event the hashes of the page the original
/// displayed (the CRTC's page of VGA memory, 64,000 indices) and of its DAC (768 six-bit bytes) once the event ended, a hash per band of 16 rows and per 16 palette entries, and with mode
/// "presents" the frames its display exchanges showed during the event. <see cref="Summarize"/> is the same function as the recorder's, applied to the page the C# host presents.
/// </summary>
internal static class ScreenWitness
{
    public const string Schema = "dsun.cr16-screen-witness.v1";
    public const int Width = 320, Height = 200, BandRows = 16, PaletteBand = 16;

    /// <summary>One witnessed frame.</summary>
    public sealed record Frame(string Page, string Palette, string[] Bands, string[] PaletteBands, int Colours, string? PrivateFrame = null, (int X, int Y)? Mouse = null);

    /// <summary>One witnessed event: its end frame and, in mode "presents", the frames shown during it (consecutive repeats folded).</summary>
    public sealed record Event(string Id, string Mode, Frame End, IReadOnlyList<Frame> Presents);

    private static string Short(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data))[..16];

    /// <summary>The witness of a page (row-major indices) and a DAC (six-bit bytes).</summary>
    public static Frame Summarize(ReadOnlySpan<byte> pixels, ReadOnlySpan<byte> dac)
    {
        if (pixels.Length != Width * Height || dac.Length != 768)
        {
            throw new ArgumentException("A screen witness takes 64000 index bytes and 768 DAC bytes.");
        }
        var bands = new List<string>();
        for (var at = 0; at < pixels.Length; at += Width * BandRows)
        {
            bands.Add(Short(pixels.Slice(at, Math.Min(Width * BandRows, pixels.Length - at))));
        }
        var paletteBands = new List<string>();
        for (var at = 0; at < 768; at += 3 * PaletteBand)
        {
            paletteBands.Add(Short(dac.Slice(at, 3 * PaletteBand)));
        }
        var seen = new bool[256];
        var colours = 0;
        foreach (var p in pixels)
        {
            if (!seen[p])
            {
                seen[p] = true;
                colours++;
            }
        }
        return new Frame(Convert.ToHexStringLower(SHA256.HashData(pixels)), Convert.ToHexStringLower(SHA256.HashData(dac)), [.. bands], [.. paletteBands], colours);
    }

    private static Frame Parse(JsonNode node) => new((string)node["page_sha256"]!, (string)node["palette_sha256"]!,
        [.. node["bands"]!.AsArray().Select(b => (string)b!)], [.. node["palette_bands"]!.AsArray().Select(b => (string)b!)], (int)node["colours"]!, (string?)node["private_frame"],
        node["pointer"]?["mouse"] is JsonArray m ? ((int)m[0]!, (int)m[1]!) : null);

    /// <summary>The packet's witnessed events by id, or null when the packet has no screen witness (an old packet: nothing is compared).</summary>
    public static Dictionary<string, Event>? Load(string packetFolder)
    {
        var path = Path.Combine(packetFolder, "screen-witness.json");
        if (!File.Exists(path))
        {
            return null;
        }
        var root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(Schema, (string?)root["schema"]);
        return root["events"]!.AsArray().Select(e => new Event((string)e!["event_id"]!, (string)e["mode"]!, Parse(e["end"]!),
            e["presents"]?["frames"]?.AsArray().Select(f => Parse(f!)).ToList() ?? [])).ToDictionary(e => e.Id);
    }

    /// <summary>Where the original's mouse was at the first witnessed event (the recorder never moves it), or null: the C# rig puts its pointer there before the GUI starts.</summary>
    public static (int X, int Y)? Pointer(Dictionary<string, Event>? events) => events?.Values.Select(e => e.End.Mouse).FirstOrDefault(m => m is not null);

    /// <summary>Whether two frames are the same picture (page and palette).</summary>
    public static bool Same(Frame a, Frame b) => a.Page == b.Page && a.Palette == b.Palette;

    /// <summary>Null when equal; else where they differ: the bands of rows and of palette entries.</summary>
    public static string? Difference(Frame original, Frame actual)
    {
        if (Same(original, actual))
        {
            return null;
        }
        var parts = new List<string>();
        if (original.Page != actual.Page)
        {
            var bands = Enumerable.Range(0, original.Bands.Length).Where(i => original.Bands[i] != actual.Bands[i]).Select(i => $"{i * BandRows}-{Math.Min(Height, (i + 1) * BandRows) - 1}");
            parts.Add($"page rows {string.Join(",", bands)} (colours original {original.Colours}, C# {actual.Colours})");
        }
        if (original.Palette != actual.Palette)
        {
            var bands = Enumerable.Range(0, original.PaletteBands.Length).Where(i => original.PaletteBands[i] != actual.PaletteBands[i]).Select(i => $"{i * PaletteBand}-{(i + 1) * PaletteBand - 1}");
            parts.Add($"palette entries {string.Join(",", bands)}");
        }
        return string.Join("; ", parts);
    }

    /// <summary>A sequence with consecutive equal frames folded into one.</summary>
    public static List<Frame> Fold(IEnumerable<Frame> frames)
    {
        var folded = new List<Frame>();
        foreach (var f in frames)
        {
            if (folded.Count == 0 || !Same(folded[^1], f))
            {
                folded.Add(f);
            }
        }
        return folded;
    }
}

/// <summary>
/// The C# half of a packet's screen witness on a running replay: every page the session presents is summarised (<see cref="SdlScreen.Observer"/>), and after a witnessed event the frame the host
/// shows then (the world window's composition, as its loop presents after a pass, or for the cold-start rig the last page presented) is compared with the original's end frame; in mode "presents"
/// the frames shown during the event are compared too, each side folded and trimmed of the frame the previous event ended on. DSUN_WITNESS_DUMP=&lt;folder under build/runtime&gt; writes the C#
/// frame of every differing event as a PNG and, when the recording kept its raw frame (DSUN_WITNESS_FRAMES=1 at record time, build/runtime/&lt;date&gt;-witness-frames), the original's and the mask
/// with the differing regions.
/// </summary>
internal sealed class ScreenWitnessReplay
{
    private readonly Dictionary<string, ScreenWitness.Event> _expected;
    private readonly GuiSession _gui;
    private readonly List<ScreenWitness.Frame> _presents = [];

    // with DSUN_WITNESS_DUMP: the pages presented during the event (indices then DAC), for the shown frames' pictures
    private readonly List<byte[]> _rawPresents = [];
    private ScreenWitness.Frame? _previousOriginal, _previousActual;

    public ScreenWitnessReplay(GuiSession gui, Dictionary<string, ScreenWitness.Event> expected)
    {
        (_gui, _expected) = (gui, expected);
        var keep = Environment.GetEnvironmentVariable("DSUN_WITNESS_DUMP") is { Length: > 0 };
        gui.Screen.Observer = page =>
        {
            _presents.Add(ScreenWitness.Summarize(page.Pixels, gui.Dac.Colors));
            if (keep)
            {
                _rawPresents.Add([.. page.Pixels, .. gui.Dac.Colors]);
            }
        };
    }

    /// <summary>The colour-cycle ranges (first entry, count) running on the C# side, for the palette-phase check; none: no check.</summary>
    public Func<IEnumerable<(int First, int Count)>>? CycleRanges { get; set; }

    /// <summary>The witnessed events whose frame equals the original's once the C# cycled ranges are rotated (see <see cref="CyclePhase"/>).</summary>
    public int CyclePhaseEvents { get; private set; }

    // the rotations of the C# colour-cycle ranges (each up to its length) under which the DAC hashes to the original's palette, or null when none does
    private string? CyclePhase(string originalPalette)
    {
        var ranges = CycleRanges?.Invoke().Where(r => r.Count > 1).Distinct().ToList();
        if (Environment.GetEnvironmentVariable("DSUN_WITNESS_DEBUG") is { Length: > 0 })
        {
            Lines.Add("    cycle ranges: " + string.Join(" ", ranges ?? []));
        }
        if (ranges is null || ranges.Count == 0 || ranges.Aggregate(1L, (n, r) => n * r.Count) > 1 << 20)
        {
            return null;
        }
        var dac = _gui.Dac.Colors.ToArray();
        var steps = new int[ranges.Count];
        while (true)
        {
            var trial = (byte[])dac.Clone();
            for (var k = 0; k < ranges.Count; k++)
            {
                var (first, count) = ranges[k];
                for (var e = 0; e < count; e++)
                {
                    var from = (first + (e - steps[k] + count) % count) & 0xFF;
                    Array.Copy(dac, from * 3, trial, ((first + e) & 0xFF) * 3, 3);
                }
            }
            if (Convert.ToHexStringLower(SHA256.HashData(trial)) == originalPalette)
            {
                return string.Join(", ", ranges.Select((r, k) => $"entries {r.First}-{r.First + r.Count - 1} rotated {steps[k]}"));
            }
            var at = 0;
            while (at < ranges.Count && ++steps[at] == ranges[at].Count)
            {
                steps[at++] = 0;
            }
            if (at == ranges.Count)
            {
                return null;
            }
        }
    }

    /// <summary>Which pixels of the screen the world's drawing covers (a scratch drawing of the current view); none: the stack page's own cover marks are used.</summary>
    public Func<bool[]?>? WorldCovered { get; set; }

    /// <summary>The witnessed events whose page equals the original's once the pixels no C# draw covered are given one colour (see <see cref="HoleResidue"/>).</summary>
    public int HoleResidueEvents { get; private set; }

    // the most uncovered pixels the residue check accepts: the transparent pixels of the tiles in view (one per such tile), never a region a draw left out
    private const int MostHoles = 64;

    // the colour that, put in every pixel of the stack page no draw covered, makes the page hash to the original's, or null: the tile-hole residue (BUG (changed)
    // sub_31D62-tile-hole-page-residue): the original's page keeps an earlier frame's pixel where a tile is transparent, the C# page is cleared before the compose
    private string? HoleResidue(string originalPage)
    {
        var page = _gui.Stack.Screen;
        // the pixels no draw of the frame covered; with the world's own drawing at hand, those its drawing leaves (a screen's windows over the world do not mark the page's cover)
        var world = WorldCovered?.Invoke();
        var holes = world is null ? Enumerable.Range(0, page.Pixels.Length).Where(i => !page.Covered[i]).ToArray()
            : Enumerable.Range(0, page.Pixels.Length).Where(i => !world[i] && page.Pixels[i] == 0).ToArray();
        if (holes.Length == 0 || holes.Length > MostHoles)
        {
            return null;
        }
        var trial = (byte[])page.Pixels.Clone();
        for (var colour = 0; colour < 256; colour++)
        {
            foreach (var i in holes)
            {
                trial[i] = (byte)colour;
            }
            if (Convert.ToHexStringLower(SHA256.HashData(trial)) == originalPage)
            {
                return $"{holes.Length} uncovered pixels, colour {colour} there in the original, first at ({holes[0] % ScreenWitness.Width}, {holes[0] / ScreenWitness.Width})";
            }
        }
        return null;
    }

    /// <summary>The witnessed events compared, those that differ and the first difference.</summary>
    public int Compared { get; private set; }
    public int Differing { get; private set; }
    public string? First { get; private set; }
    public List<string> Lines { get; } = [];

    /// <summary>The end of an event: <paramref name="compose"/> may draw and present the frame the host shows then; the frame compared is the last page presented.</summary>
    public void After(string id, Action? compose)
    {
        if (!_expected.TryGetValue(id, out var w))
        {
            _presents.Clear();
            _rawPresents.Clear();
            return;
        }
        var shown = new List<ScreenWitness.Frame>(_presents);
        var rawShown = new List<byte[]>(_rawPresents);
        _rawPresents.Clear();
        compose?.Invoke();
        // the stack's page (the host draws on the one page it shows) and the DAC as it is now (the VGA applies the palette registers live)
        var end = ScreenWitness.Summarize(_gui.Stack.Screen.Pixels, _gui.Dac.Colors);
        _presents.Clear();
        Compared++;
        var problems = new List<string>();
        var compared = end;
        if (w.End.Palette != end.Palette && CyclePhase(w.End.Palette) is { } phase)
        {
            // CAPTURE: the colour cycles' phase is process history (the original's main loop rotated them before the recording's start and keeps the phase until a
            // palette reload); the DAC equals the original's once the C# cycled ranges are rotated as found, so only the page is compared
            CyclePhaseEvents++;
            Lines.Add($"  screen {id}: palette equal up to the colour-cycle phase ({phase})");
            compared = end with { Palette = w.End.Palette, PaletteBands = w.End.PaletteBands };
        }
        if (w.End.Page != compared.Page && HoleResidue(w.End.Page) is { } holes)
        {
            // BUG (changed) sub_31D62-tile-hole-page-residue (docs/verification/original-bugs.json): the page pixels no draw of the C# frame covered (a tile's transparent pixel)
            // show what the original's page held there before; filled with one colour the page is the original's, so only that registered change differs
            HoleResidueEvents++;
            Lines.Add($"  screen {id}: page equal up to the tile-hole page residue ({holes})");
            compared = compared with { Page = w.End.Page, Bands = w.End.Bands };
        }
        if (ScreenWitness.Difference(w.End, compared) is { } d)
        {
            problems.Add("end frame: " + d);
        }
        if (w.Mode == "presents")
        {
            static List<ScreenWitness.Frame> Trim(List<ScreenWitness.Frame> frames, ScreenWitness.Frame? previous)
            {
                while (frames.Count > 1 && previous is not null && ScreenWitness.Same(frames[0], previous))
                {
                    frames.RemoveAt(0);
                }
                return frames;
            }
            var o = Trim(ScreenWitness.Fold(w.Presents.Append(w.End)), _previousOriginal);
            var a = Trim(ScreenWitness.Fold(shown.Append(end)), _previousActual);
            var k = 0;
            while (k < o.Count && k < a.Count && ScreenWitness.Same(o[k], a[k]))
            {
                k++;
            }
            if (Environment.GetEnvironmentVariable("DSUN_WITNESS_DEBUG") is { Length: > 0 })
            {
                Lines.Add("    original shown: " + string.Join(" ", o.Select(f => f.Page[..8])));
                Lines.Add("    C# shown:       " + string.Join(" ", a.Select(f => f.Page[..8])));
            }
            if (k < o.Count || k < a.Count)
            {
                problems.Add($"shown frames original {o.Count}, C# {a.Count}, first difference at frame {k}" + (k < o.Count && k < a.Count ? ": " + ScreenWitness.Difference(o[k], a[k]) : ""));
            }
        }
        _previousOriginal = w.End;
        _previousActual = end;
        if (problems.Count == 0)
        {
            Lines.Add($"  screen {id}: equal ({w.Mode})");
            return;
        }
        Differing++;
        var line = $"{id}: " + string.Join(" | ", problems);
        First ??= line;
        Lines.Add("  screen " + line);
        Dump(id, w.End.PrivateFrame);
        if (w.Mode == "presents")
        {
            DumpPresents(id, w, rawShown);
        }
    }

    // the shown frames of a differing event in mode presents: the C#'s pages as presented and the original's raw frames when the recording kept them, numbered in order
    private static void DumpPresents(string id, ScreenWitness.Event w, List<byte[]> raw)
    {
        if (Environment.GetEnvironmentVariable("DSUN_WITNESS_DUMP") is not { Length: > 0 } folder)
        {
            return;
        }
        for (var k = 0; k < raw.Count; k++)
        {
            FrameDiff.WritePng(Path.Combine(folder, $"{id}-csharp-p{k:D3}.png"), ToRgb(raw[k][..64000], raw[k][64000..]));
        }
        for (var k = 0; k < w.Presents.Count; k++)
        {
            if (w.Presents[k].PrivateFrame is { } name && FrameReplayKit.Roots().Select(r => Path.Combine(r, name)).FirstOrDefault(File.Exists) is { } path)
            {
                using var gzip = new System.IO.Compression.GZipStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress);
                var payload = new byte[64000 + 768];
                gzip.ReadExactly(payload);
                FrameDiff.WritePng(Path.Combine(folder, $"{id}-original-p{k:D3}.png"), ToRgb(payload[..64000], payload[64000..]));
            }
        }
    }

    private static byte[] ToRgb(byte[] indices, byte[] dac)
    {
        var rgb = new byte[indices.Length * 3];
        for (var i = 0; i < indices.Length; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                rgb[i * 3 + c] = DarkSun.Presentation.IndexedCanvas.Expand(dac[indices[i] * 3 + c]);
            }
        }
        return rgb;
    }

    private static byte[] Gzip(byte[] data)
    {
        using var memory = new MemoryStream();
        using (var gzip = new System.IO.Compression.GZipStream(memory, System.IO.Compression.CompressionLevel.Optimal))
        {
            gzip.Write(data);
        }
        return memory.ToArray();
    }

    // the diagnostic pictures of a differing event (private, under build/runtime)
    private void Dump(string id, string? privateFrame)
    {
        if (Environment.GetEnvironmentVariable("DSUN_WITNESS_DUMP") is not { Length: > 0 } folder)
        {
            return;
        }
        Directory.CreateDirectory(folder);
        var page = _gui.Stack.Screen.Pixels;
        var dac = _gui.Dac.Colors.ToArray();
        static byte[] Rgb(byte[] indices, byte[] dac)
        {
            var rgb = new byte[indices.Length * 3];
            for (var i = 0; i < indices.Length; i++)
            {
                for (var c = 0; c < 3; c++)
                {
                    rgb[i * 3 + c] = DarkSun.Presentation.IndexedCanvas.Expand(dac[indices[i] * 3 + c]);
                }
            }
            return rgb;
        }
        FrameDiff.WritePng(Path.Combine(folder, id + "-csharp.png"), Rgb(page, dac));
        File.WriteAllBytes(Path.Combine(folder, id + "-csharp.frame.gz"), Gzip([.. page, .. dac]));
        var raw = privateFrame is null ? null : FrameReplayKit.Roots().Select(r => Path.Combine(r, privateFrame)).FirstOrDefault(File.Exists);
        if (raw is null)
        {
            Lines.Add("    (no raw original frame: record with DSUN_WITNESS_FRAMES=1 to keep one under build/runtime)");
            return;
        }
        using var gzip = new System.IO.Compression.GZipStream(File.OpenRead(raw), System.IO.Compression.CompressionMode.Decompress);
        var payload = new byte[64000 + 768];
        gzip.ReadExactly(payload);
        var original = payload[..64000];
        var originalDac = payload[64000..];
        FrameDiff.WritePng(Path.Combine(folder, id + "-original.png"), Rgb(original, originalDac));
        var diff = new FrameDiff(original, page);
        var mask = new byte[diff.Mask.Length * 3];
        for (var i = 0; i < diff.Mask.Length; i++)
        {
            mask[i * 3] = mask[i * 3 + 1] = mask[i * 3 + 2] = (byte)(diff.Mask[i] ? 255 : 0);
        }
        FrameDiff.WritePng(Path.Combine(folder, id + "-mask.png"), mask);
        var entries = Enumerable.Range(0, 256).Where(i => !originalDac.AsSpan(i * 3, 3).SequenceEqual(dac.AsSpan(i * 3, 3))).ToList();
        Lines.Add($"    {diff.Count} pixels differ in {diff.Regions.Count} regions: " + string.Join("; ", diff.Regions.Take(6)) + $"; palette entries differing {entries.Count}" +
            (entries.Count == 0 ? "" : " (" + string.Join(",", entries.Take(16)) + ")"));
    }
}

/// <summary>The recorder's and the replay's witness function agree on a fixed synthetic frame (the hashes printed by oracle/screen_witness.summarize).</summary>
public sealed class ScreenWitnessTests
{
    [Fact]
    public void SummaryMatchesTheRecorders()
    {
        var pixels = new byte[64000];
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = (byte)((i * 7 + i / 320) & 255);
        }
        var dac = new byte[768];
        for (var i = 0; i < dac.Length; i++)
        {
            dac[i] = (byte)(i % 64);
        }
        var w = ScreenWitness.Summarize(pixels, dac);
        Assert.Equal("d27eb1f3a98e1dbf40b905521f3f1b26e5a7ec071debbe6e39db2d2f3983dc4e", w.Page);
        Assert.Equal("481aab6e475e5a9b3035a28ed6e4692c82fa0ac435490c4d08c8d2331d5b40a5", w.Palette);
        Assert.Equal(13, w.Bands.Length);
        Assert.Equal("7d52482b0325f31a", w.Bands[0]);
        Assert.Equal("bc3a1e97d3098566", w.Bands[12]);
        Assert.Equal("688b8c7448823039", w.PaletteBands[15]);
        Assert.Equal(256, w.Colours);
        pixels[320 * 40] ^= 1;
        Assert.Equal("page rows 32-47 (colours original 256, C# 256)", ScreenWitness.Difference(w, ScreenWitness.Summarize(pixels, dac)));
    }
}
