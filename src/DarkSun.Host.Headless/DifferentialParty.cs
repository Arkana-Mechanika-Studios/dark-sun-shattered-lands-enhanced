using System.Reflection;
using System.Text.Json.Nodes;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Host.Headless;

/// <summary>
/// The product-method adapter for the recorded-interface party batch (the maintainers' notes (not published), contracts/differential/party-v1-20 and party-class-acceptance):
/// each case rebuilds the owned records the original function reads from the case's typed state, calls the product method, and writes the exit state back. No rule is
/// implemented here and no expected value is read; a canvas or HUD effect outside the profile's guard throws.
/// </summary>
// orig: the generated-input differential oracle, party-v1-20 entries (the action table clear sub_8A..., the hover reset, the prepared-power lookup and dismissal
// and, out-of-play, the class rule, the power listing, the control rectangle, the level gain guard, the first castable level, the
// two draw guards and, the command bar closer and the seven window and button callbacks); tests: DifferentialPartyTests
internal static class DifferentialParty
{
    /// <summary>Whether this batch handles a function key.</summary>
    public static bool Supports(string key) => key.StartsWith("party_", StringComparison.Ordinal);

    private static int N(JsonObject o, string k) => DifferentialNext.N(o, k);

    private static byte[] B(JsonObject o, string k) => DifferentialNext.B(o, k);

    private static int[] V(JsonObject o, string k) => DifferentialNext.V(o, k);

    private static void Put(JsonObject o, string k, IEnumerable<int> v) => DifferentialNext.Put(o, k, v);

    private static readonly (string Name, int Offset, int Count)[] CharacterFields =
    [
        ("character_head", 0, 24), ("race", 24, 1), ("character_25", 25, 1), ("alignment", 26, 1), ("character_middle", 27, 6), ("first_class", 33, 1),
        ("other_classes", 34, 2), ("levels", 36, 3), ("character_tail", 39, 32),
    ];

    private static readonly (string Name, int Offset, int Count)[] CombatFields = [("combat_head", 0, 34), ("abilities", 34, 6), ("combat_tail", 40, 18)];

    private static byte[] Record(JsonObject s, int length, (string Name, int Offset, int Count)[] fields)
    {
        var data = new byte[length];
        foreach (var f in fields.Where(f => s.ContainsKey(f.Name)))
        {
            if (f.Count == 1)
            {
                data[f.Offset] = (byte)N(s, f.Name);
            }
            else
            {
                B(s, f.Name).CopyTo(data, f.Offset);
            }
        }
        return data;
    }

    private static void ReadRecord(JsonObject s, byte[] data, (string Name, int Offset, int Count)[] fields)
    {
        foreach (var f in fields.Where(f => s.ContainsKey(f.Name)))
        {
            if (f.Count == 1)
            {
                s[f.Name] = data[f.Offset];
            }
            else
            {
                Put(s, f.Name, data.AsSpan(f.Offset, f.Count).ToArray().Select(x => (int)x));
            }
        }
    }

