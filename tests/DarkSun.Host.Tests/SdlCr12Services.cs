using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Persistence;
using DarkSun.Host.Sdl;
using DarkSun.Presentation.Gui.Interface;

namespace DarkSun.Host.Tests;

/// <summary>
/// The recorded sessions' interface services (the recorder (not published) SERVICES, service_extension cr12-native-interface-services.v1) on the wired SDL game: what the recorder's controller
/// called in the original (an opener of a window, or a click that it enqueued as three mouse packets and drained through the GUI poll) is called here on the game's own
/// <see cref="GuiInterface"/>, over the session's stack. The click is the recorder's: the control is looked up in the live active window, the point is the centre of its rectangle in the
/// window's origin, and the move, press and release records go to the input queue (InputQueue.Append, exe 0x3525A) and are polled and dispatched until the queue is empty.
/// </summary>
internal sealed class SdlCr12Services(SdlPlaythroughRig rig)
{
    private const ushort MouseKind = 2;
    private const ushort Moved = 1;
    private const ushort Pressed = 2;
    private const ushort Released = 4;
    private const ushort RightPressed = 8;
    private const ushort RightReleased = 16;
    private const ushort IdleKind = 3;
    private const int PickerPress = 0x20;   // the action word of a picker button's press (the recorder's native-picker-button words)
    // the description window (sub_936D6 exe 0x8C5F6 keeps it in DS:40DF only, never in DS:11A4: native sweeps/windows/cr16-wind15503-w4, active_window absent)
    private const int DescriptionTemplate = 0x3C8F;

    private GuiInterface Ui => (rig.Window.Interface as GuiWorldInterface)?.Interface ?? throw new ScriptUnsupportedException("the game has no interface");

    /// <summary>The picker answers of the event being run, in order (the modal pickers take them where a player clicks).</summary>
    public Queue<(string Picker, int Control)> Responses { get; } = new();

    /// <summary>
    /// Sets the start the original process has after its first load: the preferences record PREF/100 of the stage's CHARSAVE.GFF (the saved characters' file, copied to the saves folder
    /// with the roster) sets the difficulty, the animation mode and the sound settings, as the load does (SavedPreferences, SaveSlots.ReadPreferences). A stage with no such file keeps the defaults.
    /// </summary>
    public void Seed(PlaythroughSession session, JsonObject initialInterfaces)
    {
        // BORROWED FROM THE RECORDING: the original had its music playing (the options window read the playing volume 100); the replay's outputs are silent
        rig.PretendMusicPlays();
        var world = session.Game.World;
        if (Environment.GetEnvironmentVariable("DSUN_CR12_CASTLOG") is { Length: > 0 } log)
        {
            var inner = world.Targeting.Caster!;
            world.Targeting.Caster = new LoggingCaster(inner, log, world);
        }
        if (Environment.GetEnvironmentVariable("DSUN_SAVES") is { Length: > 0 } folder && new SaveMenuDisk(new SaveSlots(folder), null, null, (_, _) => false).ReadPreferences() is { } record)
        {
            SavedPreferences.Apply(world, record, (rig.Window.Interface as GuiWorldInterface)?.Interface.Audio);
        }
    }

    /// <summary>Takes the picker answers over the hidden modal wait: a pending response is the click on that control of the active window, else the session's acknowledgement.</summary>
    public void TakeModalAnswers()
    {
        var seam = (IReplaySeam<Func<GuiMessage>>)rig.Gui;
        var inner = seam.Answer;
        seam.Answer = () =>
        {
            var stack = rig.Gui.Stack;
            // a notice's window (the level gain, the acknowledgement) has no such control: the session takes its acknowledgement as before
            if (Responses.Count == 0 || stack.Windows.Active is not { } window || window.Controls.All.All(c => c.Id != Responses.Peek().Control))
            {
                return inner!();
            }
            var (_, control) = Responses.Dequeue();
            var record = window.Controls.All.First(c => c.Id == control);
            var rectangle = record.Rectangle;
            var x = window.X + (rectangle.Left + rectangle.Right + 1) / 2;
            var y = window.Y + (rectangle.Top + rectangle.Bottom + 1) / 2;
            // orig: the native picker-button response: the click on the control, which the modal poll reads from the queue and hands to the control's handler (action 0x20)
            Enqueue(x, y);
            var message = default(GuiMessage);
            for (var pass = 0; pass < 16 && !stack.Input.IsEmpty; pass++)
            {
                stack.Poll.Poll(window, out message);
                if (message[0] != IdleKind)
                {
                    break;
                }
            }
            return message;
        };
    }

