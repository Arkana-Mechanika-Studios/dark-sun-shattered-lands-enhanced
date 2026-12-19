namespace DarkSun.Core;

/// <summary>
/// A test-only observation point: while <see cref="Observer"/> is set (only by tests/DarkSun.Host.Tests/CompletenessRecorder.cs, when the environment
/// variable DSUN_COMPLETENESS_OUT names a folder), the code reports what it uses (kind, what): a GFF chunk read, a script started, a fight opcode, a sound or music id.
/// Nothing in the product sets it; a tool of the maintainers (not published) reads what the instrumented replays saw. Observing never changes behaviour.
/// </summary>
public static class Exercise
{
    private static readonly AsyncLocal<Action<string, string>?> Scoped = new();
    private static Action<string, string>? _process;

    /// <summary>
    /// Receives (kind, what); null in the product. Setting it sets the process-wide observer; reading it gives that observer joined with the <see cref="ScopedObserver"/> of the
    /// calling flow, so that every report reaches both.
    /// </summary>
    public static Action<string, string>? Observer
    {
        get => Scoped.Value is { } scoped ? (_process is { } process ? scoped + process : scoped) : _process;
        set => _process = value;
    }

    /// <summary>
    /// An observer of the calling flow only (an <see cref="AsyncLocal{T}"/>): a test that counts what one call reports sets it, and tests running at the same time on other
    /// flows neither reach it nor replace it.
    /// </summary>
    public static Action<string, string>? ScopedObserver
    {
        get => Scoped.Value;
        set => Scoped.Value = value;
    }
}