    internal static GameWorld World(byte[] character, byte[] combat)
    {
        var layout = new ObjectLayout(new short[ObjectLayout.Kinds * ObjectLayout.FieldCount], new byte[ObjectLayout.FieldCount], [21, 58, 25, 71, 20]);
        var objects = new ObjectStore(layout, [2, 0, 0], new byte[]?[] { new byte[21], combat, new byte[25], character, new byte[20] });
        return new GameWorld(objects, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => throw new InvalidDataException("Unexpected script")));
    }

    /// <summary>Calls the product method for a key over the case's typed state, updating the state to the exit state, and returns the value (0 for void).</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var character = Record(s, 71, CharacterFields);
        var combat = Record(s, 58, CombatFields);
        var world = World(character, combat);
        long answer = 0;
        if (s.ContainsKey("member"))
        {
            world.Inventory.State.SelectedActor = (short)N(s, "member");
        }
        if (s.ContainsKey("power_flags"))
        {
            B(s, "power_flags").CopyTo(world.CombatState.PowerFlags, 0);
        }
        if (s.ContainsKey("effect_count"))
        {
            world.EffectScreen.EffectCount = (short)N(s, "effect_count");
        }
        switch (key)
        {
            case "party_action_clear":
                var table = new PartyActionTable();
                var raw = (byte[])typeof(PartyActionTable).GetField("_bytes", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(table)!;
                B(s, "actions").CopyTo(raw, 0);
                table.Clear(N(a, "slot"));
                Put(s, "actions", raw.Select(x => (int)x));
                break;
            case "party_hover_reset":
                var hover = world.StatisticsHover;
                V(s, "texts").CopyTo(hover.Texts, 0);
                V(s, "items").CopyTo(hover.Items, 0);
                hover.Reset();
                Put(s, "texts", hover.Texts);
                Put(s, "items", hover.Items);
                break;
            case "party_prepared_power":
                answer = world.EffectScreen.PreparedPower(N(a, "index"));
                break;
            case "party_dismiss_prepared":
                world.EffectScreen.Dismiss(1, N(a, "index"));
                break;
            case "party_out_of_play":
                answer = world.SpellScreens.IsOutOfPlay(0) ? 1 : 0;
                break;
            case "party_can_take_class":
                var tables = CreationTables.FromExecutable(DifferentialNext.PlayerExecutable());
                answer = new PartyClassRules(new CharacterRules(world, tables), tables).CanTake(0, N(a, "new_class")) ? 1 : 0;
                break;
            case "party_list_powers":
                var exe = (byte[])DifferentialNext.PlayerExecutable().Clone();
                B(s, "groups").CopyTo(exe, 0x3fb9 * 16 + 0x5400);
                world.LoadExecutableTables(exe);
                var output = V(s, "output").Select(x => (ushort)x).ToArray();
                answer = world.SpellScreens.ListPowers(0, (byte)N(a, "level"), (byte)N(a, "kinds"), N(a, "output_present") != 0 ? output : null);
                Put(s, "output", output.Select(x => (int)x));
                break;
            case "party_control_rectangle":
                var rectangle = V(s, "rectangle");
                var controls = new GuiControls([new GuiControlRecord(GuiControlTag.Apfm, unchecked((ushort)(N(a, "control") + N(a, "base_control"))), 0, 0, 1, 1,
                    StoredRectangle: new GuiRectangle(rectangle[0], rectangle[1], rectangle[2], rectangle[3]))]);
                var before = DifferentialGui.OwnedSnapshot(controls);
                var found = ScreenWindow.ControlRectangle(controls, N(a, "control"), N(a, "base_control"));
                if (before != DifferentialGui.OwnedSnapshot(controls))
                {
                    throw new InvalidDataException("Rectangle lookup mutated controls");
                }
                Put(s, "output", [found.Left, found.Top, found.Right, found.Bottom]);
                break;
            case "party_gain_absent_class":
                var creation = CreationTables.FromExecutable(DifferentialNext.PlayerExecutable());
                var levels = new PartyLevelUp(world, new CharacterRules(world, creation), creation, _ => throw new InvalidDataException("Unexpected spell picker"),
                    _ => throw new InvalidDataException("Unexpected power picker"));
                answer = levels.GainLevel(0, N(a, "new_class")) ? 1 : 0;
                break;
            case "party_first_castable_empty":
                world.CombatAi.Book.PartyUnlimited = N(s, "unlimited") != 0;
                answer = world.SpellScreens.FirstCastableLevel(0, N(a, "kind"), N(a, "start"));
                break;
            case "party_draw_present_guard":
                world.ScreenWindow.DrawPresented((byte)N(a, "mode"), null, N(a, "x"), N(a, "y"), N(a, "frame"));
                break;
            case "party_draw_quiet_guard":
                world.ScreenWindow.DrawQuietly((byte)N(a, "mode"), null, N(a, "x"), N(a, "y"), N(a, "frame"));
                break;
            case "party_command_close_absent":
                // DS:11A4, the active window's pointer, is the main window of the interface (HudText.Window); the identity is only a marker
                world.HudText.Window = s["active_window"]!.GetValue<long>() != 0 ? new RejectCanvas() : null;
                world.CommandBar.IsOpen = N(s, "bar") != 0;
                world.CommandBar.Close();
                s["bar"] = world.CommandBar.IsOpen ? 1 : 0;
                s["active_window"] = world.HudText.Window is null ? 0 : 2147483648L;
                break;
            default:
                answer = InvokeCallback(key, a, s, world);
                break;
        }
        ReadRecord(s, character, CharacterFields);
        ReadRecord(s, combat, CombatFields);
        if (s.ContainsKey("power_flags"))
        {
            Put(s, "power_flags", world.CombatState.PowerFlags.Take(34).Select(x => (int)x));
        }
        if (s.ContainsKey("effect_count"))
        {
            s["effect_count"] = world.EffectScreen.EffectCount;
        }
        return answer;
    }

    // the window callbacks and list buttons on an ignored event: the canvas and the HUD throw on any effect; the input flush is the world's, over the case's queue state
    private static long InvokeCallback(string key, JsonObject a, JsonObject s, GameWorld world)
    {
        var words = key.EndsWith("_window_ignored", StringComparison.Ordinal)
            ? new[] { N(a, "event") }.Concat(V(a, "message_tail")).ToArray()
            : new[] { N(a, "event"), N(a, "control"), N(a, "action") }.Concat(V(a, "message_tail")).ToArray();
        var message = GuiMessage.Of(words);
        var canvas = new RejectCanvas();
        Action flush = () => DifferentialGui.InvokeQueue("gui_queue_flush_input", s);
        if (s.ContainsKey("entries"))
        {
            V(s, "entries").Select(x => (short)x).ToArray().CopyTo(world.SpellScreenState.Entries, 0);
        }
        world.PowerPicker.Window = canvas;
        world.SpellWindow.Window = canvas;
        world.PowerPicker.FlushInput = flush;
        world.SpellPicker.FlushInput = flush;
        world.ClassWindow.FlushInput = flush;
        long answer = key switch
        {
            "party_power_window_ignored" => world.PowerPicker.WindowEvent(message),
            "party_spell_window_ignored" => world.SpellPicker.WindowEvent(message),
            "party_class_window_ignored" => world.ClassWindow.Callback(message),
            "party_effect_window_ignored" => world.EffectScreen.Message(message, new RejectHud(), flush),
            "party_spell_button_ignored" => world.SpellPicker.ButtonEvent(message),
            "party_power_button_ignored" => world.PowerPicker.ButtonEvent(message),
            "party_group_button_ignored" => world.SpellWindow.GroupPictureEvent(message),
            _ => throw new NotSupportedException(key),
        };
        if (s.ContainsKey("entries"))
        {
            Put(s, "entries", world.SpellScreenState.Entries.Take(42).Select(x => (int)x));
        }
        return answer;
    }

    /// <summary>A window canvas for guard profiles that draw nothing: any drawing or pointer call throws, so a profile that unexpectedly draws is caught.</summary>
    internal sealed class RejectCanvas : IWindowCanvas
    {
        private static InvalidDataException Unexpected() => new("Unexpected canvas effect in a guard profile");

        public int Left => 0;

        public int Top => 0;

        public GuiControls Controls { get; } = new([]);

        public GuiColors Colors { get; } = new();

        public int TextColor => 0;

        public int ShadeColor => 0;

        public (int X, int Y) PointerPosition() => throw Unexpected();

        public void SetMode(int mode) => throw Unexpected();

        public void FillRectangle(int l, int t, int r, int b, int c) => throw Unexpected();

        public void FormatText(int x, int y, string f, params object[] a) => throw Unexpected();

        public int TextWidth(string text) => throw Unexpected();

        public void Present(int l, int t, int r, int b) => throw Unexpected();

        public void Redraw() => throw Unexpected();

        public void SetControlText(int c, string t) => throw Unexpected();

        public void SetTextBox(int c, string t) => throw Unexpected();

        public void Refresh() => throw Unexpected();
    }

    private sealed class RejectHud : IHudCallbacks
    {
        public int Main(GuiMessage m, Action? close) => throw new InvalidDataException("Unexpected main callback");

        public int Portrait(GuiMessage m, Action? close) => throw new InvalidDataException("Unexpected portrait callback");

        public int Strip(GuiMessage m, Action? close) => throw new InvalidDataException("Unexpected strip callback");
    }
}
