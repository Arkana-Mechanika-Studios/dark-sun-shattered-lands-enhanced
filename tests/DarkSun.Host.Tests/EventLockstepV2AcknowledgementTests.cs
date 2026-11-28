using System.Text.Json.Nodes;
using DarkSun.Host.Headless;
using DarkSun.Presentation;

namespace DarkSun.Host.Tests;

/// <summary>
/// The v2 <c>acknowledgements</c> input: each answer is
/// <c>{"value":1,"before_answer":[...]}</c> and dismisses one blocking PrintText page; a nonblocking page consumes none; a wait with
/// no answer left fails <c>input exhausted</c> before any frame; the fifth <c>timing.answers.acknowledgements</c> counter exists exactly
/// when the event carries the key. The arena announcer (chunk 2 entry 1) of the party save is the real script that waits.
/// </summary>
public sealed partial class EventLockstepV2Tests
{
    private const string Immediate = """{"value":1,"before_answer":[]}""";

    private static string AcksJson(params string[] answers) => "{\"acknowledgements\":[" + string.Join(",", answers) + "]}";

    private static JsonObject WithEvent(string inputs)
    {
        var request = Valid();
        request["events"]!.AsArray().Add(JsonNode.Parse($$"""{"id":"a","type":"gpl","chunk":2,"entry":1,"inputs":{{inputs}}}"""));
        return request;
    }

    // ---- the request

    [Fact]
    public void AnAcknowledgementAnswerParsesWithItsScheduleAndTheKeysPresenceIsKept()
    {
        var request = EventRequest.Parse(WithEvent(AcksJson("""{"value":1,"before_answer":[{"ticks":1},{"ticks":2}]}""", Immediate)));
        var inputs = request.Events[^1].Inputs;
        Assert.Equal([1, 1], inputs.Acknowledgements);
        Assert.Equal([[1u, 2u], System.Array.Empty<uint>()], inputs.Schedule!.Acknowledgements);
        Assert.Equal([[1u, 2u], System.Array.Empty<uint>()], inputs.Schedule.Of("acknowledgements"));
        // an empty list is still the key: the fifth counter is reported (the other events carry no key)
        Assert.NotNull(EventRequest.Parse(WithEvent(AcksJson())).Events[^1].Inputs.Acknowledgements);
        Assert.Null(EventRequest.Parse(WithEvent("{}")).Events[^1].Inputs.Acknowledgements);
        Assert.Null(request.Events[1].Inputs.Acknowledgements);
    }

