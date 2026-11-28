using System.Buffers.Binary;
using System.Text.Json;
using DarkSun.Core.World;
using DarkSun.Host.Sdl;
using DarkSun.Presentation.Gui;
using DarkSun.Replay.Tests;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// Replays the recording track's world-click frames (the maintainers' notes (not published): the legacy recipes party-open-ground, party-gate-click and party-npc-click re-run to their last idle pump, the frame read back with its
/// palette) through the product code. The state of such a frame is not reached by running the recipe (the legacy run is a debugger-paced sequence of clicks, dialogue keys and idle pumps); it is what the same run's
/// world observation (contracts/world_frame/&lt;case&gt;.json) records at its last frame: the actor table, the visible list and the camera. That state is put into the arena's game (the save of the capture),
/// the world is drawn by the game's view and the interface by GuiInterface, and the page and palette are compared with the frame. The ratchets hold the measured counts.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class WorldClickFrameReplayTests(ITestOutputHelper output)
{
    internal const int OpenGroundRatchet = 0, OpenGroundPaletteRatchet = 0;
    internal const int GateClickRatchet = 0, GateClickPaletteRatchet = 0;
    internal const int NpcClickRatchet = 0, NpcClickPaletteRatchet = 0;

    internal sealed record Scene(byte[] Actors, List<Dictionary<string, long>> Visible, int VisibleCount, int CameraX, int CameraY, long Clock, IReadOnlyList<long> FrameClocks)
    {
        /// <summary>The colour-cycle pumps the original's main loop had run by the last frame: one per observed frame.</summary>
        // orig: the timer callback exe 0x25D18 sets DS:1194 when the clock & 7 == 0; _main (exe 0x1A935) runs sub_333FC once per iteration when it is set and clears it. The
        // runs' RAM at each frame (the cycle table 22F8:0006, the counter word at +4 of the rate-2 slots 0, 1, 3: 1, 2, 1, 2, ... from frame 0 on) shows one pump before the
        // first observed frame and one between two frames, whatever the debugger-paced clocks crossed
        public int CyclePumps => FrameClocks.Count;
    }

    // the scene file at its last frame (frame zero is the full state, the later frames deltas), as the pixel replays of the Replay tests read it
    internal static Scene ReadScene(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        var types = WorldFrameTypes.Load(Path.Combine(folder, "types.json"));
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var state = new WorldFrameState(types);
        var clocks = new List<long>();
        foreach (var frame in document.RootElement.GetProperty("frames").EnumerateArray())
        {
            state.Apply(frame.GetProperty("state"));
            clocks.Add(state.Scalars["clock"]);
        }
        using var typeDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "types.json")));
        var layout = typeDocument.RootElement.GetProperty("records").GetProperty("actor").EnumerateArray()
            .Select(f => (Offset: f.GetProperty("offset").GetInt32(), Name: f.GetProperty("name").GetString()!, Type: f.GetProperty("type").GetString()!)).ToList();
        var actors = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        foreach (var (index, row) in state.Rows["actors"])
        {
            var record = actors.AsSpan(index * ActorTable.RecordSize, ActorTable.RecordSize);
            foreach (var (offset, name, type) in layout.Where(f => row.ContainsKey(f.Name)))
            {
                var value = row[name][0];
                switch (type)
                {
                    case "i8" or "u8":
                        record[offset] = (byte)value;
                        break;
                    case "i16" or "u16":
                        BinaryPrimitives.WriteUInt16LittleEndian(record[offset..], (ushort)value);
                        break;
                    default:
                        BinaryPrimitives.WriteUInt32LittleEndian(record[offset..], (uint)value);
                        break;
                }
            }
        }
        var camera = state.Vectors["camera"];
        return new Scene(actors, state.Visible, (int)state.Scalars["visible_count"], (int)camera[0], (int)camera[1], state.Scalars["clock"], clocks);
    }

    /// <summary>The scene's last frame put into the game: the actor table, the visible list and the camera.</summary>
    internal static void ApplyScene(GameSession game, Scene scene)
    {
        var world = game.World;
        // the party's footprints on the map (flags 20 and 40, sub_2CA68 / sub_2CAE9) move with the scene's actors: the original's pointer over a member's tile is the blocked one
        var party = Enumerable.Range(0, 4).Where(handle => ActorFootprint.IsCombatant(world.Objects, handle)).ToList();
        foreach (var handle in party)
        {
            var (x, y) = world.Actors.CachedPosition(handle);
            world.Placer.ClearFootprint(handle, (x >> 4, y >> 4));
        }
        world.Actors.Load(scene.Actors);
        foreach (var handle in party)
        {
            var (x, y) = world.Actors.CachedPosition(handle);
            world.Placer.SetFootprint(handle, (x >> 4, y >> 4));
        }
        var visible = world.Resolver.Visible;
        for (var i = 0; i < Math.Min(scene.Visible.Count, VisibleObjects.Capacity); i++)
        {
            var row = scene.Visible[i];
            visible.Set(i, new VisibleRecord((ushort)row["x"], (ushort)row["y"], (sbyte)row["z"], (byte)row["flags"], (short)row["actor"]));
        }
        visible.Count = scene.VisibleCount;
        (world.Engine.View.X, world.Engine.View.Y) = ((short)scene.CameraX, (short)scene.CameraY);
    }

    /// <summary>The pumps after which a dialogue was dismissed: a key response of the recipe between the call sequences of two frames (after pump n, the frame n).</summary>
    internal static HashSet<int> DialogueReloads(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var frames = root.GetProperty("frames").EnumerateArray().Select(f => f.GetProperty("call_sequence").GetInt32()).ToList();
        var reloads = new HashSet<int>();
        if (root.GetProperty("input").TryGetProperty("dialogue_responses", out var responses))
        {
            foreach (var response in responses.EnumerateArray().Where(r => r.TryGetProperty("key", out _)))
            {
                var at = response.GetProperty("call_sequence").GetInt32();
                var frame = frames.FindLastIndex(f => f < at);
                if (frame >= 0 && frame + 1 < frames.Count)
                {
                    reloads.Add(frame);
                }
            }
        }
        return reloads;
    }

    private void Replay(string id, (short X, short Y) click, int ratchet, int paletteRatchet, string index = "world-click", string? sceneFile = null, string save = "SAVE01.SAV", short partyMode = 0)
    {
        var original = FrameReplayKit.Load(index, id, out var reason);
        if (original is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        var rewrite = OriginalFrame.RewriteFolder()!;
        var scene = ReadScene(Path.Combine(rewrite, "oracle", "contracts", "world_frame", (sceneFile ?? id) + ".json"));
        if (FrameReplayKit.Open(output, save) is not var (game, gui, ui, _))
        {
            return;
        }
        try
        {
            using (gui)
            {
                var world = game.World;
                ApplyScene(game, scene);
                output.WriteLine($"{id}: camera ({scene.CameraX}, {scene.CameraY}), {scene.VisibleCount} visible records, clock {scene.Clock}");
                var page = gui.Stack.Screen;
                gui.Stack.Cursor.Erase();
                Array.Clear(page.Pixels);
                Array.Clear(page.Covered);
                game.View.Draw(page, world, scene.CameraX, scene.CameraY);
                gui.UsePalette(game.View.Palette);
                game.CycleDisplay = gui.StepCycles;
                game.Update.PaletteDue = false;
                // orig: the party-mode word DS:09039C, which the game loads with the save (block 43; the interface work's loader); the plate of sub_2962B shows for a mode other than 0 and 1
                ui.PartyMode = partyMode;
                ui.Draw(gui.Stack);
                var reloads = DialogueReloads(Path.Combine(rewrite, "oracle", "contracts", "world_frame", (sceneFile ?? id) + ".json"));
                // the colour cycles have run as many pumps as the original's main loop ran by the last frame (Scene.CyclePumps)
                for (var n = 0; n < scene.CyclePumps; n++)
                {
                    gui.StepCycles(game.Cycles);
                    if (reloads.Contains(n))
                    {
                        // a dialogue dismissed between this frame and the next (the recipe's key responses): the product's scene resume (sub_27CC9, mode 2) reloads the whole palette
                        // through sub_31ADB (vga_write_palette_range first 0, count 256), so slot 2 (rate 1) shows one step less per dialogue than its pumps, the rate-2 slots all of theirs
                        world.PaletteReload = () => gui.ReloadPalette(game.View.Palette);
                        world.SceneMode = 1;
                        world.SuspendScene();
                        world.ResumeScene();
                    }
                }
                output.WriteLine($"{id}: {scene.CyclePumps} colour-cycle pumps (frame clocks {string.Join(", ", scene.FrameClocks)})");
                // orig: the pointer's top-left corner in the frame (found in it; the recipe's click point is the pointer's hotspot one pixel right of it for the gate and the NPC)
                var cursor = gui.Stack.Cursor;
                (cursor.X, cursor.Y, cursor.MouseX, cursor.MouseY) = (click.X, click.Y, click.X, click.Y);
                // the picture over the world is the game's own choice for the mode and the cell (WorldWindow.Hover: RegionClicks.PointerAt, then sub_6C103)
                var resource = game.Clicks.PointerAt(click.X, click.Y);
                var chosen = resource;
                output.WriteLine($"pointer picture {resource:X} at ({click.X}, {click.Y}); the game's own choice {chosen:X}");
                // (drawn first so that the choice's erase puts back what is under the pointer now, not what was under it before the page was redrawn)
                cursor.Draw();
                if (resource >= 0)
                {
                    gui.Stack.CursorImages.Select(resource, 1);
                }
                var (pixels, palette) = FrameReplayKit.Measure(output, index == "world-click" ? id : "region02-" + id, original, gui);
                FrameReplayKit.Ratchet(id, pixels, ratchet, palette, paletteRatchet);
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void TheOpenGroundFrameIsMeasuredAgainstTheOriginalFrame() =>
        Replay("party-open-ground", (144, 120), OpenGroundRatchet, OpenGroundPaletteRatchet);

    [Fact]
    public void TheGateClickFrameIsMeasuredAgainstTheOriginalFrame() => Replay("party-gate-click", (142, 95), GateClickRatchet, GateClickPaletteRatchet);

    [Fact]
    public void TheNpcClickFrameIsMeasuredAgainstTheOriginalFrame() => Replay("party-npc-click", (160, 91), NpcClickRatchet, NpcClickPaletteRatchet);

    internal const int Region02Ratchet = 0, Region02PaletteRatchet = 0;

    [Fact]
    public void TheRegion02WorldAfterLoadIsMeasuredAgainstTheOriginalFrame() =>
        Replay("world-after-load", (252, 46), Region02Ratchet, Region02PaletteRatchet, "legacy-region02-world", "region02-after-load", "region02-contract.SAV", 2);
}
