using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The shared GUI helpers (the by-value 12-word message, find_control and the button states, the modal poll, the button flash) and the title and game-over
/// logic of part "ftitle" over synthetic windows; the original's own numbers are the replays' (FrontTitleReplayTests).
/// </summary>
public sealed class FrontTitleTests
{
    private sealed class Queue(params GuiMessage[] messages) : IGuiMessageSource
    {
        private readonly Queue<GuiMessage> _messages = new(messages);

        public GuiMessage Next() => _messages.Dequeue();
    }

    [Fact]
    public void AMessageHoldsTwelveWordsWithTheEventControlAndKeyInPlace()
    {
        var message = GuiMessage.Of(2, 2099, 0, 2, 14, 0, 159, 99, 19322, 4, 0, 0);
        Assert.Equal(GuiMessage.Words, message.ToArray().Length);
        Assert.Equal(GuiEvent.Control, message.Event);
        Assert.Equal(2099, message.ControlId);
        Assert.Equal(159, message.KeyWord);
        Assert.Equal("[2, 2099, 0, 2, 14, 0, 159, 99, 0, 0, 0, 0]", GuiMessage.ControlPressed(2099, 159, 99).ToString());
        Assert.Equal(0x011B, GuiMessage.KeyPressed(0x011B).KeyWord);
    }

    [Fact]
    public void FindControlMatchesTheTagAndTheIdAndStatesChangeTheTwoWords()
    {
        var controls = new GuiControls([new GuiControlRecord("BUTN", 2099, 0, 0, 319, 199), new GuiControlRecord("EBOX", 5, 1, 1, 8, 8)]);
        var changes = new List<(int, int)>();
        controls.StateChanged = (id, state) => changes.Add((id, state));
        Assert.NotNull(controls.Button(2099));
        Assert.Null(controls.Button(5));
        Assert.Equal(-1, controls.SetState(7, 4));
        Assert.Equal(0, controls.SetState(2099, 4));
        Assert.Equal(1, controls.Button(2099)!.Status);
        controls.SetState(2099, 1);
        Assert.Equal(3, controls.Button(2099)!.Status);
        Assert.Equal(0x4000, controls.Button(2099)!.Flags);
        controls.SetState(2099, 5);
        controls.SetState(2099, 0);
        Assert.Equal(0, controls.Button(2099)!.Status);
        Assert.Equal(0, controls.Button(2099)!.Flags);
        controls.SetState(2099, 2);
        Assert.Equal(0x8000, controls.Button(2099)!.Flags);
        Assert.Equal(2099, controls.ControlAt(0, 0)!.Id);
        Assert.Null(controls.ControlAt(320, 0));
        Assert.Equal([(2099, 4), (2099, 1), (2099, 5), (2099, 0), (2099, 2)], changes);
    }

    [Fact]
    public void TheModalPollKeepsPollingOnKeysAndEndsOnAControlOrKinds145()
    {
        var calls = new List<GuiMessage>();
        var source = new Queue(GuiMessage.KeyPressed(0x1C0D), GuiMessage.Of(3), GuiMessage.ControlPressed(2099, 159, 99));
        var result = GuiModal.Run(source, message =>
        {
            calls.Add(message);
            return 0;
        }, out var output);
        Assert.Equal(0, result);
        Assert.Equal(2099, output.ControlId);
        Assert.Equal(2, calls.Count);
        foreach (var kind in new[] { 1, 4, 5 })
        {
            Assert.Equal(0, GuiModal.Run(new Queue(GuiMessage.Of(kind)), null, out var ended));
            Assert.Equal(kind, ended.Event);
        }
    }

    [Fact]
    public void TheModalPollReturnsTheCallbacksNonzeroAnswer()
    {
        Assert.Equal(-1, GuiModal.Run(new Queue(GuiMessage.KeyPressed(0x011B)), _ => -1, out _));
    }

    [Fact]
    public void AButtonFlashesThroughStates4And5ForEachPass()
    {
        var controls = new GuiControls([new GuiControlRecord("BUTN", 2048, 0, 0, 10, 10)]);
        var states = new List<int>();
        controls.StateChanged = (_, state) => states.Add(state);
        var presented = 0;
        GuiFlash.Press(controls, 2048, 3, () => presented++);
        Assert.Equal([4, 5, 4, 5, 4, 5], states);
        Assert.Equal(6, presented);
    }

