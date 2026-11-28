using DarkSun.Core.Cinematics;

namespace DarkSun.Core.Tests;

/// <summary>
/// The selector table of the story scenes (sub_60FBE) and its wrapper (sub_88637): which host calls each selector makes, in which order, and where a failure
/// cuts it short. The expected sequences are worked out from the original's matched C; the original has no captured case for these routines.
/// </summary>
public sealed class StoryScenesTests
{
    private sealed class Host : IStoryScenesHost
    {
        public List<string> Calls { get; } = [];

        public bool Enabled { get; set; } = true;

        public bool EnterOk { get; set; } = true;

        public bool OpenOk { get; set; } = true;

        public bool StillOk { get; set; } = true;

        public int FailAt { get; set; } = -1;

        public bool EnterMode(int mode)
        {
            Calls.Add($"enter {mode}");
            return EnterOk;
        }

        public void LeaveMode(int again) => Calls.Add($"leave {again}");

        public bool OpenSceneFile()
        {
            Calls.Add("open");
            return OpenOk;
        }

        public void CloseSceneFile() => Calls.Add("close");

        public bool PlayScene(int scene)
        {
            Calls.Add($"play {scene}");
            return scene != FailAt;
        }

        public void EndPlayer() => Calls.Add("end");

        public void ClearPages() => Calls.Add("clear");

        public void FadeToBlack() => Calls.Add("fade");

        public void PrepareDisplay() => Calls.Add("prepare");

        public void HoldScene() => Calls.Add("hold");

        public bool LoadStill(int id)
        {
            Calls.Add($"load {id}");
            return StillOk;
        }

        public void ShowStill() => Calls.Add("show");

        public void Wait(int ticks) => Calls.Add($"wait {ticks}");

        public void ResumeScene() => Calls.Add("resume");
    }

    // The recorded sessions' controlled scene entry (the recorder (not published) play): EnterMode(0), the file, Movie.Run of the id, both pages cleared, the file closed, the player ended, the mode left
    [Fact]
    public void AControlledSceneRunsTheRecordersLifecycleInItsOrder()
    {
        var host = new Host { Enabled = false };
        Assert.True(new StoryScenes(host).Play(5));
        Assert.Equal(["enter 0", "open", "play 5", "clear", "close", "end", "leave 0"], host.Calls);
    }

    [Fact]
    public void AControlledSceneThatStopsStillTearsDownAndReportsIt()
    {
        var host = new Host { FailAt = 5 };
        Assert.False(new StoryScenes(host).Play(5));
        Assert.Equal(["enter 0", "open", "play 5", "clear", "close", "end", "leave 0"], host.Calls);
    }

    [Fact]
    public void AControlledSceneWhoseFileDoesNotOpenIsRefusedAfterTheTeardownWithoutClosingIt()
    {
        var host = new Host { OpenOk = false };
        Assert.Throws<InvalidOperationException>(() => new StoryScenes(host).Play(5));
        Assert.Equal(["enter 0", "open", "clear", "end", "leave 0"], host.Calls);
    }

    [Fact]
    public void AControlledSceneRefusedItsModeIsRefusedLoudly()
    {
        var host = new Host { EnterOk = false };
        Assert.Throws<InvalidOperationException>(() => new StoryScenes(host).Play(5));
        Assert.Equal(["enter 0"], host.Calls);
    }

    [Fact]
    public void TheOpeningPlaysEightScenesWithNoModeChangeAndDoesNotLeaveAMode()
    {
        var host = new Host();
        new StoryScenes(host).Show(0);
        Assert.Equal(["open", "play 1", "play 2", "play 3", "play 4", "play 5", "play 6", "play 7", "play 8", "clear", "close", "end"], host.Calls);
    }

    [Fact]
    public void AFailingSceneSkipsTheRestButNotTheTail()
    {
        var host = new Host { FailAt = 3 };
        new StoryScenes(host).Show(0);
        Assert.Equal(["open", "play 1", "play 2", "play 3", "clear", "close", "end"], host.Calls);
    }

    [Fact]
    public void TheLastScenesResultIsNotTested()
    {
        var host = new Host { FailAt = 8 };
        new StoryScenes(host).Show(0);
        Assert.Equal(12, host.Calls.Count);
        Assert.Equal("end", host.Calls[^1]);
    }

    [Fact]
    public void TheArenaEntersTheModeAndLeavesItWithOne()
    {
        var host = new Host();
        new StoryScenes(host).Show(1);
        Assert.Equal(["enter 1", "open", "play 9", "play 10", "clear", "close", "end", "leave 1"], host.Calls);
    }

    [Fact]
    public void TheArenaDoesNothingMoreWhenTheModeCannotBeEntered()
    {
        var host = new Host { EnterOk = false };
        new StoryScenes(host).Show(1);
        Assert.Equal(["enter 1"], host.Calls);
    }

    [Fact]
    public void AFileThatDoesNotOpenStillRunsTheTail()
    {
        var host = new Host { OpenOk = false };
        new StoryScenes(host).Show(1);
        Assert.Equal(["enter 1", "open", "clear", "close", "end", "leave 1"], host.Calls);
    }

    [Fact]
    public void TheFinaleFadesBetweenTheSecondAndThirdScene()
    {
        var host = new Host();
        new StoryScenes(host).Show(100);
        Assert.Equal(["fade", "prepare", "enter 0", "open", "play 11", "play 12", "fade", "play 13", "clear", "close", "end", "leave 0"], host.Calls);
    }

    [Fact]
    public void TheFinaleStopsAfterAFailedSecondScene()
    {
        var host = new Host { FailAt = 12 };
        new StoryScenes(host).Show(100);
        Assert.Equal(["fade", "prepare", "enter 0", "open", "play 11", "play 12", "clear", "close", "end", "leave 0"], host.Calls);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(300)]
    public void AStillIsLoadedShownAndHeld(int selector)
    {
        var host = new Host();
        new StoryScenes(host).Show(selector);
        Assert.Equal(["hold", "fade", $"load {selector}", "show", "wait 1000", "fade", "resume"], host.Calls);
    }

    [Fact]
    public void AMissingStillIsSkippedButTheScreenStillFadesAndResumes()
    {
        var host = new Host { StillOk = false };
        new StoryScenes(host).Show(200);
        Assert.Equal(["hold", "fade", "load 200", "fade", "resume"], host.Calls);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(99)]
    [InlineData(1000)]
    public void AnyOtherSelectorDoesNothing(int selector)
    {
        var host = new Host();
        new StoryScenes(host).Show(selector);
        Assert.Empty(host.Calls);
    }

    [Fact]
    public void WithTheCinematicsOffNothingHappensAndTheRequestWrapperPassesTheSelectorThrough()
    {
        var off = new Host { Enabled = false };
        var scenes = new StoryScenes(off);
        scenes.Show(1);
        scenes.Request(1);
        Assert.Empty(off.Calls);

        var on = new Host();
        new StoryScenes(on).Request(1);
        Assert.Equal(["enter 1", "open", "play 9", "play 10", "clear", "close", "end", "leave 1"], on.Calls);
    }
}
