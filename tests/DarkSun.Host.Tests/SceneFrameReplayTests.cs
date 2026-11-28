using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Host.Sdl;
using DarkSun.Core.Cinematics;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The original's cinematic frames, frame by frame, against the C# movie player (recorded-cinematic packets oracle/contracts/cinematics/opening, arena and sequence;
/// the maintainers' notes (not published)). The packets record the operations of the original's player (palette_write sub_33494 with the first colour, the count and a hash of the bytes written;
/// bitmap gfx_draw_bitmap_checked with frame, page, x, y; page_flip sub_1F014) and, at the return of every bitmap draw and every page flip (capture_mode "resident-frame-boundaries": the
/// paused VGA planes and the active DAC at the native draw return), the SHA-256 of the 64000 visible index bytes and of the 768 active palette bytes expanded to 8 bits. The same product
/// player (SdlStoryScenesHost) is played here on a manual clock with a trace on the same three operations, the visible page and the DAC are hashed at the same boundaries and the two are
/// compared. Without the game folder there is nothing to play.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class SceneFrameReplayTests(ITestOutputHelper output)
{
    private sealed record Op(string Name, string Key, string? FrameIndices, string? FramePalette, int Tick = 0);

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static JsonObject Packet(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "oracle", "contracts", "cinematics", name + ".json");
            if (File.Exists(file))
            {
                return JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
            }
        }
        throw new DirectoryNotFoundException(name);
    }

    private static string Describe(JsonObject e)
    {
        var name = (string)e["name"]!;
        if (name == "palette_write")
        {
            var p = e["palette"]!;
            return $"palette_write first={(int)p["first"]!} count={(int)p["count"]!} {((string)p["sha256"]!)[..12]}";
        }
        if (name == "bitmap")
        {
            var b = e["bitmap"]!;
            return $"bitmap frame={(int)b["frame"]!} page={(int)b["page"]!} x={(int)b["x"]!} y={(int)b["y"]!}";
        }
        return name;
    }

    /// <summary>The original's operations (entry events of the watched kinds) and, for each, the frame hashes taken at its return.</summary>
    private static List<Op> Original(JsonObject packet, params string[] names)
    {
        var frames = new Dictionary<int, JsonNode>();
        foreach (var f in packet["frames"]!.AsArray())
        {
            frames[(int)f!["event_sequence"]!] = f;
        }
        var events = packet["events"]!.AsArray().Select(e => e!.AsObject()).ToList();
        var returns = events.Where(r => (string)r["phase"]! == "return" && r.ContainsKey("entry_sequence")).ToDictionary(r => (int)r["entry_sequence"]!);
        var ops = new List<Op>();
        foreach (var e in events.Where(e => (string)e["phase"]! == "entry" && names.Contains((string)e["name"]!)))
        {
            JsonNode? frame = returns.TryGetValue((int)e["sequence"]!, out var ret) && frames.TryGetValue((int)ret["sequence"]!, out var f) ? f : null;
            ops.Add(new Op((string)e["name"]!, Describe(e), (string?)frame?["indices_sha256"], (string?)frame?["palette_rgb8_sha256"], (int)e["state"]!["movie_tick"]!));
        }
        return ops;
    }

    private (SdlStoryScenesHost Scenes, List<Op> Ops)? Play(int[] warmUp, int[] scenes)
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "CINE.GFF")) || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game (CINE.GFF) is not at hand");
            return null;
        }
        var dac = new VgaDac();
        var stack = GuiStack.Create(GuiGameResources.Open(folder), new GuiStackOptions(Dac: dac));
        var cycles = new PaletteCycles();
        var shell = new ManualMovieShell();
        var scenesHost = SdlStoryScenesHost.Create(stack, dac, cycles, shell, folder, null, _ => { }, enabled: true);
        var ops = new List<Op>();
        // the original's recorder starts from a fresh mode-13h screen (both pages zero); the stack's software cursor is on this one
        Array.Clear(stack.Screen.Pixels);
        string FrameHash() => Hex(stack.Screen.Pixels);
        string PaletteHash()
        {
            var rgb = new byte[768];
            for (var i = 0; i < 768; i++)
            {
                rgb[i] = IndexedCanvas.Expand((byte)(dac.Colors[i] & 0x3F));
            }
            return Hex(rgb);
        }
        scenesHost.Host.Trace = op =>
        {
            switch (op.Name)
            {
                case "palette_write":
                    ops.Add(new Op(op.Name, $"palette_write first={op.A} count={op.B} {Hex(op.Bytes!)[..12]}", null, null, scenesHost.State.Ticks));
                    break;
                case "bitmap":
                    ops.Add(new Op(op.Name, $"bitmap frame={op.A} page={op.B} x={op.X} y={op.Y}", FrameHash(), PaletteHash(), scenesHost.State.Ticks));
                    break;
                default:
                    ops.Add(new Op(op.Name, op.Name, FrameHash(), PaletteHash(), scenesHost.State.Ticks));
                    break;
            }
        };
        for (var code = 0; code < scenesHost.Movie.Operations.Length; code++)
        {
            if (scenesHost.Movie.Operations[code] is { } operation)
            {
                var opcode = code;
                scenesHost.Movie.Operations[code] = operation with
                {
                    Handler = () =>
                    {
                        if (scenesHost.Host.Trace is not null && opcode is 0x05 or 0x06 or 0x16)
                        {
                            var name = opcode switch { 0x05 => "stream_frame", 0x06 => "wait_ticks", _ => "palette_load" };
                            ops.Add(new Op(name, name, null, null, scenesHost.State.Ticks));
                        }
                        return operation.Handler();
                    },
                };
            }
        }
        Assert.True(scenesHost.OpenSceneFile());
        // the arena and sequence packets reuse the player the natural opening initialised: scene 1 has run (untraced) and the packet starts at the controlled call after it
        var trace = scenesHost.Host.Trace;
        scenesHost.Host.Trace = null;
        foreach (var scene in warmUp)
        {
            scenesHost.PlayScene(scene);
        }
        scenesHost.Host.Trace = trace;
        foreach (var scene in scenes)
        {
            scenesHost.PlayScene(scene);
        }
        scenesHost.CloseSceneFile();
        return (scenesHost, ops);
    }

    private static int FirstDivergence(List<Op> original, List<Op> ours)
    {
        for (var k = 0; k < Math.Min(original.Count, ours.Count); k++)
        {
            if (original[k].Key != ours[k].Key)
            {
                return k;
            }
        }
        return original.Count != ours.Count ? Math.Min(original.Count, ours.Count) : -1;
    }

    private static bool IsPump(Op op) => op.Name == "palette_write" && !op.Key.Contains("count=256");

    private (int Equal, int Total, int IndicesDiffer, int PaletteDiffer, int FirstOp, int FirstOpWithoutPump) Compare(string label, List<Op> original, List<Op> ours, params string[] names)
    {
        ours = ours.Where(o => names.Contains(o.Name)).ToList();
        // the colour-cycle pump's writes are paced by the 70 Hz timer against the music clock; the rest of the stream is the player's own operations
        var withoutPump = FirstDivergence(original.Where(o => !IsPump(o)).ToList(), ours.Where(o => !IsPump(o)).ToList());
        var first = FirstDivergence(original, ours);
        output.WriteLine($"{label}: without the pump's writes the first divergence is at op {withoutPump}");
        output.WriteLine($"{label}: original {original.Count} ops, C# {ours.Count} ops; first event-stream divergence at op {first}"
            + (first >= 0 ? $": original [{(first < original.Count ? original[first].Key : "end")}] C# [{(first < ours.Count ? ours[first].Key : "end")}]" : ""));
        // the frames in order (the n-th frame of each side), whatever the event streams do
        var of = original.Where(o => o.FrameIndices is not null).ToList();
        var cf = ours.Where(o => o.FrameIndices is not null).ToList();
        int equal = 0, indices = 0, palette = 0;
        for (var k = 0; k < Math.Min(of.Count, cf.Count); k++)
        {
            var i = of[k].FrameIndices == cf[k].FrameIndices;
            var p = of[k].FramePalette == cf[k].FramePalette;
            equal += i && p ? 1 : 0;
            indices += i ? 0 : 1;
            palette += p ? 0 : 1;
        }
        for (var k = 0; k < Math.Min(of.Count, cf.Count); k++)
        {
            if (of[k].FrameIndices != cf[k].FrameIndices || of[k].FramePalette != cf[k].FramePalette)
            {
                output.WriteLine($"  frame {k}: {(of[k].FrameIndices == cf[k].FrameIndices ? "" : "INDICES ")}{(of[k].FramePalette == cf[k].FramePalette ? "" : "PALETTE ")}original [{of[k].Key}] C# [{cf[k].Key}]");
            }
        }
        for (var k = Math.Max(0, first - 3); first >= 0 && k < first + 8; k++)
        {
            output.WriteLine($"  op {k}: original [{(k < original.Count ? original[k].Key : "-")}]  C# [{(k < ours.Count ? ours[k].Key : "-")}]");
        }
        output.WriteLine($"{label}: frames original {of.Count}, C# {cf.Count}; equal {equal}, indices differ {indices}, palette differs {palette}");
        return (equal, of.Count, indices, palette, first, withoutPump);
    }

    [Fact]
    public void TheOpeningPlaysTheOriginalsOperationsAndFrames()
    {
        if (Play([], [1, 2, 3, 4, 5, 6, 7, 8]) is not var (_, ours) || ours is null)
        {
            return;
        }
        var original = Original(Packet("opening"), "palette_write", "bitmap", "page_flip");
        var result = Compare("opening", original, ours, "palette_write", "bitmap", "page_flip");
        // Ratchet, measured: all 345 visible pages are identical (every bitmap, dissolve, fade and flip) and the operation stream is identical without the colour-cycle pump's writes. The only
        // difference is the cycle's phase (steps mod 32) in the 24 palettes after scene 1's 139-tick wait at script position 70 (colours 16..47, reload 4): the original fires 301 pump steps in
        // it, the C# 253. CAUSE, proved from contracts/followups/cr20-opening-clock/timing.json: this is the capture machine, not the game's clock. (1) The original's music callbacks are right:
        // the trigger counter changes 104.17 ms apart (100 / 108.3 alternating, 12.5 units) up to counter 754 and 125.0 ms apart from there, exactly the C# timeline of cue 26 of CINE.GFF
        // (gaps 100 / 108.3 up to callback 622, 125 after: XmidiCallbacks.Read, tempo meta events ignored as the driver does). (2) The wait is 139 ticks in both, but it falls at a different
        // time of the music: the original reaches position 70 at 91.9..114.9 s of the cue (callbacks 884..1023, the 125 ms region; the wait of position 20 ended at counter ~197), the C# at 16.4..31.0 s
        // (callbacks 158..297, the 104 ms region), because the script's operations (bitmap decodes, dissolves, loads) take emulated time on the capture's DOSBox-X profile (cycles 500, a
        // 0.5 MIPS CPU: 103 s elapse between the waits of positions 20 and 70, the script's own waits there total 9.7 s) while the C# host charges them nothing. The pump itself is timed
        // on the same 70 Hz in both (1204 pumps in the 17198.66 ms of the original's wait). Modelling it would mean inventing the capture CPU's cost per operation, so the 24 stay.
        Assert.Equal((321, 345, 0, 24, 381, -1), result);
    }

    [Fact]
    public void TheArenaScenesPlayTheOriginalsOperationsAndFrames()
    {
        if (Play([1], [9, 10]) is not var (_, ours) || ours is null)
        {
            return;
        }
        var original = Original(Packet("arena"), "palette_write", "bitmap");
        Assert.Equal((111, 111, 0, 0, -1, -1), Compare("arena", original, ours, "palette_write", "bitmap"));
    }

    [Fact]
    public void TheControlledSceneSequencePlaysTheOriginalsOperationsAndFrames()
    {
        if (Play([1], [4]) is not var (_, ours) || ours is null)
        {
            return;
        }
        var original = Original(Packet("sequence"), "palette_write", "bitmap", "stream_frame", "wait_ticks", "palette_load");
        Assert.Equal((12, 12, 0, 0, -1, -1), Compare("sequence", original, ours, "palette_write", "bitmap", "stream_frame", "wait_ticks", "palette_load"));
    }
}
