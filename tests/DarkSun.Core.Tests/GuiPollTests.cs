using System.Buffers.Binary;
using DarkSun.Core.Frontend;

namespace DarkSun.Core.Tests;

/// <summary>The GUI message poll (sub_35C75, symbolic assembly read against the disassembly). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class GuiPollTests
{
    private const ushort LeftPress = 2;
    private const ushort LeftRelease = 4;

    private static byte[] Record(short kind, params ushort[] rest)
    {
        var record = new byte[14];
        BinaryPrimitives.WriteInt16LittleEndian(record, kind);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(2), 14);
        for (var k = 0; k < rest.Length; k++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4 + 2 * k), rest[k]);
        }
        return record;
    }

    private static byte[] Key(ushort key) => Record(1, 0, key);

    private static byte[] Mouse(int x, int y, ushort bits) => Record(2, 0, (ushort)x, (ushort)y, 0, bits);

    private static (GuiPoll Poll, ManagerRig Rig, InputQueue Queue, GuiDispatcher Dispatcher) Create()
    {
        var rig = new ManagerRig();
        var queue = new InputQueue(500);
        var dispatcher = new GuiDispatcher(rig.Windows, rig.KeyTarget);
        return (new GuiPoll(rig.Manager, new GuiManagerServices(rig.Windows, rig.KeyTarget, rig.Interaction, rig.ClipState, rig.Clips, rig.Draw, rig.Cursor, rig.Pointer, rig.Highlight, rig.Surfaces, rig.Font, rig.Errors, rig.Display, 319), dispatcher, queue), rig, queue, dispatcher);
    }

    private static GuiControlRecord Button(int id, byte hotkey = 0, int left = 5) => new("BUTN", id, left, 6, 30, 12, Label: "OK", Hotkey: hotkey);

    [Fact]
    public void AnEmptyQueueGivesTheIdleMessageWithTheRecordBufferCopied()
    {
        var (poll, _, _, _) = Create();

        Assert.Equal(0, poll.Poll(null, out var message));

        Assert.Equal(GuiPoll.Idle, message.Event);
        Assert.All(Enumerable.Range(1, 11), k => Assert.Equal(0, message[k]));
    }

    [Fact]
    public void AKeyWithNothingToTakeItBecomesAKeyMessageAndClearsTheKeyTarget()
    {
        var (poll, rig, queue, _) = Create();
        queue.Append(Key(0x1E41));
        var window = rig.AddWindow(0, 0, 100, 60, 8);
        rig.KeyTarget.Window = window;

        Assert.Equal(0, poll.Poll(null, out var message));

        Assert.Equal(6, message.Event);
        Assert.Equal(0x1E41, message.KeyWord);
        Assert.Null(rig.KeyTarget.Window);
        Assert.Equal(1, message[3]);                    // the record's own kind and length are words 3 and 4
        Assert.Equal(14, message[4]);
    }

    [Fact]
    public void AKeyThatIsAButtonHotkeyOfTheActiveWindowGivesAControlMessageAndSetsTheKeyTarget()
    {
        var (poll, rig, queue, _) = Create();
        var window = rig.AddWindow(0, 0, 100, 60, GuiOpenWindow.HotkeysFlag, Button(7, (byte)'O'));
        rig.Windows.Active = window;
        queue.Append(Key(0x186F));                       // the character 'o'

        poll.Poll(null, out var message);

        Assert.Equal(2, message.Event);
        Assert.Equal(7, message.ControlId);
        Assert.Equal(0x186F, message.KeyWord);
        Assert.Same(window, rig.KeyTarget.Window);
    }

    [Fact]
    public void AKeyIsLookedUpOnlyInTheFilterWindow()
    {
        var (poll, rig, queue, _) = Create();
        var window = rig.AddWindow(0, 0, 100, 60, GuiOpenWindow.HotkeysFlag, Button(7, (byte)'O'));
        var other = rig.AddWindow(0, 0, 100, 60, 8);
        rig.Windows.Active = window;
        queue.Append(Key(0x186F));
        queue.Append(Key(0x186F));

        poll.Poll(other, out var first);
        poll.Poll(window, out var second);

        Assert.Equal(6, first.Event);
        Assert.Equal(2, second.Event);
        Assert.Equal(7, second.ControlId);
    }

    [Fact]
    public void EscapeInMenuModeIsDroppedAndTheStagedRecordTakesItsPlace()
    {
        var (poll, rig, queue, _) = Create();
        rig.Interaction.Flags = 2;
        queue.Append(Key(0x011B));
        Key(0x1E41).CopyTo(queue.Staged, 0);

        poll.Poll(null, out var message);

        Assert.Equal(6, message.Event);
        Assert.Equal(0x1E41, message.KeyWord);
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void EscapeOutsideMenuModeIsAnOrdinaryKey()
    {
        var (poll, _, queue, _) = Create();
        queue.Append(Key(0x011B));

        poll.Poll(null, out var message);

        Assert.Equal(6, message.Event);
        Assert.Equal(0x011B, message.KeyWord);
    }

    [Fact]
    public void ARecordOfAnUnknownKindIsDroppedAndTheNextOneTaken()
    {
        var (poll, _, queue, _) = Create();
        queue.Append(Record(9));
        queue.Append(Key(0x1E41));

        poll.Poll(null, out var message);

        Assert.Equal(6, message.Event);
    }

    [Fact]
    public void AnIdleRecordIsReturnedAsItIs()
    {
        var (poll, _, queue, _) = Create();
        queue.Append(Record(3, 0xAA));

        Assert.Equal(0, poll.Poll(null, out var message));

        Assert.Equal(2, message.Event);                  // the output was never given another kind
        Assert.Equal(3, message[3]);
        Assert.Equal(0xAA, message[5]);
    }

    [Fact]
    public void AMouseReleaseOnAButtonGivesTheControlMessageWithTheToggleWord()
    {
        var (poll, rig, queue, _) = Create();
        var window = rig.AddWindow(10, 20, 100, 60, 8, Button(1));
        window.Entries.Add(new GuiWindowEntry("BUTN", 1));
        queue.Append(Mouse(20, 30, 0));
        queue.Append(Mouse(20, 30, LeftPress));
        queue.Append(Mouse(20, 30, LeftRelease));

        // the move and the press report nothing: the next record is taken
        Assert.Equal(0, poll.Poll(null, out var message));

        Assert.Equal(2, message.Event);
        Assert.Equal(1, message.ControlId);
        Assert.Equal((int)rig.Interaction.ButtonToggleResult, (int)message[2]);              // the toggle word the release stored
        Assert.Equal(20, message[6]);                    // the packet's x and y are words 6 and 7
        Assert.Equal(30, message[7]);
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void AMouseMoveThatReportsNothingFallsThroughToTheIdleMessage()
    {
        var (poll, _, queue, _) = Create();
        queue.Append(Mouse(200, 150, 0));

        poll.Poll(null, out var message);

        Assert.Equal(GuiPoll.Idle, message.Event);
    }

    [Fact]
    public void TheGlobalRecordGoesToTheGlobalHandlerAsACloseMessageCarryingTheWindowUnderThePointer()
    {
        var (poll, rig, queue, dispatcher) = Create();
        var window = rig.AddWindow(0, 0, 100, 60, 8);
        rig.Interaction.HitWindow = window;
        GuiMessage? seen = null;
        dispatcher.SetGlobalHandler(m =>
        {
            seen = m;
            return 77;
        });
        queue.Append(Record(0xF));

        var answer = poll.Poll(null, out var message);

        Assert.Equal(77, answer);
        Assert.Equal(1, message.Event);
        Assert.Equal(seen, message);
        Assert.Equal(window.Id, (uint)(message[10] | (message[11] << 16)));
    }

    [Fact]
    public void TheGlobalRecordWithNoHandlerAnswersZero()
    {
        var (poll, _, queue, _) = Create();
        queue.Append(Record(0xF));

        Assert.Equal(0, poll.Poll(null, out var message));
        Assert.Equal(1, message.Event);
    }

    [Fact]
    public void TheHighlightMessageNeedsItsMarkerAndOtherStatesAreIgnored()
    {
        var (poll, _, queue, _) = Create();
        queue.Append(Record(4, 0x99, 0));               // not the marker: dropped
        queue.Append(Record(4, 0xCC, 5));               // another state: returns with the kind unchanged

        Assert.Equal(0, poll.Poll(null, out var message));

        Assert.Equal(2, message.Event);
        Assert.Equal(5, message[5 + 1]);
    }

    [Fact]
    public void TheHighlightMessageWithStateZeroRemovesTheHighlight()
    {
        var (poll, _, queue, _) = Create();
        queue.Append(Record(4, 0xCC, 0));

        Assert.Equal(0, poll.Poll(null, out _));
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void AKeyForTheHighlightedBoxSendsItsEnterCommandAsAControlMessage()
    {
        var (poll, rig, queue, _) = Create();
        var (box, window) = GuiEboxDrawTests.Make("ab");
        window.Id = 9;
        box.Flags = GuiEbox.SelectableFlag | GuiEbox.EnterCommandFlag;
        box.EnterCommand = 0x42;
        rig.Highlight.Activate(box, rig.Font, rig.Draw, 3, rig.Errors);
        queue.Append(Key(0x1C0D));

        Assert.Equal(0, poll.Poll(null, out var message));

        Assert.Equal(2, message.Event);
        Assert.Equal(0x42, message.ControlId);
        Assert.Equal(9u, (uint)(message[10] | (message[11] << 16)));
    }

    [Fact]
    public void AKeyForTheHighlightedBoxThatSendsNothingIsConsumed()
    {
        var (poll, rig, queue, _) = Create();
        var (box, _) = GuiEboxDrawTests.Make("ab");
        box.Flags = GuiEbox.SelectableFlag;
        rig.Highlight.Activate(box, rig.Font, rig.Draw, 3, rig.Errors);
        queue.Append(Key('X'));

        poll.Poll(null, out var message);

        Assert.Equal(GuiPoll.Idle, message.Event);
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void AnUninstalledQueueIsRefusedInsteadOfLoopingForEver()
    {
        var (poll, _, queue, _) = Create();
        queue.Installed = false;

        Assert.Throws<InvalidOperationException>(() => poll.Poll(null, out _));
    }
}
