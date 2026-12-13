using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the portrait wave (contracts/differential/portrait-v1, key portrait1_callback): the HUD's portrait callback. The original's
/// calls to the routines of other parts are answered at the boundary and traced (the recorder (not published)); here HudCallbacks.Portrait runs
/// with recording seams in the same places, its calls are written as trace records (the callee's 1-based position in the profile's list, then the
/// compared words) and its own effects are written back to the state.
/// </summary>
// Checks portrait1_callback (sub_79821 exe 0x70B31); tests: DifferentialPortraitTests
internal static class DifferentialPortrait
{
    private const int Records = 12;
    private const int Width = 28;

    // the trace codes: the callees' positions in the profile's list
    private const int Menu = 1;
    private const int Notice = 2;
    private const int RosterComplete = 3;
    private const int Create = 4;
    private const int Edit = 5;
    private const int Roster = 6;
    private const int Remove = 7;
    private const int Classes = 8;
    private const int Closer = 9;
    private const int SetText = 10;
    private const int Focus = 11;
    private const int Select = 12;
    private const int Idle = 13;
    private const int InputMode = 14;
    private const int Show = 15;
    private const int Exchange = 16;

    private const int TitleBytes = 22;
    private const int LabelBytes = 8;
    private const int NoticeBytes = 26;
    private const int NameBytes = 18;

    // the data segment's place in the player's DSUN.EXE (paragraph 4356), as PartsData reads it
    private const int DataSegment = 297312;

    // the data segment's texts the case replaces (the profile's TEXTS)
    private static readonly (string Name, int Offset)[] Texts =
    [
        ("inactive_title", 0x1AC1), ("notice", 0x1B5D), ("new_label", 0x1B77), ("add_label", 0x1B7B), ("cancel_label", 0x1B7F), ("full_title", 0x1B86),
        ("full_label", 0x1B9A), ("name_label", 0x1BA7), ("edit_label", 0x1BB1), ("remove_label", 0x1BB6), ("classes_label", 0x1BBB), ("last_title", 0x1BC0),
        ("last_label", 0x1BD5), ("remove_title", 0x1BDA), ("yes_label", 0x1BEF), ("no_label", 0x1BF3),
    ];

    /// <summary>Whether this wave handles a function key.</summary>
    public static bool Supports(string key) => key.StartsWith("portrait1_", StringComparison.Ordinal);

    /// <summary>Calls the product method for a key over the case's typed state, updating the state to the exit state, and returns its value.</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        if (key != "portrait1_callback")
        {
            throw new NotSupportedException(key);
        }
        var calls = new List<int[]>();
        var world = Party();
        var records = world.CombatRecords;
        for (var m = 0; m < 4; m++)
        {
            var character = records.Character(m);
            var combat = records.Combatant(m);
            CombatRecords.SetWord(character, CombatRecords.CharacterExternalId, (int)ReadNumber(s, $"m{m}_id"));
            character[CombatRecords.Race] = checked((byte)ReadNumber(s, $"m{m}_race"));
            character[0x24] = checked((byte)ReadNumber(s, $"m{m}_level"));
            combat[CombatRecords.Status] = checked((byte)ReadNumber(s, $"m{m}_status"));
            Bytes(s, $"m{m}_name").CopyTo(combat[CombatRecords.NameOffset..]);
        }
        var exe = (byte[])DifferentialNext.PlayerExecutable().Clone();
        foreach (var (name, offset) in Texts)
        {
            Bytes(s, name).CopyTo(exe, DataSegment + offset);
        }
        world.InterfaceData = PartsData.FromExecutable(exe);
        world.SceneMode = SceneModes.Suspended;
        world.CombatHost = NoticeHost.Create(text => calls.Add([Notice, .. TextWords(text, NoticeBytes)]));
        world.Inventory.State.SelectedActor = ReadShort(s, "member");
        if (ReadUInt(s, "inventory") != 0)
        {
            SetProperty(world.Screens, nameof(CharacterScreens.Open), CharacterScreen.Inventory);
        }
        world.Registers.SelectedActor = ReadShort(s, "leader");
        world.Engine.Input.CursorSource = ReadShort(s, "cursor");
        var click = ReadShort(s, "click");
        world.Screens.PortraitClickRunning = click != 0;

