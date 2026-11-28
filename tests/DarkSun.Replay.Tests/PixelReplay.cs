using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The shared half of the pixel replays (contracts world_draw/*, world_frame/1e8e4 and 1ca61, text-window-pixels.json): the player's game
/// folder and the saves the captures were taken from, the contract bindings, and a frame as the replay measures it. The original's frames
/// themselves are not kept anywhere (they were build/runtime output, pruned after a week; the contracts keep only their hashes and, for
/// the text window, counts), so a replay can say whether the C# frame is the original's (RGB hash) and describe the C# frame, but it
/// cannot recount the differing pixels.
/// </summary>
internal sealed class PixelReplayEnvironment
{
    private PixelReplayEnvironment(string game)
    {
        Game = game;
    }

    /// <summary>The player's game folder.</summary>
    public string Game { get; }

    public static string Contracts => Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts");

    /// <summary>The environment, or null when the game or the capture saves (test saves folder, found upward from the binaries) are not at hand.</summary>
    public static PixelReplayEnvironment? Locate()
    {
        var game = GameDirectory.Locate();
        if (game is null)
        {
            return null;
        }
        return TestInputs.SaveFolders().Any(Directory.Exists) ? new PixelReplayEnvironment(game) : null;
    }

    public GffArchive Open(string name) => GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(Game, name)));

    /// <summary>The save whose bytes hash to <paramref name="sha256"/> (the captures name their save by hash), or null.</summary>
    public string? SaveWith(string sha256) =>
        TestInputs.AllSaves().FirstOrDefault(path => CaseFiles.Hash(path) == sha256);

    /// <summary>Why the player's files are not the ones a capture was taken with (null when they are).</summary>
    public string? Binding(string? exe, string? gpldata, string? resource)
    {
        if (exe is not null && File.Exists(Path.Combine(Game, "DSUN.EXE")) && CaseFiles.Hash(Path.Combine(Game, "DSUN.EXE")) != exe)
        {
            return "DSUN.EXE is not the captured executable";
        }
        if (gpldata is not null && CaseFiles.Hash(Path.Combine(Game, "GPLDATA.GFF")) != gpldata)
        {
            return "GPLDATA.GFF is not the captured archive";
        }
        if (resource is not null && CaseFiles.Hash(Path.Combine(Game, "RESOURCE.GFF")) != resource)
        {
            return "RESOURCE.GFF is not the captured archive";
        }
        return null;
    }
}

/// <summary>A 320 x 200 frame in the VGA palette, as the replay measures it: what the C# drew, as RGB the way the original's screenshots are.</summary>
internal sealed class ReplayFrame
{
    public const int Width = 320;
    public const int Height = 200;

    private ReplayFrame(byte[] indices, bool[] covered, byte[] rgb)
    {
        Indices = indices;
        Covered = covered;
        Rgb = rgb;
    }

    /// <summary>The palette indices as drawn (0 where nothing was).</summary>
    public byte[] Indices { get; }

    /// <summary>Which pixels the C# drew at all (the rest is black here; the original's screen is never blank there).</summary>
    public bool[] Covered { get; }

    /// <summary>R, G, B per pixel, the DAC expanded as DOSBox and the port show it (<see cref="IndexedCanvas.Expand"/>), uncovered pixels black.</summary>
    public byte[] Rgb { get; }

    public int CoveredCount => Covered.Count(c => c);

    /// <summary>The hash the capture contracts call rgb_sha256: SHA-256 of the 192,000 RGB bytes.</summary>
    public string RgbSha256 => Convert.ToHexStringLower(SHA256.HashData(Rgb));

    public static ReplayFrame From(IndexedCanvas canvas, Palette palette)
    {
        var rgb = new byte[Width * Height * 3];
        for (var i = 0; i < Width * Height; i++)
        {
            if (canvas.Covered[i])
            {
                var c = palette[canvas.Pixels[i]];
                rgb[i * 3] = IndexedCanvas.Expand(c.Red);
                rgb[i * 3 + 1] = IndexedCanvas.Expand(c.Green);
                rgb[i * 3 + 2] = IndexedCanvas.Expand(c.Blue);
            }
        }
        return new ReplayFrame((byte[])canvas.Pixels.Clone(), (bool[])canvas.Covered.Clone(), rgb);
    }

    /// <summary>The smallest rectangle holding every covered pixel (left, top, right, bottom inclusive), or null for an empty frame.</summary>
    public (int Left, int Top, int Right, int Bottom)? Bounds()
    {
        int left = Width, top = Height, right = -1, bottom = -1;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                if (Covered[y * Width + x])
                {
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
                }
            }
        }
        return right < 0 ? null : (left, top, right, bottom);
    }

    /// <summary>SHA-256 of the palette indices of a rectangle (rows are clipped to the frame).</summary>
    public string RegionSha256(int left, int top, int width, int height)
    {
        var bytes = new List<byte>();
        for (var y = top; y < Math.Min(top + height, Height); y++)
        {
            for (var x = left; x < Math.Min(left + width, Width); x++)
            {
                bytes.Add(Covered[y * Width + x] ? Indices[y * Width + x] : (byte)0xFF);
            }
        }
        return Convert.ToHexStringLower(SHA256.HashData(bytes.ToArray()));
    }

    /// <summary>Writes the frame as a PNG when DSUN_PIXELREPLAY_OUT names a folder (a developer's look at what the replay drew).</summary>
    public void Save(string name)
    {
        if (Environment.GetEnvironmentVariable("DSUN_PIXELREPLAY_OUT") is not { Length: > 0 } folder)
        {
            return;
        }
        Directory.CreateDirectory(folder);
        var argb = new uint[Width * Height];
        for (var i = 0; i < argb.Length; i++)
        {
            argb[i] = 0xFF00_0000u | (uint)Rgb[i * 3] << 16 | (uint)Rgb[i * 3 + 1] << 8 | Rgb[i * 3 + 2];
        }
        PngWriter.WriteArgb(Path.Combine(folder, name + ".png"), Width, Height, argb);
    }
}

/// <summary>
/// The world as an original scene file describes it at its last frame (world_frame/party-*.json, region02-after-load.json: frame zero the
/// full projection, the later frames deltas; the pixels of contracts/world_draw were taken one VGA frame after that last idle-pump
/// observation of the same run), drawn by the C# <see cref="WorldRenderer"/> over the capture's save.
/// </summary>
internal static class WorldSceneReplay
{
    /// <summary>The scene's final actor table, visible list and camera, ready to draw.</summary>
    public sealed record Scene(byte[] Actors, List<Dictionary<string, long>> Visible, int VisibleCount, int CameraX, int CameraY, int Frames, long Clock);

    public static Scene ReadScene(string path)
    {
        var types = WorldFrameTypes.Load(Path.Combine(Path.GetDirectoryName(path)!, "types.json"));
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var state = new WorldFrameState(types);
        var frames = 0;
        foreach (var frame in document.RootElement.GetProperty("frames").EnumerateArray())
        {
            state.Apply(frame.GetProperty("state"));
            frames++;
        }
        using var typeDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "types.json")));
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
        return new Scene(actors, state.Visible, (int)state.Scalars["visible_count"], (int)camera[0], (int)camera[1], frames, state.Scalars["clock"]);
    }

    /// <summary>Draws the scene over the save's region, the way the host's world view does (WorldRenderer.Draw at the camera into 320 x 200).</summary>
    public static ReplayFrame Render(PixelReplayEnvironment environment, string savePath, Scene scene)
    {
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath))).Banks[0];
        var region = environment.Open($"RGN{SavedWorld.RegionNumber(bank):X2}.GFF");
        var shared = environment.Open("GPLDATA.GFF");
        var world = SavedWorld.Read(bank, shared, region, new WorldRegisters(), new LoggedScriptWorld(_ => { }));
        world.Actors.Load(scene.Actors);
        var visible = world.Resolver.Visible;
        for (var i = 0; i < Math.Min(scene.Visible.Count, VisibleObjects.Capacity); i++)
        {
            var row = scene.Visible[i];
            visible.Set(i, new VisibleRecord((ushort)row["x"], (ushort)row["y"], (sbyte)row["z"], (byte)row["flags"], (short)row["actor"]));
        }
        visible.Count = scene.VisibleCount;
        var renderer = new WorldRenderer(region, shared, environment.Open("SEGOBJEX.GFF"), environment.Open("RESOURCE.GFF"));
        var canvas = new IndexedCanvas(ReplayFrame.Width, ReplayFrame.Height);
        renderer.Draw(canvas, world, scene.CameraX, scene.CameraY);
        return ReplayFrame.From(canvas, renderer.Palette);
    }
}
