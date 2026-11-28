using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Host.Headless;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Persistence;
using Xunit;

namespace DarkSun.Host.Tests;

/// <summary>
/// The recording track's step-7 playthrough observation (oracle/contracts/playthrough/party-sequence.json, the maintainers' notes (not published)): its hash against
/// the index, its initial typed state, and the C# session the playthrough host opens on the same save and seeds. The one reader of the
/// observation for the playthrough tests (owned by the project lead).
/// </summary>
internal sealed class PlaythroughCase
{
    private PlaythroughCase(JsonObject root, string set, string requestFile, string? save = null)
    {
        Root = root;
        _set = set;
        _requestFile = requestFile;
        _save = save;
    }

    private readonly string? _save;

    /// <summary>The start save of this case (a recorded-session stage starts from the previous stage's save, found by its hash; the older recordings from the maintainers' saved game SAVE01.SAV (not published)).</summary>
    public string StartSave => _save ?? SavePath()!;

    public JsonObject Root { get; }

    /// <summary>The original's typed state right after the load (complete).</summary>
    public JsonObject Initial => Root["initial"]!.AsObject();

    /// <summary>The v2 start request (save, archives, random state, clock).</summary>
    public JsonObject Start => Root["script"]!["start"]!.AsObject();

    /// <summary>The folder of a recording set under oracle/contracts ("playthrough", "party_arena" or "overland_playthrough").</summary>
    public static string Folder(string set = "playthrough")
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return Path.Combine(dir.FullName, "oracle", "contracts", set);
            }
        }
        return "";
    }

    public static string Directory => Folder();

    /// <summary>The path of a replay request next to the observation.</summary>
    public string RequestPath => _set.Length == 0 ? _requestFile : Path.Combine(Folder(_set), _requestFile);

    /// <summary>
    /// A case with no recording (recorded-session route trials, the recorder (not published)): the start request a recorder would use (cr12_playthrough.make_start's form, with its
    /// numbered save and roster bound by hash), its save found by that hash; the recorded initial interfaces are empty.
    /// </summary>
    public static PlaythroughCase FromStart(string startPath)
    {
        var start = JsonNode.Parse(File.ReadAllText(startPath))!.AsObject();
        var save = TestInputs.FindByHash((string)start["save"]!["sha256"]!, "*.SAV") ?? throw new FileNotFoundException("the start's save is not at hand", startPath);
        var root = new JsonObject { ["script"] = new JsonObject { ["start"] = start }, ["initial"] = new JsonObject { ["interfaces"] = new JsonObject() } };
        return new PlaythroughCase(root, "", Path.GetFullPath(startPath), save);
    }

    private readonly string _set = "playthrough";
    private readonly string _requestFile = "";

    /// <summary>The observation's hash as its set's index binds it (null when the index does not list the file).</summary>
    private static string? IndexedHash(string set, string file, out string? requestFile)
    {
        requestFile = null;
        // a recording set the checkout does not have (the public repository keeps no recordings): nothing to bind
        if (!File.Exists(Path.Combine(Folder(set), "index.json")))
        {
            return null;
        }
        var index = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(set), "index.json")))!;
        switch ((string?)index["schema"])
        {
            case "dsun.lockstep-playthrough-index.v1":
                var entry = index["observations"]!.AsArray().FirstOrDefault(o => (string?)o!["path"] == file);
                requestFile = (string?)entry?["replay"]?["path"];
                if (entry?["replay"] is { } replay && File.Exists(Path.Combine(Folder(set), requestFile!))
                    && Hash(File.ReadAllBytes(Path.Combine(Folder(set), requestFile!))) != (string?)replay["sha256"])
                {
                    return null;
                }
                return (string?)entry?["sha256"];
            case "dsun.party-arena-case-index.v1":
                requestFile = file.Replace(".json", "-replay.json");
                return (string?)index["original_observation_sha256"];
            case "dsun.regional-playthrough-index.v1":
                requestFile = file.Replace(".json", "-replay.json");
                return (string?)index["observation"] == file ? (string?)index["sha256"] : null;
            case "dsun.cr12-stage-index.v1":
                requestFile = "replay.json";
                return (string?)index["observation_sha256"];
            default:
                return null;
        }
    }

    /// <summary>
    /// A recorded-session stage (oracle/contracts/playthrough/cr12-stageN, the maintainers' notes (not published)): the observation and replay of the stage, its start save found by the hash the
    /// start names (the previous stage's private SAVE01 from test saves foldercr12 or the recorder's runtime folders of the project); null with the reason when it cannot be replayed here.
    /// </summary>
    public static (PlaythroughCase? Case, string? Reason) LoadCr12(int stage) => LoadPacket("playthrough/cr12-stage" + stage);

    /// <summary>A packet of schema dsun.cr12-stage-index.v1 (a recorded-session stage, e.g. "playthrough/cr14-stage01-arena-return") at its folder under oracle/contracts.</summary>
    public static (PlaythroughCase? Case, string? Reason) LoadPacket(string set)
    {
        var stage = set;
        var path = Path.Combine(Folder(set), "observation.json");
        var expected = IndexedHash(set, "observation.json", out var requestFile);
        if (!File.Exists(path) || expected is null || Hash(File.ReadAllBytes(path)) != expected)
        {
            return (null, $"{stage}/observation.json is missing or differs from the index's hash");
        }
        if (GameDirectory.Locate() is not { } game || !File.Exists(Path.Combine(game, "SEGOBJEX.GFF")))
        {
            return (null, "the player's game folder is not at hand");
        }
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var start = root["script"]!["start"]!;
        var save = TestInputs.FindByHash((string)start["save"]!["sha256"]!, "*.SAV");
        if (save is null)
        {
            return (null, $"the stage's start save ({(string)start["save"]!["path"]!}) is not at hand");
        }
        if (Hash(File.ReadAllBytes(Path.Combine(game, "DSUN.EXE"))) != (string?)start["exe_sha256"])
        {
            return (null, "the player's DSUN.EXE is not the captured executable");
        }
        return (new PlaythroughCase(root, set, requestFile ?? "", save), null);
    }

    /// <summary>The observation and the save at hand; null with the reason when it cannot be replayed on this machine.</summary>
    public static (PlaythroughCase? Case, string? Reason) Load(string file = "party-sequence.json", string set = "playthrough")
    {
        var path = Path.Combine(Folder(set), file);
        var expected = IndexedHash(set, file, out var requestFile);
        if (!File.Exists(path) || expected is null || Hash(File.ReadAllBytes(path)) != expected)
        {
            return (null, $"{file} is missing or differs from the index's hash");
        }
        if (GameDirectory.Locate() is not { } game || !File.Exists(Path.Combine(game, "SEGOBJEX.GFF")))
        {
            return (null, "the player's game folder is not at hand");
        }
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        if (SavePath() is not { } save || Hash(File.ReadAllBytes(save)) != (string?)root["script"]!["start"]!["save"]!["sha256"])
        {
            return (null, "the maintainers' saved game SAVE01.SAV (not published) is not the observation's save");
        }
        if (Hash(File.ReadAllBytes(Path.Combine(game, "DSUN.EXE"))) != (string?)root["script"]!["start"]!["exe_sha256"])
        {
            return (null, "the player's DSUN.EXE is not the captured executable");
        }
        return (new PlaythroughCase(root, set, requestFile ?? ""), null);
    }

    /// <summary>The parsed replay request that belongs to the observation (its hashes are the observation's).</summary>
    public PlaythroughRequest Request()
    {
        var request = JsonNode.Parse(File.ReadAllText(RequestPath))!.AsObject();
        Assert.Equal((string?)Root["script_sha256"], (string?)request["script_sha256"]);
        return PlaythroughRequest.Parse(request);
    }

    /// <summary>The session the playthrough host opens: the save loaded once, the start's random state and clock set.</summary>
    /// <param name="saveFolder">the private folder of the numbered saves (a fresh one under the checkout's build/tmp, holding the start's save as SAVE01.SAV), or null</param>
    public PlaythroughSession Open(string? saveFolder = null)
    {
        var save = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(StartSave)));
        var clock = Start["clock"]!;
        return PlaythroughSession.Open(GameDirectory.Locate()!, save, 0, (uint)Start["random_state"]!,
            new ClockSeed((uint)clock["initial_tick"]!, (bool)clock["initial_tick_pending"]!, (bool)clock["initial_palette_due"]!), saveFolder);
    }

    /// <summary>A fresh private save folder under the checkout's build/tmp with the observation's start save as SAVE01.SAV (the folder of the game is never written).</summary>
    public static string PrivateSaveFolder(string name) => PrivateSaveFolder(name, SavePath()!);

    /// <summary>The same with an explicit start save.</summary>
    public static string PrivateSaveFolder(string name, string startSave)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "DarkSun.slnx")))
        {
            root = root.Parent;
        }
        var folder = Path.Combine(root!.FullName, "build", "tmp", name);
        if (System.IO.Directory.Exists(folder))
        {
            System.IO.Directory.Delete(folder, true);
        }
        System.IO.Directory.CreateDirectory(folder);
        File.Copy(startSave, Path.Combine(folder, "SAVE01.SAV"));
        return folder;
    }

    /// <summary>the maintainers' saved game SAVE01.SAV (not published) of the checkout, found from the test's folder upward.</summary>
    public static string? SavePath()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    /// <summary>
    /// The differences of two JSON values as <c>playthrough_replay.differences</c> reports them: a JSON type, a missing or unexpected field,
    /// a list length or a value, each with its path (<c>actors[3].flags</c>).
    /// </summary>
    public static List<string> Differences(JsonNode? expected, JsonNode? actual, string path = "")
    {
        var rows = new List<string>();
        Visit(expected, actual, path, rows);
        return rows;
    }

    private static void Visit(JsonNode? a, JsonNode? b, string at, List<string> rows)
    {
        switch (a)
        {
            case JsonObject ao when b is JsonObject bo:
                foreach (var key in ao.Select(p => p.Key).Union(bo.Select(p => p.Key)).Order(StringComparer.Ordinal))
                {
                    var target = at.Length == 0 ? key : at + "." + key;
                    if (!ao.ContainsKey(key))
                    {
                        rows.Add($"{target}: unexpected field");
                    }
                    else if (!bo.ContainsKey(key))
                    {
                        rows.Add($"{target}: missing field");
                    }
                    else
                    {
                        Visit(ao[key], bo[key], target, rows);
                    }
                }
                break;
            case JsonArray aa when b is JsonArray ba:
                if (aa.Count != ba.Count)
                {
                    rows.Add($"{at}: list length differs, original {aa.Count}, C# {ba.Count}");
                }
                for (var i = 0; i < Math.Min(aa.Count, ba.Count); i++)
                {
                    Visit(aa[i], ba[i], $"{at}[{i}]", rows);
                }
                break;
            case null when b is null:
                break;
            case JsonValue av when b is JsonValue bv && av.GetValueKind() == bv.GetValueKind():
                if (av.ToJsonString() != bv.ToJsonString())
                {
                    rows.Add($"{at}: original {av.ToJsonString()}, C# {bv.ToJsonString()}");
                }
                break;
            default:
                rows.Add($"{at}: JSON type differs, original {a?.ToJsonString() ?? "null"}, C# {b?.ToJsonString() ?? "null"}");
                break;
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