    /// <summary>Runs one recorded-session service event; false when the vocabulary is the playthrough's.</summary>
    public bool Run(PlaythroughSession session, PlaythroughEvent e)
    {
        var a = e.Arguments;
        LoggingCaster.Current = e.Id;
        Responses.Clear();
        foreach (var response in e.UiResponses ?? [])
        {
            Responses.Enqueue(response);
        }
        // the free memory the recorder answered inside sub_5F6F0 for this event only (cr16_free_memory), else the host's own
        var ui = (rig.Window.Interface as GuiWorldInterface)?.Interface;
        if (ui is not null)
        {
            ui.PopupFreeMemory = e.FreeMemory is { } free ? () => free : null;
        }
        try
        {
            return RunService(session, e, a);
        }
        finally
        {
            if (ui is not null)
            {
                ui.PopupFreeMemory = null;
            }
        }
    }

    private bool RunService(PlaythroughSession session, PlaythroughEvent e, int[] a)
    {
        switch (e.Service)
        {
            case "cr15_scene":
                // orig: Movie.Run sub_98640 exe 0x91D10 (the scene id: low word, high word) inside the CINE lifecycle the recorder keeps as auxiliary native calls (StoryScenes.Play)
                if (!PlayScene((uint)(ushort)a[0] | (uint)(ushort)a[1] << 16))
                {
                    throw new ScriptUnsupportedException($"Movie.Run did not finish scene {(uint)(ushort)a[0] | (uint)(ushort)a[1] << 16}");
                }
                return true;
            case "options_open":
                // orig: sub_870F0 exe 0x7F3D0
                Ui.OpenOptions();
                return true;
            case "spell_open":
                // orig: sub_8F535 exe 0x88015 (the party slot; the pools are the world's own)
                Ui.OpenSpellScreen((short)a[0]);
                return true;
            case "ui_click":
                Click(a[0]);
                return true;
            case "ui_right_click":
                // the move, the right press and the right release at the control's centre (cr12_interfaces: masks 1, 8, 16)
                Click(a[0], RightPressed, RightReleased);
                return true;
            case "ui_key":
                // orig: the keyboard producer's record (type 1, ten bytes: the BIOS key word) appended to the input queue (exe 0x3525A), polled and dispatched; here the SDL window's
                // own path for a key press (WorldWindow.KeyWordPressed: the queue, the stack's poll, the interface, the host's screen and world keys), so the host's hot keys are what is compared
                rig.Window.KeyWordPressed((ushort)a[0]);
                return true;
            // The recorded sessions' window stages (the recorder (not published) WINDOWS): the routine that opens the window in play, on the game's own interface
            case "cr16_window_bar":
                // orig: sub_6B757 exe 0x61AF7 (the command bar, WIND 10500)
                Ui.OpenCommandBar();
                return true;
            case "cr16_window_action":
                // orig: sub_68C10 exe 0x5ECD0 (object handle, x, y): the object action menu, WIND 15500 for an item and WIND 3020 for a creature
                Ui.OpenActionMenu((short)a[0], (short)a[1], (short)a[2]);
                return true;
            case "cr16_window_description":
                // orig: sub_936D6 exe 0x8C5F6 (the counter): the description window WIND 15503
                session.Game.World.ItemUse.Presentation.DescribeItem((ushort)a[0]);
                return true;
            case "cr16_window_quick_spells":
                // orig: sub_5FFBC exe 0x5567C (the party slot): the quick-spell window WIND 14002 runs its own poll loop until a control closes it; the event's response
                // ("window", the close control) is the click the modal answers take there (TakeModalAnswers)
                Ui.OpenQuickSpells((short)a[0]);
                return true;
            case "cr16_window_class":
                // orig: sub_8DE77 exe 0x866C7 (the party slot): the class selection window WIND 17502, run until its close control 0x4396 (the event's "window" response)
                Ui.OpenClasses((short)a[0]);
                return true;
            case "award_experience":
                // orig: character_award_experience sub_74BA7 exe 0x6B817 (party actor, points), which ends with the party panel's refresh 4312:0057 when the mode word 377E:0019 is 0;
                // that refresh is the post-combat one that gives the levels the experience has reached (PartyLevelUp.Advance), the pickers of which take the event's responses
                session.Game.World.AwardExperience(a[0], (short)a[1]);
                if (session.Game.World.Registers.Mode == 0)
                {
                    session.Game.World.LevelUp.Advance(false);
                }
                return true;
            case "statistics_auto":
                // orig: sub_916D2 exe 0x8A492 (the character and combat records of the party actor, the actor)
                Ui.OpenCharacterScreen(CharacterScreen.Statistics, (short)a[0]);
                return true;
            case "inventory_open":
                // orig: sub_7536B exe 0x6C1AB (party actor, counterpart; 9999 = none): the window of the stack over the Core state
                rig.Window.Screens!.Characters.OpenInventory((short)a[0], (short)a[1]);
                return true;
            case "inventory_close":
                // orig: sub_75780 exe 0x6C5C0
                rig.Window.Screens!.Characters.Close();
                return true;
            case "six_cell_open":
                // orig: sub_6529C exe 0x5AFDC (the container's owner): the six cells of a chest
                rig.Window.Screens!.OpenContainer((short)a[0]);
                return true;
            case "six_cell_close":
                // orig: sub_65E7D exe 0x5BBBD
                session.Game.World.Containers.Close();
                _ = rig.Window.Screens!.Active;
                return true;
            case "details_open":
                // orig: sub_91FC0 exe 0x8AEE0 (item, x, y, use flag)
                session.Game.World.ItemUse.OpenDetails(a[0], a[1], a[2], a[3]);
                return true;
            case "details_close":
                // orig: sub_92316 exe 0x8B236 (the details window's closer, which also frees the description window in DS:40DF)
                session.Game.World.ItemUse.CloseDetails();
                return true;
            case "details_message":
                // orig: sub_92390 exe 0x8B2B0 (the details window's callback: twelve words)
                session.Game.World.ItemUse.DetailsCallback([.. a.Select(w => (short)w)]);
                return true;
            case "roster_remove":
                // orig: sub_5F38C exe 0x5487C (flag 0: the slot is the selected actor of the party screens)
                (Ui.Roster ?? throw new ScriptUnsupportedException("the interface has no roster")).Removal.Remove(a[0] != 0);
                return true;
            case "roster_open":
                // orig: sub_5E7C7 exe 0x53CB7 (slot)
                Ui.OpenRoster(a[0]);
                return true;
            case "roster_message":
                // orig: sub_5EA68 exe 0x53F58 (the roster window's handler, twelve words)
                (Ui.Roster ?? throw new ScriptUnsupportedException("the interface has no roster")).Window.Handle(new GuiMessage([.. a.Select(w => (ushort)w)]));
                return true;
            case "world_click":
                // orig: enqueue_at: the move, press and release records at the screen point, polled and dispatched to the scene (the world's left click, exe 0x1B348)
                var before = session.Game.World.CombatState.DeathCount;
                rig.Window.SceneClickAt(a[0], a[1]);
                if (Environment.GetEnvironmentVariable("DSUN_CR12_CASTLOG") is { Length: > 0 } log3)
                {
                    var w3 = session.Game.World;
                    File.AppendAllText(log3, $"[{e.Id}] click mode {w3.Registers.Mode} deaths {before}->{w3.CombatState.DeathCount} inputmode {w3.Engine.Input.UpdateMode}" + Environment.NewLine);
                }
                Drain();
                return true;
            case "world_right_click":
                // orig: the move, right press and right release records at the screen point, polled and dispatched to the scene (the right button sub_25A37: the input mode steps)
                rig.Window.SceneRightClickAt(a[0], a[1]);
                Drain();
                return true;
            case "target_preview":
                // orig: sub_8B8CB exe 0x8404B (x, y, 1): one frame of the targeting at the point (cursor cell and legality)
                // the screen point as the host's frame tracks it: the map pixel under it (WorldWindow.TrackTargeting)
                var view = session.Game.World.Engine.View;
                session.Game.World.Targeting.Update(a[0] + view.X, a[1] + view.Y);
                if (Environment.GetEnvironmentVariable("DSUN_CR12_CASTLOG") is { Length: > 0 } log2)
                {
                    var w2 = session.Game.World;
                    int px = a[0] + view.X, py = a[1] + view.Y, sx = px, sy = py;
                    var code = w2.Targeting.Geometry?.Legality(w2.Targeting.State.Caster, w2.Targeting.State.Power, ref px, ref py, ref sx, ref sy);
                    File.AppendAllText(log2, $"[{e.Id}] preview ({a[0]},{a[1]}) view ({view.X},{view.Y}) hit {w2.CombatInput.HitTest(a[0], a[1])} legality {code} legal {w2.Targeting.State.CursorLegal} caster {w2.Targeting.State.Caster} power {w2.Targeting.State.Power}" + Environment.NewLine);
                }
                return true;
            default:
                return false;
        }
    }