        var answers = new Queue<short>(ReadWords(s, "menu_answers"));
        var complete = ReadShort(s, "roster_complete") != 0;
        var leaderAnswer = ReadShort(s, "leader_answer");
        var partyMode = ReadShort(s, "mode");
        var dispatcher = new GuiDispatcher(new GuiWindowList(), new GuiKeyTarget());
        var display = Display.Create(() => calls.Add([Exchange, 1]));
        void InputModeSet(int mode)
        {
            // the idle callback is seen by the dispatcher's slot, set just before the input mode
            if (dispatcher.IdleCallback is not null)
            {
                calls.Add([Idle]);
                dispatcher.SetIdleCallback(null);
            }
            calls.Add([InputMode, mode]);
        }
        var screen = new ScreenOpenServices(null!, null!, dispatcher, null!, display, (_, _, _, _) => throw new InvalidDataException("Unexpected window open"),
            _ => throw new InvalidDataException("Unexpected canvas"), InputModeSet, (_, _) => throw new InvalidDataException("Unexpected cursor"),
            () => throw new InvalidDataException("Unexpected backdrop"), _ => throw new InvalidDataException("Unexpected pieces"),
            () => throw new InvalidDataException("Unexpected display enable"), () => throw new InvalidDataException("Unexpected mode button"), () => partyMode);
        Action<short> unexpected = _ => throw new InvalidDataException("Unexpected screen");
        var actions = new HudActions(unexpected, unexpected, slot => calls.Add([Classes, slot]), slot => calls.Add([Create, slot]), slot => calls.Add([Edit, slot]),
            slot => calls.Add([Roster, slot]), () =>
            {
                calls.Add([RosterComplete]);
                return complete;
            }, () => calls.Add([Remove, 0]), () => throw new InvalidDataException("Unexpected bar"), _ => throw new InvalidDataException("Unexpected title"),
            () => throw new InvalidDataException("Unexpected save"), () => throw new InvalidDataException("Unexpected load"),
            () => throw new InvalidDataException("Unexpected options"), () => throw new InvalidDataException("Unexpected stop"),
            () => throw new InvalidDataException("Unexpected levels"), _ => throw new InvalidDataException("Unexpected highlight"),
            () => throw new InvalidDataException("Unexpected memory"), () => throw new InvalidDataException("Unexpected pointer"),
            _ => throw new InvalidDataException("Unexpected statistics"), _ => throw new InvalidDataException("Unexpected spells"),
            _ => throw new InvalidDataException("Unexpected effects"), _ => throw new InvalidDataException("Unexpected inventory"));
        var window = new GuiOpenWindow(new GuiControls([]));
        int RunMenu(int x, int y, string title, int cancel, string?[] labels)
        {
            var record = new List<int> { Menu, x, y, cancel };
            record.AddRange(TextWords(title, TitleBytes));
            foreach (var label in labels)
            {
                record.AddRange(TextWords(label, LabelBytes));
            }
            calls.Add([.. record]);
            return answers.Count > 1 ? answers.Dequeue() : answers.Peek();
        }
        var hud = new HudCallbacks(world, new HudServices(screen, () => window, RunMenu, null!, null!, null!, actions))
        {
            SetEditTextAnswer = (_, control, text) => calls.Add([SetText, control, 0, .. TextWords(Encoding.Latin1.GetString(text), NameBytes)]),
            FocusEditAnswer = (_, control) => calls.Add([Focus, control, 0]),
            ShowWindowAnswer = _ => calls.Add([Show]),
            SelectMemberAnswer = member =>
            {
                calls.Add([Select, member, 0]);
                world.Registers.SelectedActor = leaderAnswer;
            },
        };
        var words = a["message"]!.AsArray().Select(w => checked((ushort)w!.GetValue<long>())).ToArray();
        hud.Portrait(new GuiMessage(words), () => calls.Add([Closer]));

        s["leader"] = world.Registers.SelectedActor;
        s["cursor"] = world.Engine.Input.CursorSource;
        s["click"] = world.Screens.PortraitClickRunning ? click : 0;
        Write(s, calls);
        return 0;
    }

    // the bytes of a text as the trace reads them through its pointer: the letters, the terminator and zeros, two to a word; a missing text (a null pointer) gives zeros
    private static int[] TextWords(string? text, int count)
    {
        var bytes = new byte[count];
        if (text is not null)
        {
            var encoded = Encoding.Latin1.GetBytes(text);
            encoded.AsSpan(0, Math.Min(encoded.Length, count)).CopyTo(bytes);
        }
        return Enumerable.Range(0, count / 2).Select(i => bytes[2 * i] | bytes[2 * i + 1] << 8).ToArray();
    }

    private static void Write(JsonObject s, List<int[]> records)
    {
        if (records.Count > Records)
        {
            throw new InvalidDataException("Trace records overflow");
        }
        var values = new int[1 + Records * Width];
        values[0] = records.Count;
        for (var r = 0; r < records.Count; r++)
        {
            if (records[r].Length > Width)
            {
                throw new InvalidDataException("Trace record too wide");
            }
            for (var i = 0; i < records[r].Length; i++)
            {
                values[1 + r * Width + i] = records[r][i] & 0xFFFF;
            }
        }
        PutNumbers(s, "calls", values);
    }

    // four party members: catalog handles 0..3 are combatants 0..3, with character records 0..3
    private static GameWorld Party()
    {
        var layout = new ObjectLayout(new short[ObjectLayout.Kinds * ObjectLayout.FieldCount], new byte[ObjectLayout.FieldCount], [21, 58, 25, 71, 20]);
        var objects = new ObjectStore(layout, [2, 0, 0, 2, 1, 0, 2, 2, 0, 2, 3, 0],
            new byte[]?[] { new byte[21], new byte[4 * 58], new byte[25], new byte[4 * 71], new byte[20] });
        return new GameWorld(objects, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => throw new InvalidDataException("Unexpected script")));
    }

    private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();

    // the display: its exchange recorded
    private class Display : DispatchProxy
    {
        private Action _present = null!;

        public static IGuiDisplay Create(Action present)
        {
            var proxy = DispatchProxy.Create<IGuiDisplay, Display>();
            ((Display)(object)proxy)._present = present;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != nameof(IGuiDisplay.Present))
            {
                throw new InvalidDataException("Unexpected display call " + method.Name);
            }
            _present();
            return null;
        }
    }

    // the combat host: only its message window (sub_5FCAE) may be used
    private class NoticeHost : DispatchProxy
    {
        private Action<string> _message = null!;

        public static ICombatHost Create(Action<string> message)
        {
            var proxy = DispatchProxy.Create<ICombatHost, NoticeHost>();
            ((NoticeHost)(object)proxy)._message = message;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != nameof(ICombatHost.Message))
            {
                throw new InvalidDataException("Unexpected host call " + method.Name);
            }
            _message((string)args![0]!);
            return null;
        }
    }
}
