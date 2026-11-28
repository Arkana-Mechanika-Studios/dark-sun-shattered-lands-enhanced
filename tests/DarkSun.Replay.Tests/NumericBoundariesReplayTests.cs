using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the 249 original calls of <c>oracle/contracts/unverified/numeric-boundaries.json</c> (24 functions: the rectangle helpers, the grid snap, the GUI state
/// and window callback setters, the AFPM and BUTN accessors, the inventory cell rectangle and labels, the party power groups and the character roster) against
/// the C# ports. Each case's typed inputs are built as C# state (owned rectangles, control records, a window), the port is called, and the return and every cell
/// the case records are compared; a cell the original leaves untouched must be left untouched. A far pointer the original stores (the callback slots) is
/// compared as the C# delegate it becomes: null exactly when the original word is 0, and the same delegate the call was given. A pointer the original leaves in an
/// output cell is "untouched" when the C# writes no output. The sentinels the original stores are never executed (the packet says so). The power-group cases
/// need the restored party save, and the roster case the player's character file; without them they are reported NOT REPLAYABLE.
/// </summary>
public sealed class NumericBoundariesReplayTests(ITestOutputHelper output)
{
    private static GuiRectangle Rect(JsonElement e) => new((int)e[0].GetInt64(), (int)e[1].GetInt64(), (int)e[2].GetInt64(), (int)e[3].GetInt64());

    private static long[] Words(GuiRectangle r) => [(short)r.Left, (short)r.Top, (short)r.Right, (short)r.Bottom];

    private static long[] Words(JsonElement e) => OriginalCasePacket.Numbers(e);

    private static string Id(JsonElement c) => OriginalCasePacket.Id(c);

    private static long Returned(JsonElement c) => OriginalCasePacket.Returned(c);

    private static string Check(string what, long original, long actual) => OriginalCasePacket.Check(what, original, actual);

    private static string Check(string what, long[] original, long[] actual) => OriginalCasePacket.Check(what, original, actual);

    [Fact]
    public void TheRectangleHelpersReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "numeric-boundaries.json");
        foreach (var c in packet.CasesAt(0x31329))
        {
            var rect = Rect(c.GetProperty("inputs").GetProperty("rectangle"));
            packet.Compared(Id(c), Check("return", Returned(c), GuiRectangles.IsZero(rect) ? 1 : 0), Check("rectangle", Words(c.GetProperty("after").GetProperty("rectangle")), Words(rect)));
        }
        foreach (var c in packet.CasesAt(0x31114))
        {
            // the original clears the source cell in place; the destination cell is a sentinel it must not touch
            GuiRectangles.Clear(out var cleared);
            var after = c.GetProperty("after");
            packet.Compared(Id(c), Check("source", Words(after.GetProperty("source")), Words(cleared)),
                Check("destination", Words(after.GetProperty("destination")), Words(c.GetProperty("before").GetProperty("destination"))));
        }
        foreach (var c in packet.CasesAt(0x31183))
        {
            GuiRectangles.Copy(Rect(c.GetProperty("inputs").GetProperty("rectangle")), out var copy);
            var after = c.GetProperty("after");
            packet.Compared(Id(c), Check("destination", Words(after.GetProperty("destination")), Words(copy)),
                Check("source", Words(after.GetProperty("source")), Words(c.GetProperty("before").GetProperty("source"))));
        }
        foreach (var c in packet.CasesAt(0x311A3))
        {
            var inputs = c.GetProperty("inputs");
            packet.Compared(Id(c), Check("return", Returned(c), GuiRectangles.AreEqual(Rect(inputs.GetProperty("first")), Rect(inputs.GetProperty("second"))) ? 1 : 0));
        }
        foreach (var c in packet.CasesAt(0x31219))
        {
            var inputs = c.GetProperty("inputs");
            packet.Compared(Id(c), Check("return", Returned(c), GuiRectangles.Contains(Rect(inputs.GetProperty("rectangle")), (int)inputs.GetProperty("x").GetInt64(), (int)inputs.GetProperty("y").GetInt64()) ? 1 : 0));
        }
        foreach (var c in packet.CasesAt(0x2E811))
        {
            var inputs = c.GetProperty("inputs");
            packet.Compared(Id(c), Check("return", Returned(c), GuiRectangles.Overlaps(Rect(inputs.GetProperty("first")), Rect(inputs.GetProperty("second"))) ? 1 : 0));
        }
        foreach (var c in packet.CasesAt(0x2E9BC))
        {
            var inputs = c.GetProperty("inputs");
            var result = GuiCoordinates.SnapToGrid((int)inputs.GetProperty("x").GetInt64(), (int)inputs.GetProperty("y").GetInt64(), out var x, out var y);
            var after = c.GetProperty("after");
            packet.Compared(Id(c), Check("return", Returned(c), result), Check("x", after.GetProperty("x").GetInt64(), x), Check("y", after.GetProperty("y").GetInt64(), y));
        }
        packet.Finish();
    }

    [Fact]
    public void TheGuiStateAndCallbackSettersReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "numeric-boundaries.json");
        foreach (var c in packet.CasesAt(0x2AAB8))
        {
            var inputs = c.GetProperty("inputs");
            var colours = new GuiColors();
            for (var slot = 0; slot < GuiColors.Count; slot++)
            {
                colours.Set(slot, (short)Words(c.GetProperty("before").GetProperty("colours"))[slot]);
            }
            var result = colours.Set((int)inputs.GetProperty("slot").GetInt64(), (short)inputs.GetProperty("colour").GetInt64());
            packet.Compared(Id(c), Check("return", Returned(c), result),
                OriginalCasePacket.Check("colours", Words(c.GetProperty("after").GetProperty("colours")), Enumerable.Range(0, GuiColors.Count).Select(i => (long)colours[i])));
        }
        // the three dispatcher slots: the original stores a far pointer, the C# a delegate (the word 0 is null)
        foreach (var (offset, name) in new[] { (0x2AB2A, "global"), (0x2AB42, "idle"), (0x2AB5A, "scene") })
        {
            foreach (var c in packet.CasesAt(offset))
            {
                var dispatcher = new GuiDispatcher(new GuiWindowList(), new GuiKeyTarget());
                Func<GuiMessage, int> previous = _ => 1;
                Func<GuiMessage, int> given = _ => 2;
                object? Slot() => name switch { "global" => dispatcher.GlobalHandler, "idle" => dispatcher.IdleCallback, _ => dispatcher.SceneCallback };
                if (name == "global")
                {
                    dispatcher.SetGlobalHandler(previous);
                }
                else if (name == "idle")
                {
                    dispatcher.SetIdleCallback(previous);
                }
                else
                {
                    dispatcher.SetSceneCallback(previous);
                }
                var wanted = c.GetProperty("inputs").GetProperty("callback").GetInt64();
                if (name == "global")
                {
                    dispatcher.SetGlobalHandler(wanted == 0 ? null : given);
                }
                else if (name == "idle")
                {
                    dispatcher.SetIdleCallback(wanted == 0 ? null : given);
                }
                else
                {
                    dispatcher.SetSceneCallback(wanted == 0 ? null : given);
                }
                var after = c.GetProperty("after").GetProperty("callback").GetInt64();
                packet.Compared(Id(c), after == 0 ? (Slot() is null ? "" : "the slot should be empty") : (ReferenceEquals(Slot(), given) ? "" : "the slot should hold the given callback"));
            }
        }
        foreach (var (offset, which) in new[] { (0x2BFA7, 0), (0x2BFD7, 1), (0x2C007, 2) })
        {
            foreach (var c in packet.CasesAt(offset))
            {
                var window = new GuiOpenWindow(new GuiControls([]));
                Func<GuiMessage, int> previousMessage = _ => 1;
                Func<GuiOpenWindow, int> previousWindow = _ => 1;
                Func<GuiMessage, int> givenMessage = _ => 2;
                Func<GuiOpenWindow, int> givenWindow = _ => 2;
                window.MessageCallback = previousMessage;
                window.AfterControlsCallback = previousWindow;
                window.BeforeControlsCallback = previousWindow;
                var target = c.GetProperty("inputs").GetProperty("window").GetString() == "owned" ? window : null;
                var result = which switch
                {
                    0 => GuiWindowCallbacks.SetMessageCallback(target, givenMessage),
                    1 => GuiWindowCallbacks.SetAfterControlsCallback(target, givenWindow),
                    _ => GuiWindowCallbacks.SetBeforeControlsCallback(target, givenWindow),
                };
                object? slot = which switch { 0 => window.MessageCallback, 1 => window.AfterControlsCallback, _ => window.BeforeControlsCallback };
                object given = which == 0 ? givenMessage : givenWindow;
                object previous = which == 0 ? previousMessage : previousWindow;
                var changed = c.GetProperty("after").GetProperty("callback").GetInt64() != c.GetProperty("before").GetProperty("callback").GetInt64();
                packet.Compared(Id(c), Check("return", Returned(c), result), ReferenceEquals(slot, changed ? given : previous) ? "" : changed ? "the slot should hold the given callback" : "the slot should be unchanged");
            }
        }
        foreach (var c in packet.CasesAt(0x2AB72))
        {
            var inputs = c.GetProperty("inputs");
            var errors = new GuiErrorState { Code = (int)inputs.GetProperty("code").GetInt64(), Message = inputs.GetProperty("message").GetString()! };
            errors.Take(out var code, out var message);
            var after = c.GetProperty("after");
            packet.Compared(Id(c), Check("taken code", after.GetProperty("output_code").GetInt64(), code), OriginalCasePacket.Check("taken message", after.GetProperty("output_message").GetString()!, message),
                Check("code after", after.GetProperty("code").GetInt64(), errors.Code), OriginalCasePacket.Check("message after", after.GetProperty("message").GetString()!, errors.Message));
        }
        packet.Finish();
    }

    // an owned window table of one control: the original's record keeps its rectangle at +0x10 as four words; a C# record without GuiControlRecord.StoredRectangle has the
    // ones its size gives, and this packet's corners (-5, 7, 19, 31) are the ones a 25 by 25 control at (-5, 7) has. The independent stored corners are replayed by
    // VerificationFollowupReplayTests (afpm-stored-corners-disagree).
    private static GuiControls Window(string tag, int id, ushort status = 0xA55A, uint userData = 0x12345678, ushort flags = 0) =>
        new([new GuiControlRecord(tag, id, -5, 7, 25, 25, Flags: flags, Status: status, UserData: userData)]);

    [Fact]
    public void TheAfpmAndButtonAccessorsReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "numeric-boundaries.json");
        foreach (var c in packet.CasesAt(0x304F1))
        {
            var inputs = c.GetProperty("inputs");
            var window = Window("APFM", 42);
            var result = window.GetRectangle((int)inputs.GetProperty("id").GetInt64(), out var rectangle);
            var after = c.GetProperty("after");
            // the original writes the output (zeros for a missing control)
            packet.Compared(Id(c), Check("return", Returned(c), result), OriginalCasePacket.Check("output", Words(after.GetProperty("output")), Words(rectangle)),
                OriginalCasePacket.Check("stored rectangle", Words(after.GetProperty("rectangle")), Words(new GuiRectangle(window.All[0].Left, window.All[0].Top, window.All[0].Left + window.All[0].Width - 1, window.All[0].Top + window.All[0].Height - 1))));
        }
        foreach (var c in packet.CasesAt(0x305F6))
        {
            var inputs = c.GetProperty("inputs");
            var window = Window("APFM", 42);
            var result = window.SetUserData((int)inputs.GetProperty("id").GetInt64(), (uint)inputs.GetProperty("user_data").GetInt64());
            packet.Compared(Id(c), Check("return", Returned(c), result), Check("user data", c.GetProperty("after").GetProperty("user_data").GetInt64(), window.All[0].UserData),
                Check("status", c.GetProperty("after").GetProperty("status").GetInt64(), window.All[0].Status));
        }
        foreach (var c in packet.CasesAt(0x30643))
        {
            var inputs = c.GetProperty("inputs");
            var window = Window("APFM", 42, (ushort)inputs.GetProperty("status").GetInt64());
            var result = window.ChangeStatus((int)inputs.GetProperty("id").GetInt64(), (int)inputs.GetProperty("mask").GetInt64(), (int)inputs.GetProperty("operation").GetInt64());
            packet.Compared(Id(c), Check("return", Returned(c), result), Check("status", c.GetProperty("after").GetProperty("status").GetInt64(), window.All[0].Status));
        }
        foreach (var c in packet.CasesAt(0x2FEE6))
        {
            var inputs = c.GetProperty("inputs");
            var window = Window("BUTN", 42, flags: (ushort)inputs.GetProperty("flags").GetInt64());
            var errors = new GuiErrorState();
            var state = (int)c.GetProperty("before").GetProperty("state").GetInt64();
            var result = window.GetButtonState(inputs.GetProperty("missing").GetBoolean() ? 43 : 42, ref state, errors);
            var after = c.GetProperty("after");
            packet.Compared(Id(c), Check("return", Returned(c), result), Check("state", after.GetProperty("state").GetInt64(), state),
                Check("flags", after.GetProperty("flags").GetInt64(), window.All[0].Flags), Check("error code", after.GetProperty("error_code").GetInt64(), errors.Code));
        }
        foreach (var c in packet.CasesAt(0x6F4DC))
        {
            var inputs = c.GetProperty("inputs");
            var cell = (int)inputs.GetProperty("cell").GetInt64();
            // the window holds the control of the cell (id 0x2BCC + cell); a cell below 4 writes none of the four output words
            var window = Window("APFM", cell >= CellRectangles.FirstCell ? 0x2BCC + cell : 0x2BCC);
            var wrote = CellRectangles.TryGet(window, cell, out var rectangle);
            var after = c.GetProperty("after");
            var expected = Words(after.GetProperty("output"));
            var actual = wrote ? Words(rectangle) : Words(c.GetProperty("before").GetProperty("output"));
            packet.Compared(Id(c), OriginalCasePacket.Check("output", expected, actual));
        }
        packet.Finish();
    }

    [Fact]
    public void TheInventoryLabelsReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "numeric-boundaries.json");
        foreach (var c in packet.CasesAt(0x71F40))
        {
            packet.Compared(Id(c), Check("return", Returned(c), ConditionRank.Of((int)c.GetProperty("inputs").GetProperty("condition").GetInt64())));
        }
        foreach (var c in packet.CasesAt(0x72D29))
        {
            var inputs = c.GetProperty("inputs");
            packet.Compared(Id(c), Check("return", Returned(c), ClassColours.Of((int)inputs.GetProperty("class_id").GetInt64(), (int)inputs.GetProperty("text_colour").GetInt64())));
        }
        packet.Finish();
    }

    [Fact]
    public void ThePartyPowerGroupsReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "numeric-boundaries.json");
        var save = CombatTurnsReplayTests.Save();
        if (packet.Game is null || save is null)
        {
            foreach (var c in packet.CasesAt(0x72513))
            {
                packet.NotReplayable(Id(c), "needs the player's game and the maintainers' saved game SAVE01.SAV (not published)");
            }
            packet.Finish();
            return;
        }
        Assert.Equal("5c0cee48c7ed6774a631c071e0c41e8de5e07edfc834fd409ad38ddcd1ed5a87", OriginalCasePacket.Hash(File.ReadAllBytes(save)));
        var world = CombatReplayWorld.Restore(packet.Game, save).World;
        var groups = new CastGroups(world);
        foreach (var c in packet.CasesAt(0x72513))
        {
            var inputs = c.GetProperty("inputs");
            world.Inventory.State.SelectedActor = (short)inputs.GetProperty("actor").GetInt64();
            var result = groups.NextWithPowers((sbyte)inputs.GetProperty("after").GetInt64());
            packet.Compared(Id(c), Check("return", Returned(c), result), Check("selected actor", c.GetProperty("after").GetProperty("selected_actor").GetInt64(), world.Inventory.State.SelectedActor));
        }
        packet.Finish();
    }

    private sealed class CharsaveServices(GffArchive charsave) : ICreationServices
    {
        public int? SavedCharacterId(int chunk) =>
            charsave.ReadChunk(GffTag.Parse("CACT"), chunk) is { Length: >= 2 } bytes ? (short)(bytes[0] | bytes[1] << 8) : null;
    }

    [Fact]
    public void TheInstalledCharacterRosterReplays()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "numeric-boundaries.json");
        var file = packet.Game is null ? null : Path.Combine(packet.Game, "CHARSAVE.GFF");
        foreach (var c in packet.CasesAt(0x67C78))
        {
            if (file is null || !File.Exists(file))
            {
                packet.NotReplayable(Id(c), "needs the player's CHARSAVE.GFF");
            }
            else if (OriginalCasePacket.Hash(File.ReadAllBytes(file)) != c.GetProperty("inputs").GetProperty("archive_sha256").GetString())
            {
                packet.NotReplayable(Id(c), "CHARSAVE.GFF is not the character file the case was captured from");
            }
            else
            {
                packet.Compared(Id(c), Check("return", Returned(c), DarkSun.Core.Characters.CharacterRoster.IsComplete(new CharsaveServices(GffArchive.Parse(File.ReadAllBytes(file)))) ? 1 : 0));
            }
        }
        packet.Finish();
    }
}
