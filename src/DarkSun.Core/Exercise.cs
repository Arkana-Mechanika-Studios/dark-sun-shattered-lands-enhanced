namespace DarkSun.Core;

/// <summary>
/// A test-only observation point: while <see cref="Observer"/> is set (only by tests/DarkSun.Host.Tests/CompletenessRecorder.cs, when the environment
/// variable DSUN_COMPLETENESS_OUT names a folder), the code reports what it uses (kind, what): a GFF chunk read, a script started, a fight opcode, a sound or music id.
/// Nothing in the product sets it; a tool of the maintainers (not published) reads what the instrumented replays saw. Observing never changes behaviour.
/// </summary>
public static class Exercise
{
    /// <summary>Receives (kind, what); null in the product.</summary>
    public static Action<string, string>? Observer { get; set; }
}
