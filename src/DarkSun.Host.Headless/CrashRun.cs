using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Scripting;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Persistence;

namespace DarkSun.Host.Headless;

/// <summary>
/// The crash run: every script entry the census names, and every entry of the scripts that hold a Fight instruction (opcode 0x35) with
/// the fight driven to its end, run headless on the playthrough's world from a plausible state, with an instruction cap, a frame cap and a wall-clock cap.
/// <c>dsun-headless crashrun --kind scripts|fights --census CENSUS.json --save NAME=PATH... --out RESULTS.jsonl [--from N] [--only CHUNK,...] [--list]</c>
/// appends one JSON line per run (id, outcome, reason, steps, frames); a run past the wall-clock cap writes a hang line and exits 3, and the driver
/// (a tool of the maintainers (not published)) resumes after it. Nothing here reads expected values; the lines are the C# alone.
/// </summary>
internal static class CrashRun
{
    private const int Answers = 64;
    private const int ScriptFrames = 2;
    private const int FightFrames = 150;
    private const uint FrameTicks = 32;
    private const int HangSeconds = 120;
    private const int HangExitCode = 3; // the exit code that tells the driver (a tool of the maintainers (not published)) the run hung and it should resume after it
    private const int EndTurnChoice = 3;

    public static int Run(string[] args)
    {
        string? Option(string name) => Array.IndexOf(args, name) is var at and >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        var kind = Option("--kind") ?? "scripts";
        var censusPath = Option("--census") ?? throw new ArgumentException("--census is needed");
        var outPath = Option("--out") ?? throw new ArgumentException("--out is needed");
        var from = int.Parse(Option("--from") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        var only = Option("--only")?.Split(',').Select(int.Parse).ToHashSet();
        var saves = new List<(string Name, string Path)>();
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--save" && args[i + 1].Split('=', 2) is [var name, var path])
            {
                saves.Add((name, path));
            }
        }
        var game = GameDirectory.Locate() ?? throw new InvalidOperationException("Game folder not found (DSUN_GAME or dsun.local.json).");
        var census = JsonNode.Parse(File.ReadAllBytes(censusPath))!["entries"]!.AsArray()
            .Select(e => (Chunk: (int)e!["chunk"]!, Entry: (int)e["entry"]!, Mas: (int)e["type"]! != 1)).ToList();
        var gpl = GameFiles.Open(game, "GPLDATA.GFF");
        if (Option("--dump") is { } dump && dump.Split(',') is [var dc, var dof, var dl])
        {
            var code = gpl.Read(gpl.Chunks(ScriptLibrary.GplType).First(c => c.Id == int.Parse(dc)));
            Console.WriteLine(Convert.ToHexString(code.Slice(int.Parse(dof), int.Parse(dl))));
            return 0;
        }
        var fightChunks = kind == "fights" ? FightHolders(gpl) : [];
        var entries = census.Where(e => (only is null || only.Contains(e.Chunk)) && (kind != "fights" || (!e.Mas && fightChunks.Contains(e.Chunk)))).ToList();
        if (args.Contains("--list"))
        {
            Console.WriteLine($"{entries.Count} entries on {saves.Count} saves; fight chunks {string.Join(",", fightChunks.Order())}");
            return 0;
        }
        var banks = saves.Select(s => (s.Name, Save: SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(s.Path))))).ToList();
        var index = 0;
        foreach (var (name, save) in banks)
        {
            foreach (var (chunk, entry, mas) in entries)
            {
                var id = $"{name}:{(mas ? "mas" : "gpl")}:{chunk}:{entry}";
                if (index++ < from)
                {
                    continue;
                }
                var line = RunOne(game, save, id, chunk, entry, mas, kind == "fights", outPath, index - 1, 1);
                // a menu that loops until another item is chosen asks for more answers than the first-item run gives: the same entry again with later items, then the cycle
                foreach (var menu in new[] { 2, 3, 4, 0, -3, -2 })
                {
                    if (!((string?)line["outcome"] == EventOutcomes.Wire(EventStatus.InputExhausted) || ((string?)line["reason"] ?? "").StartsWith("invalid input", StringComparison.Ordinal)) || kind == "fights"
                        || ((string?)line["reason"] ?? "").Contains("string", StringComparison.Ordinal))
                    {
                        break;
                    }
                    line = RunOne(game, save, id, chunk, entry, mas, false, outPath, index - 1, menu);
                }
                File.AppendAllText(outPath, line.ToJsonString() + "\n");
            }
        }
        return 0;
    }

    /// <summary>The GPL chunks that hold a Fight instruction at the top level of their code.</summary>
    private static HashSet<int> FightHolders(GffArchive gpl)
    {
        var decoder = new ScriptDecoder(new ScriptLibrary(gpl).FieldTypes());
        var holders = new HashSet<int>();
        foreach (var chunk in gpl.Chunks(ScriptLibrary.GplType))
        {
            if (decoder.Decode(new ScriptCode(gpl.Read(chunk))).Any(i => i.Opcode == 0x35))
            {
                holders.Add(chunk.Id);
            }
        }
        return holders;
    }

    private static JsonNode Answer(object value) => new JsonObject { ["value"] = JsonSerializer.SerializeToNode(value), ["before_answer"] = new JsonArray() };

    /// <param name="menu">the menu answer every time; 0 for the cycle 1, 2, 3, 4, 5, 1..., -3 for 1, 2, 3, 1... (a menu that returns to itself until a later item is chosen)</param>
    internal static EventInputs Inputs(int menu)
    {
        JsonArray Many(object value) => new([.. Enumerable.Range(0, Answers).Select(_ => Answer(value))]);
        JsonArray Cycle(int length) => new([.. Enumerable.Range(0, Answers).Select(n => Answer(n % length + 1))]);
        var node = new JsonObject { ["menu"] = menu == 0 ? Cycle(5) : menu < 0 ? Cycle(-menu) : Many(menu), ["yes_no"] = Many(0), ["strings"] = Many("oracle"), ["acknowledgements"] = Many(1) };
        return EventRequest.ParseScheduledInputs(node, "crash");
    }

    /// <summary>One run: the entry on a fresh session of the save (the row <see cref="Run"/> writes for it).</summary>
    internal static JsonObject RunOne(string game, SaveGame save, string id, int chunk, int entry, bool mas, bool fight, string outPath, int index, int menuAnswer)
    {
        var started = Stopwatch.StartNew();
        // a run that does not return in time is written as a hang and the process leaves; the driver resumes after it
        using var watchdog = new Timer(_ =>
        {
            File.AppendAllText(outPath, new JsonObject { ["i"] = index, ["id"] = id, ["outcome"] = "hang", ["reason"] = $"no result after {HangSeconds} s" }.ToJsonString() + "\n");
            Environment.Exit(HangExitCode);
        }, null, TimeSpan.FromSeconds(HangSeconds), Timeout.InfiniteTimeSpan);
        var result = new JsonObject { ["i"] = index, ["id"] = id };
        if (menuAnswer != 1)
        {
            result["menu_answers"] = menuAnswer == 0 ? "cycle" : menuAnswer < 0 ? $"cycle {-menuAnswer}" : menuAnswer.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        try
        {
            var session = PlaythroughSession.Open(game, save, 0, 12345, new ClockSeed(0, false, false));
            int[]? tile = null;
            if (fight)
            {
                // orig: BindEventTile exe 0x1F6F6 with actor selector 0 (the party's first member), as the recorded fight entries bind it
                session.Game.World.BindEventTile(0);
                var r = session.Game.World.Registers;
                tile = [r.EventX, r.EventY];
            }
            var type = mas ? LockstepEventType.Mas : LockstepEventType.Gpl;
            // the script's menus take the first item; the party's command menu of a fight takes END TURN (the frames' menu answer)
            var first = new PlaythroughEvent("entry", type, chunk, entry, Inputs(menuAnswer), 0, null, [], null, fight ? 0 : null, tile);
            var inputs = Inputs(fight ? EndTurnChoice : menuAnswer);
            var outcome = Execute(session, [first]);
            result["steps"] = SessionMachine(session).Executed;
            var fought = session.Services.Contains("fight") || outcome.Services.Contains("fight");
            result["fight"] = fought;
            var rounds = 0;
            if (outcome.Status == EventOutcomes.Wire(EventStatus.Ran))
            {
                var more = fought ? FightFrames : ScriptFrames;
                var batch = Enumerable.Range(0, more).Select(n => new PlaythroughEvent($"f{n}", LockstepEventType.Frame, 0, 0, inputs, FrameTicks, null, [])).ToList();
                rounds = more;
                outcome = Execute(session, batch);
            }
            result["frames"] = rounds;
            result["outcome"] = outcome.Status;
            if (outcome.Reason is not null)
            {
                result["reason"] = outcome.Reason;
                result["last_opcode"] = outcome.LastOpcode;
            }
            if (fought)
            {
                result["combat_mode_after"] = session.Game.World.Registers.Mode;
            }
        }
        catch (Exception x)
        {
            result["outcome"] = "runner exception";
            result["reason"] = $"{x.GetType().Name}: {x.Message}";
        }
        result["ms"] = started.ElapsedMilliseconds;
        return result;
    }

    private static ScriptMachine SessionMachine(PlaythroughSession session) => session.Game.Machine;

    private static (string Status, string? Reason, string? LastOpcode, List<string> Services) Execute(PlaythroughSession session, IReadOnlyList<PlaythroughEvent> events)
    {
        var request = new PlaythroughRequest(null!, "", "", events);
        var response = PlaythroughLockstep.Execute(request, "", session);
        var services = new List<string>();
        foreach (var node in response["events"]!.AsArray())
        {
            var row = node!.AsObject();
            services.AddRange(row["services"]!.AsArray().Select(s => (string)s!));
            if ((string?)row["status"] != EventOutcomes.Wire(EventStatus.Ran))
            {
                return ((string)row["status"]!, (string?)row["reason"], (string?)row["last_opcode"], services);
            }
        }
        return (EventOutcomes.Wire(EventStatus.Ran), null, null, services);
    }
}
