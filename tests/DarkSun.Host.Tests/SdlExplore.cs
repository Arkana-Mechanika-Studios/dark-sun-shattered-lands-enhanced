using System.Text.Json.Nodes;
using DarkSun.Host.Headless.Playthrough;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

public sealed partial class SdlPlaythroughTests
{
    /// <summary>
    /// Recorded-session route finding (the recorder (not published)): runs a candidate request on the wired SDL game from a published stage's start, with the same rig,
    /// roster file and interface services as the stage's replay (<see cref="PlayCase"/>), and writes the response. Nothing is compared: the request's events are
    /// player inputs the original has not played yet. Called by the generated console harness through <see cref="SdlExplore"/>, never by a test.
    /// </summary>
    /// <param name="set">the published stage whose start the request keeps (e.g. "playthrough/cr14-stage02-arena-bout2")</param>
    /// <param name="requestPath">the candidate request (the stage's replay.json with its events replaced or extended)</param>
    /// <param name="responsePath">where the SDL game's response is written</param>
    /// <param name="savesOut">a folder under build/tmp that receives the numbered saves and roster the C# game wrote (null: discarded)</param>
    /// <param name="inbox">serve mode (null: off): after the request's own events, events are read one JSON plan step per line from this file as lines are appended
    /// (a line "END" stops); each event's result (its state as a delta) is appended as one line to <paramref name="responsePath"/>, and the complete projection after it
    /// is written to <paramref name="responsePath"/> + ".state.json", so a route trial can be played one event at a time across separate commands</param>
    internal void Explore(string set, string requestPath, string responsePath, string? savesOut = null, string? inbox = null)
    {
        // a published stage's folder, or (a path ending in .json) a start request of a stage not recorded yet
        var (c, reason) = set.EndsWith(".json", StringComparison.Ordinal) ? (PlaythroughCase.FromStart(set), null) : PlaythroughCase.LoadPacket(set);
        if (c is null)
        {
            throw new InvalidOperationException("NOT REPLAYABLE: " + reason);
        }
        if (!SDL_Init(InitVideo))
        {
            throw new InvalidOperationException("SDL video could not start");
        }
        var previous = Environment.GetEnvironmentVariable("DSUN_SAVES");
        var saves = PlaythroughCase.PrivateSaveFolder("sdl-explore-" + Path.GetFileNameWithoutExtension(set).Replace('/', '-') + "-" + Environment.ProcessId + "-saves", c.StartSave);
        try
        {
            if (c.Start["mutable_start_files"]?["CHARSAVE.GFF"]?["sha256"] is { } rosterHash)
            {
                var roster = TestInputs.FindByHash((string)rosterHash!, "CHARSAVE.GFF") ?? throw new InvalidOperationException("the stage's roster file is not at hand");
                File.Copy(roster, Path.Combine(saves, "CHARSAVE.GFF"), true);
            }
            Environment.SetEnvironmentVariable("DSUN_SAVES", saves);
            var root = JsonNode.Parse(File.ReadAllText(requestPath))!.AsObject();
            var request = PlaythroughRequest.Parse(root);
            using var rig = SdlPlaythroughRig.Open(c, saves);
            rig.Cr12 = new SdlCr12Services(rig);
            rig.Cr12.Seed(rig.Play, c.Initial["interfaces"]!.AsObject());
            rig.Cr12.TakeModalAnswers();
            if (inbox is null)
            {
                File.WriteAllText(responsePath, rig.Run(request).ToJsonString());
            }
            else
            {
                File.WriteAllText(responsePath, "");
                var served = request with { Events = new InboxEvents(request.Events, root, inbox) };
                rig.Run(served, report: (result, state) =>
                {
                    File.WriteAllText(responsePath + ".state.json", state.ToJsonString());
                    File.AppendAllText(responsePath, result.ToJsonString() + "\n");
                });
            }
            if (savesOut is not null)
            {
                Directory.CreateDirectory(savesOut);
                foreach (var file in Directory.GetFiles(saves))
                {
                    File.Copy(file, Path.Combine(savesOut, Path.GetFileName(file)), true);
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("DSUN_SAVES", previous);
            SDL_Quit();
            if (Directory.Exists(saves))
            {
                Directory.Delete(saves, true);
            }
        }
    }
}

/// <summary>The request's own events, then the plan steps appended to an inbox file, one JSON object per line, parsed as the request's events are; "END" ends.</summary>
internal sealed class InboxEvents(IReadOnlyList<PlaythroughEvent> prefix, JsonObject request, string inbox) : IReadOnlyList<PlaythroughEvent>
{
    public int Count => throw new NotSupportedException("served events are read as they come");

    public PlaythroughEvent this[int index] => throw new NotSupportedException("served events are read as they come");

    public IEnumerator<PlaythroughEvent> GetEnumerator()
    {
        foreach (var e in prefix)
        {
            yield return e;
        }
        long offset = 0;
        var pending = "";
        while (true)
        {
            using (var stream = new FileStream(inbox, FileMode.OpenOrCreate, FileAccess.Read, FileShare.ReadWrite))
            {
                stream.Seek(offset, SeekOrigin.Begin);
                using var reader = new StreamReader(stream);
                pending += reader.ReadToEnd();
                offset = stream.Length;
            }
            while (pending.IndexOf('\n') is var end and >= 0)
            {
                var line = pending[..end].Trim();
                pending = pending[(end + 1)..];
                if (line.Length == 0)
                {
                    continue;
                }
                if (line == "END")
                {
                    yield break;
                }
                var one = (JsonObject)request.DeepClone();
                one["events"] = new JsonArray(new JsonObject { ["event"] = JsonNode.Parse(line), ["waits"] = new JsonArray() });
                yield return PlaythroughRequest.Parse(one).Events[0];
            }
            Thread.Sleep(50);
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>The public entry of <see cref="SdlPlaythroughTests.Explore"/> for the generated console harness of the recorder (not published).</summary>
public static class SdlExplore
{
    public static void Run(string set, string requestPath, string responsePath, string? savesOut = null, string? inbox = null) =>
        new SdlPlaythroughTests(new Console()).Explore(set, requestPath, responsePath, savesOut, inbox);

    /// <summary>
    /// Character creation trial (the playthrough's party): a cold boot of the wired game to the title with the given manual random state, then the plan's
    /// frontend services (title_message, statistics_close, creation_open, creation_message, statistics_message) in order. After each step one JSON line goes to
    /// <paramref name="outPath"/>: the creation record's race and classes, the six scores, the hit points and their range, the score range of the last step,
    /// and the class buttons' states. Nothing is compared.
    /// </summary>
    public static void Creation(string stepsPath, string outPath, uint random)
    {
        var saves = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outPath))!, "creation-saves-" + Environment.ProcessId);
        if (!SDL_Init(InitVideo))
        {
            throw new InvalidOperationException("SDL video could not start");
        }
        try
        {
            using var rig = SdlColdStartRig.Open(saves);
            rig.ManualRandom = random;
            rig.Run(new JsonObject { ["type"] = "new_game_boundary", ["boundary"] = "title-ready" });
            var lines = new List<string>();
            foreach (var step in JsonNode.Parse(File.ReadAllText(stepsPath))!.AsArray())
            {
                var e = step!.AsObject();
                string status = "ran";
                try
                {
                    rig.Run(new JsonObject { ["type"] = "service", ["service"] = (string)e["service"]!, ["arguments"] = e["arguments"]!.DeepClone() });
                }
                catch (Exception error)
                {
                    status = "error: " + error.Message;
                }
                var c = rig.Screens.Creation?.Creation;
                var row = new JsonObject { ["id"] = (string?)e["id"], ["status"] = status };
                if (c is not null)
                {
                    row["race"] = c.Scratch[DarkSun.Core.World.Combat.CombatRecords.Race];
                    row["classes"] = new JsonArray(c.Scratch[33], c.Scratch[34], c.Scratch[35]);
                    row["scores"] = new JsonArray([.. Enumerable.Range(0, 6).Select(i => (JsonNode)(int)(sbyte)c.ScratchCombat[DarkSun.Core.World.Combat.CombatRecords.Abilities + i])]);
                    row["hp"] = BitConverter.ToInt16(c.Scratch, 8);
                    row["hp_range"] = new JsonArray((int)c.HitPointsLow, (int)c.HitPointsHigh);
                    row["score_range"] = new JsonArray((int)c.ScoreMinimum, (int)c.ScoreMaximum);
                    row["class_buttons"] = new JsonArray([.. Enumerable.Range(0x7D2, 8).Select(b => (JsonNode)c.ControlStateOf(b))]);
                }
                row["random"] = rig.Session.World.Random.State;
                row["region"] = rig.Session.World.Region;
                lines.Add(row.ToJsonString());
                if (status != "ran")
                {
                    break;
                }
            }
            File.WriteAllLines(outPath, lines);
        }
        finally
        {
            SDL_Quit();
            if (Directory.Exists(saves))
            {
                Directory.Delete(saves, true);
            }
        }
    }

    private sealed class Console : Xunit.Abstractions.ITestOutputHelper
    {
        public void WriteLine(string message) => System.Console.WriteLine(message);

        public void WriteLine(string format, params object[] args) => System.Console.WriteLine(format, args);
    }
}
