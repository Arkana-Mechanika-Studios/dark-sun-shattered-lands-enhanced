using System.Text.Json;
using DarkSun.Core.Scripting;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>A case the C# has no counterpart for: it is reported as not replayable with the reason, never counted as a pass.</summary>
internal sealed class NotReplayable(string reason) : Exception(reason);

/// <summary>
/// Replays every complete case of a case file through a replay function and reports each as a pass (every modelled cell agrees and
/// every cell the C# does not model was left unchanged by the original), partial (the modelled cells agree but the original also
/// changed cells the C# has no counterpart for), a failure, or not replayable.
/// </summary>
internal static class CaseRunner
{
    internal sealed class Totals
    {
        public int Pass;
        public int Partial;
        public int Fail;
        public int Skipped;
    }

    public static void Run(ITestOutputHelper output, string function, string name, JsonElement fixture, List<string> failures, Totals total,
        Func<JsonElement, CreationCase.Outcome> replay)
    {
        var (pass, partial, fail, skipped) = (0, 0, 0, 0);
        foreach (var c in fixture.GetProperty("cases").EnumerateArray())
        {
            var id = $"{function} {name} case {c.GetProperty("id").GetString()}";
            if (!c.GetProperty("complete").GetBoolean())
            {
                skipped++;
                output.WriteLine($"{id}: not replayable, the capture is incomplete (status {c.GetProperty("status").GetString()})");
                continue;
            }
            try
            {
                var outcome = replay(c);
                if (outcome.Differences.Count > 0)
                {
                    fail++;
                    failures.Add($"{id}: {string.Join("; ", outcome.Differences.Take(8))}");
                }
                else if (outcome.Unmodelled.Count > 0)
                {
                    partial++;
                    output.WriteLine($"{id}: the modelled cells agree; the original also changed {outcome.Unmodelled.Count} cells the C# has no " +
                        $"counterpart for: {string.Join(", ", outcome.Unmodelled.Take(8))}");
                }
                else
                {
                    pass++;
                }
            }
            catch (NotReplayable e)
            {
                skipped++;
                output.WriteLine($"{id}: not replayable: {e.Message}");
            }
            catch (Exception e) when (e is ScriptUnsupportedException or ScriptFatalException)
            {
                fail++;
                failures.Add($"{id}: the C# stopped: {e.Message}");
            }
        }
        output.WriteLine($"{function} {name}: {pass} pass, {partial} partial (modelled cells agree), {fail} fail, {skipped} not replayable");
        (total.Pass, total.Partial, total.Fail, total.Skipped) = (total.Pass + pass, total.Partial + partial, total.Fail + fail, total.Skipped + skipped);
    }
}
