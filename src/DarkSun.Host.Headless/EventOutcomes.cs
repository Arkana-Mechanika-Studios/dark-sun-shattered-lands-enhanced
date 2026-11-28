using System.Text.Json.Nodes;
using DarkSun.Core.Scripting;

namespace DarkSun.Host.Headless;

/// <summary>How one event of a lockstep request ended (<see cref="EventOutcomes.Wire"/> gives the response file's spelling).</summary>
internal enum EventStatus
{
    /// <summary>The event ran to its end.</summary>
    Ran,

    /// <summary>The script asked for an input the request did not provide.</summary>
    InputExhausted,

    /// <summary>The C# does not model something the event needs (or stopped on a state the original does not reach).</summary>
    Unsupported,

    /// <summary>The script ended with a fatal error.</summary>
    Fatal,

    /// <summary>An earlier event did not run, so this one was not tried.</summary>
    Skipped,
}

/// <summary>
/// The result of one event of a lockstep request, as the response file words it: the status strings are part of the oracle's wire contract and must keep their
/// spelling. Both lockstep runners (<see cref="EventLockstep"/> and the playthrough runner) run an event and file its outcome through here.
/// </summary>
internal static class EventOutcomes
{
    /// <summary>The response file's word for a status.</summary>
    public static string Wire(EventStatus status) => status switch
    {
        EventStatus.Ran => "ran",
        EventStatus.InputExhausted => "input exhausted",
        EventStatus.Unsupported => "unsupported",
        EventStatus.Fatal => "fatal",
        EventStatus.Skipped => "skipped",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    /// <summary>The response entry of an event that was not tried because an earlier one did not run.</summary>
    public static JsonObject SkippedEntry(string id) => new() { ["id"] = id, ["status"] = Wire(EventStatus.Skipped), ["reason"] = "an earlier event did not run" };

    /// <summary>
    /// Runs one event and returns how it ended: "ran" with no reason, or the status and the reason of the failure it stopped with. Exceptions that are not failures of
    /// the event itself pass through.
    /// </summary>
    /// <param name="run">the event</param>
    /// <param name="playthrough">the playthrough runner also files a null reference, and gives the place it happened</param>
    public static (EventStatus Status, string? Reason) Run(Action run, bool playthrough)
    {
        try
        {
            run();
            return (EventStatus.Ran, null);
        }
        catch (InputExhaustedException x)
        {
            return (EventStatus.InputExhausted, x.Message);
        }
        catch (InputInvalidException x)
        {
            return (EventStatus.Unsupported, "invalid input: " + x.Message);
        }
        catch (Exception x) when (x is ScriptUnsupportedException or ScriptLimitException)
        {
            return (EventStatus.Unsupported, x.Message);
        }
        catch (ScriptFatalException x)
        {
            return (EventStatus.Fatal, x.Message);
        }
        catch (Exception x) when (x is InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException
            or NotSupportedException or KeyNotFoundException || (playthrough && x is NullReferenceException))
        {
            var place = playthrough ? $" at {x.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}" : "";
            return (EventStatus.Unsupported, $"the C# stopped with {x.GetType().Name}: {x.Message}{place}");
        }
    }
}
