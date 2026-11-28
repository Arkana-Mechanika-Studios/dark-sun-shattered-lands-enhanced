using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Scripting;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The shared half of the replays of the recording track's original indexed frames beyond the two of <see cref="OriginalFrameReplayTests"/>: where the private frames and the saves are,
/// how a frame is checked against its committed hashes, and how the arena is brought into the state a frame was taken in. The frames and saves are private (build/runtime, test saves folder): a replay prints NOT
/// REPLAYABLE and returns when one is absent.
/// </summary>
internal static class FrameReplayKit
{
    /// <summary>The roots to look in, in order: this checkout, the shared project folder (DSUN_INPUTS, or above the .worktrees folder this checkout is in) and the sibling checkouts of the project.</summary>
    public static IEnumerable<string> Roots()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? checkout = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                checkout = dir.FullName;
                break;
            }
        }
        var project = Environment.GetEnvironmentVariable("DSUN_INPUTS");
        if (string.IsNullOrEmpty(project) && checkout is not null)
        {
            var parent = Directory.GetParent(checkout);
            project = parent is { Name: ".worktrees" } ? parent.Parent?.FullName : checkout;
        }
        var candidates = new List<string?> { checkout, project };
        if (project is not null && Directory.Exists(Path.Combine(project, ".worktrees")))
        {
            candidates.AddRange(Directory.GetDirectories(Path.Combine(project, ".worktrees")));
        }
        foreach (var candidate in candidates)
        {
            if (candidate is not null && seen.Add(Path.GetFullPath(candidate)))
            {
                yield return Path.GetFullPath(candidate);
            }
        }
    }

    /// <summary>The checkout the test binaries are in.</summary>
    public static string? Checkout() => Roots().FirstOrDefault();

    /// <summary>A save by name under test saves folder of this checkout, the project folder or a sibling checkout.</summary>
    public static string? Save(string name) => Roots().Select(root => Path.Combine(root, "build", "saves", name)).FirstOrDefault(File.Exists);

    /// <summary>One original frame: the indices and the active palette.</summary>
    public sealed record Frame(string Id, byte[] Indices, byte[] Palette);

    /// <summary>The frame of an index (a folder of contracts/presentation_frames), or null with the reason when the private file is absent or differs from the committed hashes.</summary>
    public static Frame? Load(string indexFolder, string id, out string reason)
    {
        reason = "";
        var rewrite = OriginalFrame.RewriteFolder();
        if (rewrite is null)
        {
            reason = "the rewrite folder is not at hand";
            return null;
        }
        var indexPath = Path.Combine(rewrite, "oracle", "contracts", "presentation_frames", indexFolder, "index.json");
        if (!File.Exists(indexPath))
        {
            reason = "the frame index is not in this checkout: presentation_frames/" + indexFolder;
            return null;
        }
        using var index = JsonDocument.Parse(File.ReadAllText(indexPath));
        var entry = index.RootElement.GetProperty("frames").EnumerateArray().Single(f => f.GetProperty("id").GetString() == id);
        var relative = entry.GetProperty("private_file").GetString()!;
        var from = entry.TryGetProperty("private_checkout_from_project", out var p) ? p.GetString() : null;
        var file = Roots().SelectMany(root => new[] { Path.Combine(root, relative), from is null ? "" : Path.Combine(root, from, relative) }).FirstOrDefault(File.Exists);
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
        var payload = new byte[OriginalFrame.Width * OriginalFrame.Height + 768];
        gzip.ReadExactly(payload);
        if (Hex(SHA256.HashData(payload)) != entry.GetProperty("payload_sha256").GetString())
        {
            reason = "the payload does not match its committed hash";
            return null;
        }
        return new Frame(id, payload[..(OriginalFrame.Width * OriginalFrame.Height)], payload[(OriginalFrame.Width * OriginalFrame.Height)..]);
    }

    private static string Hex(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();

    /// <summary>The arena (or another numbered save) as the native load leaves it, over a hidden GUI session, with <paramref name="text"/> as the script text.</summary>
    public static (GameSession Game, GuiSession Gui, GuiInterface Ui, List<GffArchive> Objects)? Open(ITestOutputHelper output, string save = "SAVE01.SAV", Func<GuiSession, IScriptText>? text = null)
    {
        var folder = GameDirectory.Locate();
        var path = Save(save);
        if (folder is null || path is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")) || !SDL_Init(InitVideo))
        {
            output.WriteLine($"NOT REPLAYABLE: the player's game, {save} or SDL is not at hand");
            return null;
        }
        var resource = OriginalFrameReplayTests.Archive("RESOURCE.GFF");
        var gui = new GuiSession(folder, visible: false);
        var objects = new List<GffArchive>();
        var game = GameSession.Open(folder, path, text?.Invoke(gui) ?? new NoText(), (region, shared, shared2) =>
        {
            objects.Clear();
            objects.AddRange([shared2, region]);
            return new RendererWorldView(new WorldRenderer(region, shared, shared2, resource));
        }, _ => { });
        // orig: the scene set-up sub_60B90 (overlay 155) stores 0xFE in DS:3C02, the captions' ink entry; the product sets it where the text window is built (GuiTextWindow), which this replay does not build
        gui.Stack.Text.CaptionInk = 0xFE;
        var screens = gui.CharacterScreens(game, folder, objects);
        var ui = new GuiInterface(gui.Stack, game.World, GuiArt.Load(resource, OriginalFrameReplayTests.Archive("GPLDATA.GFF")), screens,
            new GuiInterfaceHost(game.Update.Stepping, (viewX, viewY, screenX, screenY) => game.View.ObjectAt(game.World, viewX, viewY, screenX, screenY) ?? -1));
        return (game, gui, ui, objects);
    }

    /// <summary>A script text that says nothing.</summary>
    public sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    /// <summary>The session's page against a frame: the report (written to the output), the pictures under build/runtime/2026-10-25-frames and the counts.</summary>
    public static (int Pixels, List<int> Palette) Measure(ITestOutputHelper output, string name, Frame original, GuiSession gui, byte[]? page = null)
    {
        page ??= gui.Stack.Screen.Pixels;
        var diff = new FrameDiff(original.Indices, page);
        var mine = OriginalFrameReplayTests.DacBytes(gui);
        var entries = Enumerable.Range(0, 256).Where(i => !original.Palette.AsSpan(i * 3, 3).SequenceEqual(mine.AsSpan(i * 3, 3))).ToList();
        output.WriteLine(diff.Report(name, entries.Count == 0));
        output.WriteLine($"  as colours (each frame through its own palette): {RgbDifferences(original, mine, page)} pixels differ");
        output.WriteLine($"  palette: {entries.Count} entries differ" + (entries.Count == 0 ? "" : " (" + string.Join(",", entries.Take(24)) + ")"));
        if (Checkout() is { } checkout)
        {
            var folder = Path.Combine(checkout, "build", "runtime", "2026-10-25-frames");
            static byte[] Rgb(byte[] indices, byte[] palette)
            {
                var rgb = new byte[indices.Length * 3];
                for (var i = 0; i < indices.Length; i++)
                {
                    Array.Copy(palette, indices[i] * 3, rgb, i * 3, 3);
                }
                return rgb;
            }
            FrameDiff.WritePng(Path.Combine(folder, name + "-original.png"), Rgb(original.Indices, original.Palette));
            FrameDiff.WritePng(Path.Combine(folder, name + "-csharp.png"), Rgb(page, mine));
            var mask = new byte[diff.Mask.Length * 3];
            for (var i = 0; i < diff.Mask.Length; i++)
            {
                mask[i * 3] = mask[i * 3 + 1] = mask[i * 3 + 2] = (byte)(diff.Mask[i] ? 255 : 0);
            }
            FrameDiff.WritePng(Path.Combine(folder, name + "-mask.png"), mask);
        }
        return (diff.Count, entries);
    }

    /// <summary>The pixels whose colour differs when each frame is shown through its own palette (a different index order for the same colours does not count).</summary>
    public static int RgbDifferences(Frame original, byte[] palette, byte[] page)
    {
        var count = 0;
        for (var i = 0; i < page.Length; i++)
        {
            if (!original.Palette.AsSpan(original.Indices[i] * 3, 3).SequenceEqual(palette.AsSpan(page[i] * 3, 3)))
            {
                count++;
            }
        }
        return count;
    }

    /// <summary>The ratchet: the count may not grow past the measured one; lower it when the C# gets closer.</summary>
    public static void Ratchet(string name, int pixels, int ratchet, List<int> palette, int paletteRatchet)
    {
        Assert.True(pixels <= ratchet, $"{pixels} pixels differ from {name} (ratchet {ratchet})");
        Assert.True(palette.Count <= paletteRatchet, $"{palette.Count} palette entries differ from {name} (ratchet {paletteRatchet})");
    }
}
