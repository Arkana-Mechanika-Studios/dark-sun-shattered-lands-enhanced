using System.Text.Json.Nodes;
using DarkSun.Core.World;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>The v2 events on the party save: top-level frames, the frames of an open question, the timing fields and nested scripts.</summary>
public sealed partial class EventLockstepV2Tests
{
    private static Action<GameWorld> Mode2 => world => world.Engine.Input.UpdateMode = 2;

    private static JsonObject Event(JsonObject response, int index) => response["events"]![index]!.AsObject();

    private static JsonObject Timing(JsonObject response, int index) => Event(response, index)["timing"]!.AsObject();

    private static int Int(JsonNode? node) => (int)(long)node!;

    private static uint Tick(JsonNode? node) => (uint)(long)node!;

    private static string MenuAnswers(string first) => $$"""{"menu":[{{first}}]}""";

    /// <summary>The inputs of <paramref name="pages"/> immediate text acknowledgements (a v2 event needs one for every page that waits).</summary>
    private static string Acks(int pages) =>
        "{\"acknowledgements\":[" + string.Join(",", Enumerable.Repeat("{\"value\":1,\"before_answer\":[]}", pages)) + "]}";

    // ---- v1 is unchanged

    [Fact]
    public void AV1RequestKeepsItsSchemaItsStringsUnsupportedAndHasNoV2Fields()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (code, response) = Run(s, Request(s, 1, 0, false, ("t", (20, 371), """{"strings":["abc"]}""")), "v1");
        Assert.Equal(1, code);
        Assert.Equal("dsun.lockstep-events-actual.v1", (string)response!["schema"]!);
        Assert.Null(response["clock"]);
        Assert.Null(response["dialog_divergences"]);
        var e = Event(response, 0);
        Assert.Equal("unsupported", (string)e["status"]!);
        Assert.Contains("cannot ask the player to type a line", (string)e["reason"]!, StringComparison.Ordinal);
        Assert.Equal(1, Int(e["unused_inputs"]!["strings"]));
        Assert.Null(e["timing"]);
        Assert.Null(e["nested_scripts"]);
    }

    [Fact]
    public void AV2RequestWithNoFramesGivesTheStatesOfTheV1RequestWithTheSameEvents()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var v1 = Run(s, Request(s, 12345, 0, false, ("a", Sounds, null), ("b", (19, 129), null), ("c", (74, 422), null)), "v1-equal").Response!;
        // v2 asks an explicit acknowledgement for every page that waits (v1 dismisses text without input); more are given than needed
        var v2 = Run(s, Request(s, 12345, 0, true, ("a", Sounds, null), ("b", (19, 129), Acks(9)), ("c", (74, 422), Acks(9))), "v2-equal").Response!;
        Assert.Equal("dsun.lockstep-events-actual.v2", (string)v2["schema"]!);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("ran", Status(v2, i));
            Assert.Equal(WithoutSceneOpening(Event(v1, i)["state"]!.AsObject()), WithoutSceneOpening(Event(v2, i)["state"]!.AsObject()));
            Assert.Equal(Event(v1, i)["text"]!.ToJsonString(), Event(v2, i)["text"]!.ToJsonString());
            Assert.Equal(Event(v1, i)["services"]!.ToJsonString(), Event(v2, i)["services"]!.ToJsonString());
            var timing = Timing(v2, i);
            Assert.Equal((0, 0), (Int(timing["scheduled_frames"]), Int(timing["completed_frames"])));
            Assert.Empty(timing["frames"]!.AsArray());
        }
    }

    /// <summary>
    /// The projection without what a v2 load adds by opening the scene as the original's load does (v1 keeps the loaded-save protocol and does not): the bitmap
    /// cache indices of the first draw, the occupancy bits of the placed combatants (map flags) and the event registers the party's tile events write.
    /// </summary>
    private static string WithoutSceneOpening(JsonObject state)
    {
        var copy = (JsonObject)state.DeepClone();
        foreach (var key in copy.Select(p => p.Key).Where(k => k.EndsWith("_bitmap_cache_index", StringComparison.Ordinal)
            || k is "map_flags" or "name_21" or "name_22" or "name_26" or "name_27" or "name_28").ToList())
        {
            copy.Remove(key);
        }
        return copy.ToJsonString();
    }

    // ---- top-level frames

    [Fact]
    public void AFrameEventAppliesItsTicksThenOneFrameAndReportsTheTiming()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var request = Request(s, 1, 100, true, ("f1", null, "3"), ("f2", null, "0"));
        var (code, response) = Run(s, request, "frames", Mode2);
        Assert.Equal(0, code);
        var first = Timing(response!, 0);
        Assert.Equal((100u, 103u), (Tick(first["start_tick"]), Tick(first["end_tick"])));
        Assert.Equal((1, 1), (Int(first["scheduled_frames"]), Int(first["completed_frames"])));
        var row = first["frames"]![0]!;
        Assert.Equal(("event", 0, 1, 3, 100u, 103u, 1),
            ((string)row["kind"]!, Int(row["index"]), Int(row["ordinal"]), Int(row["ticks"]), Tick(row["before_tick"]), Tick(row["after_tick"]), Int(row["completed"])));
        Assert.Equal(0, Int(first["start_tick_pending"]));                        // seeded false
        Assert.Equal(0, Int(first["end_tick_pending"]));                          // the frame's animation pass consumed the pending tick
        // the second event starts where the first ended; its frame has no ticks and the clock stays
        var second = Timing(response!, 1);
        Assert.Equal((103u, 103u), (Tick(second["start_tick"]), Tick(second["end_tick"])));
        Assert.Equal((0, 0, 0), (Int(first["start_palette_due"]), Int(first["end_palette_due"]), Int(second["end_palette_due"])));
        Assert.Equal(2, response!["events"]!.AsArray().Count);
    }

    [Fact]
    public void TheClockSeedSetsTheUnsavedTimingInputsOnceAndKeepsTheSavedGameTime()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var request = Request(s, 1, 6, true, ("a", null, "0"), ("b", null, "3"), ("sound", Sounds, null));
        request["clock"]!["initial_tick_pending"] = true;
        var (_, response) = Run(s, request, "seed", Mode2);
        var a = Timing(response!, 0);
        Assert.Equal((6u, 1, 0), (Tick(a["start_tick"]), Int(a["start_tick_pending"]), Int(a["start_palette_due"])));
        Assert.Equal(0, Int(a["end_tick_pending"]));                              // seeded pending, consumed by the frame
        // 6 + 3 crosses the 8th tick: palette work is due, and stays due (the host does not clear it)
        var b = Timing(response!, 1);
        Assert.Equal((9u, 0, 1), (Tick(b["end_tick"]), Int(b["end_tick_pending"]), Int(b["end_palette_due"])));
        Assert.Equal(1, Int(Timing(response!, 2)["end_palette_due"]));
        // the saved game time (name slot 0x29) is the loaded save's, as the v1 run of the same save shows
        var v1 = Run(s, Request(s, 1, 0, false, ("sound", Sounds, null)), "seed-v1").Response!;
        Assert.Equal((long)Event(v1, 0)["state"]!["name_29"]!, (long)Event(response!, 2)["state"]!["name_29"]!);
    }

    [Fact]
    public void TickAdditionWrapsAsUint32()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (_, response) = Run(s, Request(s, 1, uint.MaxValue, true, ("w", null, "3")), "wrap", Mode2);
        var timing = Timing(response!, 0);
        Assert.Equal((uint.MaxValue, 2u), (Tick(timing["start_tick"]), Tick(timing["end_tick"])));
    }

    [Fact]
    public void TheFirstFrameOnThePartySaveFiresTheArenaAnnouncerWhichWaitsForAnAcknowledgementItCannotHave()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        // the maintainers' notes (not published): the first frame reaches GPL2:1 and waits for a text acknowledgement before Request 14; a frame event takes
        // no inputs, so the event stops there as "input exhausted" (the original's adapter does the same). With the script run as an event
        // with an acknowledgement (EventLockstepV2AcknowledgementTests) it reaches the end of Request 14.
        var (code, response) = Run(s, Request(s, 1, 100, true, ("f1", null, "1"), ("f2", null, "1")), "announcer");
        Assert.Equal(1, code);
        Assert.Equal(["input exhausted", "skipped"], new[] { Status(response!, 0), Status(response!, 1) });
        var timing = Timing(response!, 0);
        Assert.Equal((101u, 1, 0), (Tick(timing["end_tick"]), Int(timing["scheduled_frames"]), Int(timing["completed_frames"])));
        Assert.Equal(0, Int(timing["frames"]![0]!["completed"]));                 // the frame stopped at the wait
        Assert.Contains("acknowledgement", (string)Event(response!, 0)["reason"]!, StringComparison.Ordinal);
        Assert.Contains("This day the mage Celgor", (string)Event(response!, 0)["text"]![0]!, StringComparison.Ordinal);
    }

    // ---- frames while a question is open

    [Fact]
    public void AnAnswersFramesRunWhileItsQuestionIsOpenThenTheAnswerIsDelivered()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var answers = MenuAnswers("""{"value":1,"before_answer":[{"ticks":1},{"ticks":2}]}""");
        var (_, response) = Run(s, Request(s, 1, 100, true, ("m", Menu, answers)), "before", Mode2);
        var timing = Timing(response!, 0);
        // the script's first menu is answered after two frames; its second question has no answer: input exhausted at that boundary
        Assert.Equal("input exhausted", Status(response!, 0));
        Assert.Equal((103u, 2, 2), (Tick(timing["end_tick"]), Int(timing["scheduled_frames"]), Int(timing["completed_frames"])));
        Assert.Equal(1, Int(timing["answers"]!["menu"]));
        var rows = timing["frames"]!.AsArray();
        Assert.Equal([("menu", 0, 1, 1), ("menu", 0, 2, 2)], rows.Select(r => ((string)r!["kind"]!, Int(r["index"]), Int(r["ordinal"]), Int(r["ticks"]))));
        Assert.Equal([(100u, 101u), (101u, 103u)], rows.Select(r => (Tick(r!["before_tick"]), Tick(r["after_tick"]))));
        // the answer was delivered: the script went on to its second question (the immediate-answer run shows the same pages)
        var immediate = Run(s, Request(s, 1, 100, true, ("m", Menu, MenuAnswers("""{"value":1,"before_answer":[]}"""))), "immediate", Mode2).Response!;
        Assert.Equal(Event(immediate, 0)["text"]!.ToJsonString(), Event(response!, 0)["text"]!.ToJsonString());
        Assert.Equal((100u, 0, 0), (Tick(Timing(immediate, 0)["end_tick"]), Int(Timing(immediate, 0)["scheduled_frames"]), Int(Timing(immediate, 0)["completed_frames"])));
    }

    [Fact]
    public void AMissingAnswerFailsInputExhaustedAtTheQuestionBeforeAnyFrame()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (code, response) = Run(s, Request(s, 1, 100, true, ("m", Menu, null), ("after", Sounds, null)), "exhausted", Mode2);
        Assert.Equal(1, code);
        Assert.Equal(["input exhausted", "skipped"], new[] { Status(response!, 0), Status(response!, 1) });
        var timing = Timing(response!, 0);
        Assert.Equal((100u, 0, 0, 0), (Tick(timing["end_tick"]), Int(timing["scheduled_frames"]), Int(timing["completed_frames"]), Int(timing["answers"]!["menu"])));
        Assert.Empty(timing["frames"]!.AsArray());
    }

    [Fact]
    public void AnInvalidAnswerIsUnsupportedNotDefaultedAndRunsNoFrame()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (_, response) = Run(s, Request(s, 1, 100, true, ("m", Menu, MenuAnswers("""{"value":99,"before_answer":[{"ticks":1}]}"""))), "invalid", Mode2);
        Assert.Equal("unsupported", Status(response!, 0));
        Assert.Contains("invalid input", (string)Event(response!, 0)["reason"]!, StringComparison.Ordinal);
        Assert.Equal(0, Int(Timing(response!, 0)["completed_frames"]));
    }

    [Fact]
    public void AStringAnswerIsDeliveredWholeAfterItsFramesAndStoredLowerCased()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var request = Request(s, 1, 100, true, ("d", (20, 371), """{"strings":[{"value":"AbC","before_answer":[{"ticks":1},{"ticks":2}]}]}"""));
        var (code, response) = Run(s, request, "string", Mode2);
        Assert.Equal(0, code);
        var timing = Timing(response!, 0);
        Assert.Equal((103u, 2, 2, 1), (Tick(timing["end_tick"]), Int(timing["scheduled_frames"]), Int(timing["completed_frames"]), Int(timing["answers"]!["strings"])));
        Assert.Equal(["strings", "strings"], timing["frames"]!.AsArray().Select(r => (string)r!["kind"]!));
        var strings = Event(response!, 0)["state"]!["local_strings"]!.AsArray().Select(b => (byte)(long)b!).ToArray();
        Assert.Contains("abc", System.Text.Encoding.Latin1.GetString(strings), StringComparison.Ordinal);
        Assert.Null(Event(response!, 0)["unused_inputs"]);
        // without an answer the question fails at its boundary
        var (_, none) = Run(s, Request(s, 1, 100, true, ("d", (20, 371), null)), "string-none", Mode2);
        Assert.Equal("input exhausted", Status(none!, 0));
        Assert.Contains("string answer", (string)Event(none!, 0)["reason"]!, StringComparison.Ordinal);
        Assert.Equal(0, Int(Timing(none!, 0)["scheduled_frames"]));
    }

    [Fact]
    public void FramesWithoutTheWorldsResourcesAreUnsupportedAndTheTimingIsListedUnmodelled()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var request = Request(s, 1, 100, true, ("f", null, "1"));
        request["archives"]!.AsObject().Remove("RESOURCE.GFF");
        var (code, response) = Run(s, request, "noresource");
        Assert.Equal(1, code);
        Assert.Equal("unsupported", Status(response!, 0));
        Assert.Contains("Frames need", (string)Event(response!, 0)["reason"]!, StringComparison.Ordinal);
        var unmodelled = response!["unmodelled"]!.AsArray().Select(x => (string)x!).ToList();
        Assert.Contains("timing.end_tick", unmodelled);
        Assert.Contains("timing.frames", unmodelled);
        Assert.NotNull(Event(response, 0)["state"]);
    }

    // ---- a script fired by a frame while the outer script is paused at its question

    [Fact]
    public void AFrameDuringAQuestionFiresTheAnnouncerAsANestedScriptAndTheOuterEventIsNotRestarted()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        // the announcer the first frame fires waits for a text acknowledgement: it takes the event's (only) one
        var answers = MenuAnswers("""{"value":1,"before_answer":[{"ticks":1},{"ticks":2}]}""")[..^1] + "," + Acks(1)[1..];
        // scene mode 0: the dialog does not suspend the world (the guard is tested in EventLockstepV2DialogTests)
        var (_, response) = Run(s, Request(s, 1, 100, true, ("m", Menu, answers)), "nested", world => world.SceneMode = 0);
        var e = Event(response!, 0);
        // the announcer now runs to the end of Request 14 (the story fight) inside the nested script; the outer script then resumes on the
        // VM context the nested run clobbered, as vm_run_gpl does (the original's behaviour is the open question to the recording track), and fails
        Assert.Equal("fatal", (string)e["status"]!);
        Assert.Contains("Unknown script operand", (string)e["reason"]!, StringComparison.Ordinal);
        var nested = Assert.Single(e["nested_scripts"]!.AsArray())!;
        Assert.Equal((2, 1, 1, "menu 0 frame 1", 12), (Int(nested["chunk"]), Int(nested["entry"]), Int(nested["type"]), (string)nested["during"]!, Int(nested["outer_chunk"])));
        Assert.Equal(1, Int(nested["outer_context_depth"]));
        // both frames completed (the first ran the nested announcer through the story fight); the outer script's first page was shown once and not run again
        var timing = Timing(response!, 0);
        Assert.Equal((2, 2, 1), (timing["frames"]!.AsArray().Count, Int(timing["completed_frames"]), Int(timing["answers"]!["menu"])));
        var pages = e["text"]!.AsArray().Select(p => (string)p!).ToList();
        Assert.StartsWith("I'm the Druid", pages[0], StringComparison.Ordinal);
        Assert.DoesNotContain("This day", pages[0], StringComparison.Ordinal);
        Assert.Contains("This day", pages[^1], StringComparison.Ordinal);   // the announcer printed into the same text window
    }
}