    private static GameWorld World()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, 58, 1, 71, 1]),
            new byte[(ObjectStore.ReferenceHandle + 4) * 3], [new byte[21], new byte[8 * 58], null, new byte[8 * 71], null]);
        return new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
    }

    private sealed class Host : ITitleHost
    {
        public List<string> Log { get; } = [];

        public GuiControls OpenWindow(bool fresh)
        {
            Log.Add($"open {fresh}");
            return new GuiControls(new[] { 2048, 2049, 2050, 2051 }.Select(id => new GuiControlRecord("BUTN", id, 0, 0, 5, 5)));
        }

        public void CloseWindow(bool toWorld) => Log.Add($"close {toWorld}");

        public void Present() => Log.Add("present");

        public void Refresh() => Log.Add("refresh");
    }

    [Theory]
    [InlineData(2048, "start", 1)]
    [InlineData(8100, "start", 1)]
    [InlineData(8101, "start", 1)]
    [InlineData(2050, "load", 0)]
    [InlineData(8105, "load", 0)]
    [InlineData(2051, "exit", 1)]
    [InlineData(8107, "exit", 1)]
    public void EachActionFlashesItsButtonThenClosesWithItsFlagAndRuns(int control, string action, int flag)
    {
        var world = World();
        world.Screens.Dialog = true;
        var host = new Host();
        var ran = new List<string>();
        var title = new TitleScreen(world) { Host = host, StartRequested = () => ran.Add("start"), LoadRequested = () => ran.Add("load") };
        title.Open(1);
        Assert.Equal(0, title.Callback(GuiMessage.Of(2, control)));
        Assert.Equal(action == "exit", !title.Running);
        Assert.Equal(action is "start" or "load" ? [action] : [], ran);
        Assert.Contains($"close {flag == 1}", host.Log);
        Assert.Equal(6, host.Log.Count(l => l == "present"));
        Assert.False(title.IsOpen);
    }

    [Fact]
    public void EventOneExitsAndOtherEventsOnlyRefresh()
    {
        var world = World();
        world.Screens.Dialog = true;
        var host = new Host();
        var title = new TitleScreen(world) { Host = host };
        title.Open(1);
        Assert.Equal(0, title.Callback(GuiMessage.Of(0)));
        Assert.Equal(0, title.Callback(GuiMessage.KeyPressed(0x1C0D)));
        Assert.True(title.Running);
        Assert.True(title.IsOpen);
        Assert.Equal(0, title.Callback(GuiMessage.CloseRequest()));
        Assert.False(title.Running);
        Assert.False(title.IsOpen);
    }

    [Fact]
    public void GameOverWaitsForTheButtonAndCleansUp()
    {
        var world = World();
        var polls = 0;
        var over = new GameOver(world) { Host = new Scripted(() => ++polls == 1 ? GuiMessage.KeyPressed(0x1C0D) : GuiMessage.ControlPressed(GameOver.Button, 159, 99)) };
        over.Run();
        Assert.Equal(2, polls);
        Assert.False(over.IsOpen);
        Assert.Equal(GameOver.Button, over.LastMessage.ControlId);
        // the standalone callback closes on events 1 and 6 and on the button, and refreshes on others
        Assert.Equal(-1, over.Callback(GuiMessage.CloseRequest()));
        Assert.Equal(-1, over.Callback(GuiMessage.KeyPressed(0x011B)));
        Assert.Equal(-1, over.Callback(GuiMessage.ControlPressed(GameOver.Button)));
        Assert.Equal(0, over.Callback(GuiMessage.ControlPressed(7)));
    }

    [Fact]
    public void GameOverCallbackFlushesTheInputAndItsCleanupRefreshes()
    {
        // sub_863C9: any message that does not close empties the input queue (sub_29325); sub_863F9 ends with the display refresh (sub_39A8E) (differential callbacks-v1)
        var flushes = 0;
        var host = new Scripted(() => GuiMessage.CloseRequest());
        var over = new GameOver(World()) { Host = host, FlushInput = () => flushes++ };
        Assert.Equal(0, over.Callback(GuiMessage.ControlPressed(7)));
        Assert.Equal(0, over.Callback(GuiMessage.Of(GuiEvent.Idle)));
        Assert.Equal(2, flushes);
        Assert.Equal(0, host.Presents);
        Assert.Equal(-1, over.Callback(GuiMessage.CloseRequest()));
        Assert.Equal(2, flushes);
        Assert.Equal(1, host.Presents);
    }

    private sealed class Scripted(Func<GuiMessage> next) : IGameOverHost, IGuiMessageSource
    {
        public GuiControls OpenWindow() => new([new GuiControlRecord("BUTN", GameOver.Button, 0, 0, 319, 199)]);

        public IGuiMessageSource Messages => this;

        public GuiMessage Next() => next();

        public void CloseWindow()
        {
        }

        public int Presents { get; private set; }

        public void Present() => Presents++;
    }
}
