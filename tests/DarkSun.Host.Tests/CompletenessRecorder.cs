using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DarkSun.Core;

namespace DarkSun.Host.Tests;

/// <summary>
/// The test-side observer of a tool of the maintainers (not published) When the environment variable DSUN_COMPLETENESS_OUT names a folder, every test process of this
/// assembly sets <see cref="Exercise.Observer"/> and, as it exits, writes what it saw to that folder (one file per process, named after DSUN_COMPLETENESS_NAME):
/// distinct (kind, what) pairs: gff chunk reads, scripts started, fight opcodes, sound and music ids. Without the variable nothing is observed.
/// </summary>
internal static class CompletenessRecorder
{
    [ModuleInitializer]
    internal static void Start()
    {
        if (Environment.GetEnvironmentVariable("DSUN_COMPLETENESS_OUT") is not { Length: > 0 } folder)
        {
            return;
        }
        var seen = new ConcurrentDictionary<(string Kind, string What), byte>();
        Exercise.Observer = (kind, what) => seen.TryAdd((kind, what), 0);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            Exercise.Observer = null;
            var name = Environment.GetEnvironmentVariable("DSUN_COMPLETENESS_NAME") ?? "run";
            var grouped = seen.Keys.GroupBy(k => k.Kind).ToDictionary(g => g.Key, g => g.Select(k => k.What).Order(StringComparer.Ordinal).ToArray());
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, $"seen-{name}-{Environment.ProcessId}.json"), JsonSerializer.Serialize(grouped));
        };
    }
}