    private SdlStoryScenesHost? _scenes;

    /// <summary>Whether the last scene of a controlled entry played to its end (Movie.Run returned 1).</summary>
    public bool LastScenePlayed { get; private set; }

    /// <summary>The scene of a recorded-session controlled entry through the story-scenes host over the game's own stack (hidden, on the manual clock): screen mode, CINE.GFF, Movie.Run, file and player closed, mode left.</summary>
    /// <remarks>The result of Movie.Run (1 played, else an error code in Movie.LastError) is the event's own outcome: a scene that stops is noted, not thrown, as in the game.</remarks>
    public bool PlayScene(uint scene)
    {
        var folder = DarkSun.Content.GameDirectory.Locate() ?? throw new ScriptUnsupportedException("the game folder is not at hand");
        _scenes ??= SdlStoryScenesHost.Create(rig.Gui.Stack, rig.Gui.Dac, rig.Session.Cycles, new ManualMovieShell(), folder, rig.Session.Sound?.Engine, _ => { }, true);
        // the lifecycle is the core's (StoryScenes.Play: the world's scene torn down, the file, Movie.Run, the pages, the player, the mode left and the scene opened again)
        var played = rig.Play.PlayScene(scene, _scenes);
        LastScenePlayed = played;
        return played;
    }

    // orig: cr12_interfaces.py enqueue_click: find_control in the live active window (exe 0x2ABAE), the centre of the rectangle in the window's origin, the move, press and release
    // records appended to the input queue (exe 0x3525A); then up to sixteen polls (exe 0x2B075) each followed by the dispatch (exe 0x2AE17) unless the record was an idle one
    private void Click(int control, ushort press = Pressed, ushort release = Released)
    {
        var stack = rig.Gui.Stack;
        var window = stack.Windows.Active ?? throw new ScriptUnsupportedException("UI click needs the live active window");
        // the recorder clicks in the main active window DS:11A4, which an item's details window (a child) does not replace: a control the active window
        // lacks is looked up in the open windows from the last opened down (the inventory beneath the details)
        if (window.Controls.All.All(c => c.Id != control) && Enumerable.Reverse(stack.Windows.Windows).FirstOrDefault(w => w.Controls.All.Any(c => c.Id == control)) is { } beneath)
        {
            window = beneath;
        }
        var record = window.Controls.All.FirstOrDefault(c => c.Id == control) ?? throw new ScriptUnsupportedException($"control {control} is not in the active window (its controls: {string.Join(", ", window.Controls.All.Select(c => c.Id))})");
        // orig: cr12_interfaces.control_geometry: a button whose status word (+0x58) holds 2 or 4 (button_set_state 1), or an APFM control without 0x20, is not hittable
        var inactive = record.Tag == GuiControlTag.Apfm ? (record.Status & 0x20) == 0 : (record.Status & 6) != 0;
        var rectangle = record.Rectangle;
        if (inactive || rectangle.Right <= rectangle.Left || rectangle.Bottom <= rectangle.Top)
        {
            throw new ScriptUnsupportedException($"control {control} is not enabled and hittable");
        }
        ClickAt(window.X + (rectangle.Left + rectangle.Right + 1) / 2, window.Y + (rectangle.Top + rectangle.Bottom + 1) / 2, press, release);
    }

