namespace DarkSun.Core.Tests;

/// <summary>The test-only observation point: a flow's scoped observer hears only its own flow's reports, so tests that count reports can run at the same time.</summary>
public sealed class ExerciseTests
{
    [Fact]
    public void AScopedObserverHearsItsOwnFlowAndNotAnotherOneRunningAtTheSameTime()
    {
        var heard = new List<string>();
        var previous = Exercise.ScopedObserver;
        Exercise.ScopedObserver = (kind, what) => heard.Add($"{kind} {what}");
        try
        {
            // another test's flow: started without this flow's context, it reports a sound of its own and sets an observer of its own
            Thread other;
            using (ExecutionContext.SuppressFlow())
            {
                other = new Thread(() =>
                {
                    Exercise.ScopedObserver = (_, _) => { };
                    Exercise.Observer?.Invoke("sound", "2");
                    Exercise.ScopedObserver = null;
                });
                other.Start();
            }
            other.Join();
            Exercise.Observer?.Invoke("sound", "1");
        }
        finally
        {
            Exercise.ScopedObserver = previous;
        }
        Assert.Equal(["sound 1"], heard);
    }
}