    [Theory]
    [InlineData("""{"value":2,"before_answer":[]}""")]                         // only 1 is valid
    [InlineData("""{"value":0,"before_answer":[]}""")]
    [InlineData("""{"value":"1","before_answer":[]}""")]
    [InlineData("""{"value":1.5,"before_answer":[]}""")]
    [InlineData("""{"value":1}""")]                                             // the schedule is explicit
    [InlineData("""{"before_answer":[]}""")]
    [InlineData("""{"value":1,"before_answer":[{"ticks":-1}]}""")]
    [InlineData("""{"value":1,"before_answer":[],"extra":1}""")]
    [InlineData("1")]                                                           // a plain value is not an answer object
    public void ABadAcknowledgementIsRejected(string answer)
    {
        Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(WithEvent(AcksJson(answer))));
    }

    [Fact]
    public void V1AndFrameEventsCannotCarryAcknowledgements()
    {
        var v1 = JsonNode.Parse("""
            {"schema":"dsun.lockstep-events.v1","projection":"dsun.world-state.v1","exe_sha256":"AB","save":{"path":"s.sav","sha256":"CD"},
             "archives":{"GPLDATA.GFF":"0000000000000000000000000000000000000000000000000000000000000000"},"random_state":1,
             "events":[{"id":"e","type":"gpl","chunk":2,"entry":1,"inputs":{"acknowledgements":[1]}}]}
            """)!.AsObject();
        Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(v1));
        var frame = Valid();
        frame["events"]!.AsArray().Add(JsonNode.Parse("""{"id":"f","type":"frame","ticks":1,"inputs":{"acknowledgements":[]}}"""));
        Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(frame));
    }

    // ---- the answers (no game needed)

    private static (EventInput Input, TextWindow Window) Window(EventInputs inputs)
    {
        var input = new EventInput();
        input.Begin(inputs);
        return (input, new TextWindow(input));
    }

    private static void Page(TextWindow window, string text)
    {
        window.Print(System.Text.Encoding.Latin1.GetBytes(text), 0);
        window.Print("END"u8, 0);
    }

    private static EventInputs Acknowledgements(int count) =>
        EventRequest.Parse(WithEvent(AcksJson([.. Enumerable.Repeat(Immediate, count)]))).Events[^1].Inputs;

    [Fact]
    public void ABlockingPageConsumesOneAcknowledgementAndANonblockingPageNone()
    {
        var (input, window) = Window(Acknowledgements(2));
        Page(window, "A page that waits");
        Assert.Equal(1, input.Consumed["acknowledgements"]);
        window.Print("END"u8, 0);                                  // no text gathered: nothing is shown, nothing waits
        Page(window, "DEBUG text shows only in the original's debugging mode");
        Assert.Equal(1, input.Consumed["acknowledgements"]);
        Assert.Equal(1, input.Unused["acknowledgements"]);
        Assert.Equal(["A page that waits"], input.Pages);
        window.Print("CLOSE"u8, 0);                                 // the DEBUG text stays gathered until the windows close
        Page(window, "Another page");
        Assert.Equal(2, input.Consumed["acknowledgements"]);
        Assert.DoesNotContain("acknowledgements", input.Unused.Keys);
        // no answer left: the third waiting page fails at the wait, and reserves nothing
        var exhausted = Assert.Throws<InputExhaustedException>(() => Page(window, "A third page"));
        Assert.Contains("acknowledgement", exhausted.Message, StringComparison.Ordinal);
        Assert.Equal(2, input.Consumed["acknowledgements"]);
    }

    [Fact]
    public void TheCountIsReportedExactlyWhenTheKeyIsPresent()
    {
        var (without, _) = Window(EventRequest.Parse(WithEvent("{}")).Events[^1].Inputs);
        Assert.DoesNotContain("acknowledgements", without.Consumed.Keys);
        Assert.Equal(["menu", "yes_no", "strings", "numbers"], FrameClock.Answers(without.Consumed).Select(p => p.Key));
        var (empty, _) = Window(Acknowledgements(0));
        Assert.Equal(0, empty.Consumed["acknowledgements"]);
        Assert.Equal(["menu", "yes_no", "strings", "numbers", "acknowledgements"], FrameClock.Answers(empty.Consumed).Select(p => p.Key));
    }

    [Fact]
    public void AV2PageWithoutAnAnswerFailsButAV1PageIsDismissedWithoutInput()
    {
        var (_, v2) = Window(EventRequest.Parse(WithEvent("{}")).Events[^1].Inputs);
        Assert.Throws<InputExhaustedException>(() => Page(v2, "A page"));
        var (v1, v1Window) = Window(EventInputs.None);
        Page(v1Window, "A page");
        Assert.Equal(["A page"], v1.Pages);
        Assert.DoesNotContain("acknowledgements", v1.Consumed.Keys);
    }

    // ---- the arena announcer on the party save

    [Fact]
    public void TheAnnouncerConsumesOneAcknowledgementAndRunsRequest14ToItsEnd()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (code, response) = Run(s, Request(s, 12345, 63, true, ("announcer", (2, 1), AcksJson(Immediate, Immediate))), "ack-immediate");
        Assert.Equal(0, code);
        var e = Event(response!, 0);
        Assert.Equal("ran", (string)e["status"]!);
        Assert.Contains("This day the mage Celgor", (string)e["text"]![0]!, StringComparison.Ordinal);
        var timing = Timing(response!, 0);
        Assert.Equal(["menu", "yes_no", "strings", "numbers", "acknowledgements"], timing["answers"]!.AsObject().Select(p => p.Key));
        Assert.Equal(1, Int(timing["answers"]!["acknowledgements"]));
        Assert.Equal((0, 0, 63u, 63u), (Int(timing["scheduled_frames"]), Int(timing["completed_frames"]), Tick(timing["start_tick"]), Tick(timing["end_tick"])));
        Assert.Equal(1, Int(e["unused_inputs"]!["acknowledgements"]));              // the second answer was never asked
        Assert.Equal(1, Int(e["state"]!["name_20"]));                               // Request 14 ran: the story fight started combat
    }

    [Fact]
    public void AnAcknowledgementsFramesRunAtTheWaitBeforeTheAnswerIsDelivered()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var answer = """{"value":1,"before_answer":[{"ticks":1},{"ticks":2}]}""";
        var (code, response) = Run(s, Request(s, 12345, 63, true, ("announcer", (2, 1), AcksJson(answer))), "ack-frames");
        Assert.Equal(0, code);
        var e = Event(response!, 0);
        Assert.Equal("ran", (string)e["status"]!);
        var timing = Timing(response!, 0);
        Assert.Equal((2, 2, 63u, 66u, 1), (Int(timing["scheduled_frames"]), Int(timing["completed_frames"]), Tick(timing["start_tick"]), Tick(timing["end_tick"]), Int(timing["end_tick_pending"])));
        var frames = timing["frames"]!.AsArray();
        Assert.Equal([("acknowledgements", 0, 1, 1, 63u, 64u, 1), ("acknowledgements", 0, 2, 2, 64u, 66u, 1)],
            frames.Select(f => ((string)f!["kind"]!, Int(f["index"]), Int(f["ordinal"]), Int(f["ticks"]), Tick(f["before_tick"]), Tick(f["after_tick"]), Int(f["completed"]))));
        Assert.Null(e["nested_scripts"]);                                           // the text wait has the world disabled: no script fires
        Assert.Null(e["unused_inputs"]);
    }

    [Fact]
    public void AnEventWithTheKeyButNoAnswerLeftFailsAtTheWaitBeforeAnyFrame()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (code, response) = Run(s, Request(s, 12345, 63, true, ("announcer", (2, 1), AcksJson()), ("after", (2, 1), AcksJson(Immediate))), "ack-none");
        Assert.Equal(1, code);
        Assert.Equal(["input exhausted", "skipped"], new[] { Status(response!, 0), Status(response!, 1) });
        var timing = Timing(response!, 0);
        Assert.Equal(0, Int(timing["answers"]!["acknowledgements"]));
        Assert.Equal((0, 0, 63u), (Int(timing["scheduled_frames"]), timing["frames"]!.AsArray().Count, Tick(timing["end_tick"])));
        Assert.Contains("acknowledgement", (string)Event(response!, 0)["reason"]!, StringComparison.Ordinal);
        Assert.Contains("This day the mage Celgor", (string)Event(response!, 0)["text"]![0]!, StringComparison.Ordinal);   // the page opened
        Assert.Null(Event(response!, 1)["timing"]);
    }

    [Fact]
    public void AnEventWithoutTheKeyFailsTheSameWayAndHasTheFourCounters()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (_, response) = Run(s, Request(s, 12345, 63, true, ("announcer", (2, 1), null)), "ack-missing");
        Assert.Equal("input exhausted", Status(response!, 0));
        Assert.Equal(["menu", "yes_no", "strings", "numbers"], Timing(response!, 0)["answers"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void AScriptWithNoBlockingPageLeavesItsAcknowledgementsUnused()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (code, response) = Run(s, Request(s, 12345, 63, true, ("sound", Sounds, AcksJson(Immediate))), "ack-unused");
        Assert.Equal(0, code);
        Assert.Equal(0, Int(Timing(response!, 0)["answers"]!["acknowledgements"]));
        Assert.Equal(1, Int(Event(response!, 0)["unused_inputs"]!["acknowledgements"]));
    }

    [Fact]
    public void AV1RequestWithTheKeyIsRejectedWithoutARun()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (code, response) = Run(s, Request(s, 1, 0, false, ("a", (2, 1), AcksJson(Immediate))), "ack-v1");
        Assert.Equal(2, code);
        Assert.Null(response);
    }
}