    private void ClickAt(int x, int y, ushort press = Pressed, ushort release = Released)
    {
        Enqueue(x, y, press, release);
        Drain();
    }

    // the move, press and release records of a click at a screen point, appended to the input queue (exe 0x3525A)
    private void Enqueue(int x, int y, ushort press = Pressed, ushort release = Released)
    {
        var stack = rig.Gui.Stack;
        foreach (var condition in new[] { Moved, press, release })
        {
            var bytes = new byte[SdlInput.MouseRecordSize];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, MouseKind);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), SdlInput.MouseRecordSize);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), (ushort)x);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), (ushort)y);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), condition);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), condition);
            if (stack.Input.Append(bytes) != 0)
            {
                throw new ScriptUnsupportedException("the input queue refused the click");
            }
        }
    }

    // up to sixteen polls (exe 0x2B075) each followed by the dispatch (exe 0x2AE17) unless the record was an idle one
    private void Drain()
    {
        var stack = rig.Gui.Stack;
        for (var pass = 0; pass < 16 && !stack.Input.IsEmpty; pass++)
        {
            stack.Poll.Poll(null, out var message);
            if (message[0] != IdleKind)
            {
                stack.Dispatcher.DispatchAndPresent(message, stack.Display);
            }
        }
        if (!stack.Input.IsEmpty)
        {
            throw new ScriptUnsupportedException("GUI input drain bound");
        }
    }

    /// <summary>The dsun.cr12-party-interfaces.v1 state of the game (the recorder (not published) project).</summary>
    public JsonObject Interfaces(PlaythroughSession session, JsonObject state)
    {
        var ui = Ui;
        var world = session.Game.World;
        var stack = rig.Gui.Stack;
        // the window pointer DS:11A4 (the window the GUI manager last made current) is the stack's active window; the headless projection knows only the screens it models.
        // The script's text and menu windows (WIND 3007 / 3008) never write DS:11A4: with GPL 159's menu open the original's pointer stays null
        // (cr16-gpl159-all1, all four events)
        // the actor records DS:119C / 11A0 stay set once a screen made an actor active
        if (world.Screens.ActiveActor >= 0 && state["inventory"]?["pointers"] is JsonObject records)
        {
            records["active_character"]!["present"] = true;
            records["active_combat"]!["present"] = true;
        }
        if (stack.Windows.Active is { } activeWindow && !ReferenceEquals(activeWindow, ui.Roster?.GuiWindow)
            && activeWindow.Id is not (DarkSun.Presentation.Gui.GuiTextWindow.TextTemplate or DarkSun.Presentation.Gui.GuiTextWindow.MenuTemplate or DescriptionTemplate) && state["inventory"]?["pointers"]?["active_window"] is JsonObject pointer)
        {
            pointer["present"] = true;
        }
        bool Open(DarkSun.Core.Frontend.GuiOpenWindow? w) => w is not null && stack.Windows.Windows.Contains(w);
        JsonArray Bytes(IEnumerable<byte> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create((int)v)!)]);
        JsonArray Words(IEnumerable<short> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create((int)(ushort)v)!)]);
        var (spells, psionics, spheres, counters) = world.Spells.Save();
        var screen = world.SpellScreenState;
        var audio = ui.Audio;
        var inventory = world.Inventory.State;
        JsonArray Rows(byte[] all, int size) => new([.. Enumerable.Range(0, SpellMemory.Members).Select(i => (JsonNode)Bytes(all.Skip(i * size).Take(size)))]);
        return new JsonObject
        {
            ["schema"] = PlaythroughRequest.Cr12InterfacesExtension,
            ["windows"] = new JsonObject
            {
                ["automap"] = world.Automap.IsOpen,
                ["details"] = world.Screens.DetailsOpen || world.ItemUse.DetailsWindowHeld,
                ["inventory"] = world.Screens.Open == CharacterScreen.Inventory,
                ["options"] = Open(ui.OptionsWindow),
                ["picker"] = false,
                ["roster"] = Open(ui.Roster?.GuiWindow),
                ["six_cell"] = world.Containers.IsOpen,
                ["spell_screen"] = Open(ui.SpellWindow),
                ["statistics"] = world.Screens.Open == CharacterScreen.Statistics,
            },
            ["selected_member"] = inventory.SelectedActor,
            ["character_dialog"] = inventory.CharacterDialog,
            ["targeting"] = new JsonObject { ["accepted"] = world.Targeting.State.CursorLegal ? 1 : 0, ["descriptor_present"] = world.Targeting.State.RecordOffset != 0 },
            ["options"] = new JsonObject
            {
                ["music"] = audio.MusicSetting,
                ["effects"] = audio.SoundSetting,
                ["animations"] = world.CombatState.AnimationMode,
                ["difficulty"] = world.Difficulty,
                ["music_volume"] = audio.Volume,
                ["effects_volume"] = audio.EffectsVolume,
            },
            ["picker"] = new JsonObject
            {
                ["level_or_picks"] = (int)world.HudText.LevelOrPicks,
                ["spell_choices"] = Words(world.SpellPicker.Spells.Take(20)),
                ["power_choices"] = Words(screen.Entries.Take(35)),
                ["power_groups"] = Bytes(screen.PowerGroup),
            },
            ["spell_screen"] = new JsonObject
            {
                ["kinds"] = Bytes(screen.Kind),
                ["priest_levels"] = Bytes(screen.PriestLevel),
                ["wizard_levels"] = Bytes(screen.WizardLevel),
                ["listed"] = screen.Listed,
                ["entries"] = Words(screen.Entries),
                ["rest_counters"] = Rows(counters, 30),
            },
            ["roster"] = new JsonObject
            {
                ["mode"] = ui.Roster?.Roster.Mode ?? 1, ["page"] = 0, ["count"] = ui.Roster?.Roster.Count ?? 0, ["selected_row"] = ui.Roster?.Roster.Selected ?? 0, ["scroll"] = ui.Roster?.Roster.Top ?? 0,
            },
            ["spell_bytes"] = Rows(spells, SpellMemory.Spells),
            ["psionic_bytes"] = Rows(psionics, SpellMemory.Psionics),
            ["sphere_bytes"] = Rows(spheres, SpellMemory.SphereRow),
        };
    }
}

