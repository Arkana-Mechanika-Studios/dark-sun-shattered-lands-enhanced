using System.Text.Json.Nodes;
using DarkSun.Persistence;

namespace DarkSun.Host.Headless.Playthrough;

/// <summary>
/// Projection dsun.playthrough-world.v1: the typed state the recording track's
/// <c>the recorder (not published)</c> <c>project</c> reads from the original's memory, plus the character-dialog word and the map-flag tile
/// lists, read here from the C# world under the same names, shapes and JSON types. It never reads expected values. The families are
/// split in two parts: the world (<c>PlaythroughProjection.World.cs</c>: actors, visible records, orders, paths, catalog, triggers, map
/// flags, the region session, the script machine and the world's scalars) and the rules (<c>PlaythroughProjection.Rules.cs</c>:
/// characters, combat records and turns, items and templates, effects, the power engine's tables and queues, timed events and the
/// inventory screens). A family the C# cannot produce is left out of the state and its name is listed in <c>unmodelled</c>.
/// </summary>
internal static partial class PlaythroughProjection
{
    public const string Name = "dsun.playthrough-world.v1";

    /// <summary>The state after the load or an event, and the family names the C# does not produce.</summary>
    /// <param name="experience">the party-character-experience.v1 extension: each character also gives its experience and high-water experience</param>
    public static (JsonObject State, List<string> Unmodelled) Project(PlayedGame game, bool experience = false)
    {
        var state = new JsonObject();
        var unmodelled = new List<string>();
        ProjectWorld(game, state, unmodelled);
        ProjectRules(game, state, unmodelled, experience);
        // the engine clock (the uint32 at DGROUP:11D6)
        state["clock"] = game.World.Engine.Animations.Clock;
        return (Sorted(state), unmodelled);
    }

    // the keys in ordinal order, as the original's JSON is written (the comparison is by key; the order only eases reading)
    private static JsonObject Sorted(JsonObject state)
    {
        var sorted = new JsonObject();
        foreach (var key in state.Select(p => p.Key).Order(StringComparer.Ordinal).ToList())
        {
            var value = state[key];
            state.Remove(key);
            sorted[key] = value;
        }
        return sorted;
    }

    /// <summary>A far pointer as the original projection writes it; the C# has no DOS memory, so only "not present" can be produced.</summary>
    internal static JsonObject AbsentPointer() => new() { ["linear"] = 0, ["offset"] = 0, ["present"] = false, ["segment"] = 0 };
}