/// <summary>A diagnostic: the casts the targeting makes, with the descriptor and the result, appended to a file.</summary>
internal sealed class LoggingCaster(ICastService inner, string path, DarkSun.Core.World.GameWorld world) : ICastService
{
    public static string Current = "";

    public bool Cast(DarkSun.Core.World.Combat.Targeting.TargetingSession d)
    {
        var text = $"[{Current}] cast caster {d.Caster} target {d.Target} power {d.Power} level {d.Level} aux {d.Aux} aux2 {d.Aux2} cell ({d.X},{d.Y}) second ({d.SecondX},{d.SecondY})";
        string lists = "";
        try
        {
            var w = world;
            var src = w.CombatRecords.CombatantOf(d.Caster)[CombatRecords.Allegiance];
            var mask = w.Targeting.AllegianceMask((short)d.Power, (byte)(src & 7));
            lists = $" allegiance {src} mask {mask:X} targets [{string.Join(",", ((System.Collections.IEnumerable)typeof(DarkSun.Core.World.Powers.PowerEngine).GetMethod("TargetList", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(w.Powers, [(short)d.Caster, (short)d.Power, (short)d.X, (short)d.Y, mask, false])!).Cast<object>())}] level(table) {((ExecutablePowerTable)w.PowerTable!).Level(d.Caster, d.Power)} visualSel {(sbyte)w.PowerTable!.Record(d.Power)[0x17]}";
        }
        catch (Exception x) { lists = " error " + x.Message; }
        if (d.Power >= 138)
        {
            var i = d.Power - 138;
            lists += $" psionic canStart {world.Psionics.CanStart(d.Caster, i)} knows {world.Psionics.Knows(d.Caster, i)} points {DarkSun.Core.World.Combat.CombatRecords.Word(world.CombatRecords.CombatantOf(d.Caster), DarkSun.Core.World.Combat.CombatRecords.PsionicPoints)} cost {world.CombatAi.Tables.SpecialCost(i)} flags {world.CombatState.PowerFlags[d.Caster * 34 + i]}";
        }
        text += lists;
        var result = inner.Cast(d);
        File.AppendAllText(path, text + " -> " + result + " roll " + world.Powers.PsionicRoll + " points-after " + DarkSun.Core.World.Combat.CombatRecords.Word(world.CombatRecords.CombatantOf(d.Caster), DarkSun.Core.World.Combat.CombatRecords.PsionicPoints) + " random " + world.Random.State + Environment.NewLine);
        return result;
    }
}
