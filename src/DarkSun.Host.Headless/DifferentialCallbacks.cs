using System.Reflection;
using System.Text.Json.Nodes;
using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Characters;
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
/// Product-method adapter for the callback wave (contracts/differential/callbacks-v1, keys cb1_*): window callbacks and small screen routines of the party,
/// inventory and front-end screens. The original's calls to the routines of other checked parts are answered at the boundary and traced (the module
/// the recorder (not published)); here the product routine runs with recording seams in the same places, its calls are written as trace records
/// (the callee's 1-based position in the profile's list, then the compared words) and its own effects are written back to the state.
/// </summary>
// Checks the cb1_* entries (sub_60B0B exe 0x561CB, sub_65270 exe 0x5AFB0, sub_65290 exe 0x5AFD0, sub_863C9 exe 0x7E539, sub_857B7 exe 0x7D717);
// tests: DifferentialCallbacksTests
internal static class DifferentialCallbacks
{
    private const int Records = 48;
    private const int Width = 16;

    /// <summary>Whether this wave handles a function key.</summary>
    public static bool Supports(string key) => key.StartsWith("cb1_", StringComparison.Ordinal);

    /// <summary>Calls the product method for a key over the case's typed state, updating the state to the exit state, and returns its value.</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var calls = new Calls();
        long result = key[4..] switch
        {
            "popup_restore" => PopupCallbacks.RestoreScreen(),
            "container_picture" => ContainerPicture(s, calls),
            "container_rebuild" => ContainerRebuild(calls),
            "gameover_message" => GameOverMessage(a, s, calls),
            "string_dialog" => StringDialog(a, s, calls),
            "marker_opened" or "marker_opening" => Marker(key[4..] == "marker_opened", a, s, calls),
            "trade_inventory" => TradeInventory(a, s, calls),
            "force_levels" => ForceLevels(calls),
            "details_users" => DetailsUsers(a, s, calls),
            "quick_spells" => QuickSpells(s, calls),
            "create_party" => CreateParty(s, calls),
            "effect_button" => EffectButton(a, s, calls),
            "statistics_item" => StatisticsItem(a, s, calls),
            _ => throw new NotSupportedException(key),
        };
        if (s.ContainsKey("calls"))
        {
            calls.Write(s);
        }
        else if (calls.Count != 0)
        {
            throw new InvalidDataException("Untraced product call");
        }
        return result;
    }

    // the six-cell container window's draw callback: the piece draw (sub_7BC93, callee 1) with its picture, position and frame
    private static long ContainerPicture(JsonObject s, Calls calls)
    {
        var world = DifferentialParty.World(new byte[71], new byte[58]);
        var pictures = new WindowPictures(world, new PieceBitmaps(new RecordingPieces(calls, 1)));
        return pictures.DrawContainerPicture(ReadShort(s, "window_x"), ReadShort(s, "window_y"));
    }

    // the six-cell container's rebuild callback: the rebuild (sub_65B79, callee 1) is seen by its last step, the container's redraw
    private static long ContainerRebuild(Calls calls)
    {
        var world = DifferentialParty.World(new byte[71], new byte[58]);
        // an owner with nothing in it (the combatant at handle 0): the rebuild's gather finds no item, so only its closing redraw shows
        world.Inventory.State.SixCellOwner = 0;
        world.ItemUse.Presentation = Recorder<IItemUsePresentation>.Create(name => name == nameof(IItemUsePresentation.RedrawContainer) ? 1 : 0, calls);
        return new ContainerPanels(world, new PieceBitmaps(new RecordingPieces(calls, 0))).RebuildSixCell();
    }

    // the game-over callback: the window's free (callee 1, its flag), the resume (2), the refresh (3) and the input flush (4)
    private static long GameOverMessage(JsonObject a, JsonObject s, Calls calls)
    {
        var world = DifferentialParty.World(new byte[71], new byte[58]);
        var host = new GameOverRecorder(calls, world);
        var screen = new GameOver(world) { Host = host, FlushInput = () => calls.Add(4) };
        var window = ReadUInt(s, "window");
        SetProperty(screen, nameof(GameOver.IsOpen), window != 0);
        world.SceneMode = SceneModes.Suspended;
        var message = GuiMessage.Of((int)ReadNumber(a, "event"), (int)ReadNumber(a, "control"));
        var result = screen.Callback(message);
        host.Resumed();
        s["window"] = screen.IsOpen ? window : 0;
        return result;
    }

    // the string dialog's callback: the input mode (callee 1), the pass to the handler (2), the edit focus (3), the window's redraw (4), the exchange (5)
    private static long StringDialog(JsonObject a, JsonObject s, Calls calls)
    {
        var words = a["message"]!.AsArray().Select(w => checked((ushort)w!.GetValue<long>())).ToArray();
        var window = new StringDialogRecorder(calls, ReadUInt(s, "handler") != 0);
        var ready = ReadShort(s, "ready");
        var result = new StringDialogCallback(() => ready = 1, window).Handle(new GuiMessage(words));
        s["ready"] = ready;
        return result;
    }

    // the window object's APFM controls (ids MarkerIds, rectangles from the state)
    private static readonly int[] MarkerIds = [0x2BD0, 0x2BD1, 0x2BD2, 0x2BD3];

    // a container marker: the picture load (callee 1, the picture; the answer from the cell picture_answer) and the bitmap draw (2: 1, x, y, 0, the frame)
    private static long Marker(bool opened, JsonObject a, JsonObject s, Calls calls)
    {
        var world = DifferentialParty.World(new byte[71], new byte[58]);
        var records = MarkerIds.Select((id, i) =>
        {
            var r = ReadWords(s, $"c{i}_rect");
            return new GuiControlRecord(GuiControlTag.Apfm, id, r[0], r[1], 0, 0, StoredRectangle: new GuiRectangle(r[0], r[1], r[2], r[3]));
        });
        var source = new LoadingPieces(calls, ReadUInt(s, "picture_answer") != 0);
        var panels = new ContainerPanels(world, new PieceBitmaps(source)) { Window = new GuiControls(records) };
        var container = ReadShort(a, "container");
        if (opened)
        {
            panels.DrawOpenedMarker(container);
        }
        else
        {
            panels.DrawOpeningMarker(container);
        }
        return 0;
    }

    // the trade's opening of a member's inventory: DS:4C27 set, and the opening (callee 1: the member, the secondary owner) seen by the screen it opens
    private static long TradeInventory(JsonObject a, JsonObject s, Calls calls)
    {
        var world = Party();
        var trade = new ItemTrade(world);
        trade.OpenInventory(ReadShort(a, "owner"));
        if (world.Screens.Open == CharacterScreen.Inventory)
        {
            calls.Add(1, world.Inventory.State.SelectedActor, world.Inventory.State.SecondaryOwner);
        }
        if (trade.InventoryFromTrade)
        {
            s["from_trade"] = 1;
        }
        return 0;
    }

    // the forced level-up: the end of the dialogs (callee 1) seen by the text wait it clears, then the advance (2, its flag)
    private static long ForceLevels(Calls calls)
    {
        var world = Party();
        var tables = CreationTables.FromExecutable(DifferentialNext.PlayerExecutable());
        var levels = new PartyLevelUp(world, new CharacterRules(world, tables), tables, _ => throw new InvalidDataException("Unexpected spell picker"),
            _ => throw new InvalidDataException("Unexpected power picker"));
        world.TextWait = true;
        void Ended()
        {
            if (world.TextWait)
            {
                return;
            }
            calls.Add(1);
            world.TextWait = true;
        }
        levels.AdvanceAnswer = force =>
        {
            Ended();
            calls.Add(2, force ? 1 : 0);
        };
        levels.ForceLevels();
        Ended();
        return 0;
    }

    // the item details' list of users: the use button's state (callee 1: the id's two words and the state), the window's texts (2: x, y, colours, the text),
    // the basic filter (3: the item, the flag, the record's offset; answered from filter_answers)
    private static long DetailsUsers(JsonObject a, JsonObject s, Calls calls)
    {
        var world = Party();
        for (var m = 0; m < 4; m++)
        {
            CombatRecords.SetWord(world.CombatRecords.Character(m), CombatRecords.CharacterExternalId, (int)ReadNumber(s, $"m{m}_id"));
            Bytes(s, $"m{m}_name").CopyTo(world.CombatRecords.Combatant(m)[CombatRecords.NameOffset..]);
        }
        var exe = (byte[])DifferentialNext.PlayerExecutable().Clone();
        Bytes(s, "header").CopyTo(exe, DataSegment + 0x3493);
        Bytes(s, "nobody").CopyTo(exe, DataSegment + 0x349F);
        world.InterfaceData = PartsData.FromExecutable(exe);
        var answers = ReadWords(s, "filter_answers");
        var panel = new ItemDetailsPanel(world, Reject<IItemDetailsHost>())
        {
            FilterAnswer = (item, flag, member) =>
            {
                calls.Add(3, item, flag, Characters + 0x47 * member);
                return answers[member];
            },
        };
        var window = new TextWindow(calls);
        return panel.DrawUsers(window.Canvas, ReadShort(a, "item"));
    }

    // the quick-spell panel's redraw: the frame and icon draws (callee 1: 1, x, y, 0, the frame), the ICON read (2: the tag's two words and the id's), the
    // out-of-play test (3: the member) and the psionic permission (4: the member, the index), the last two answered in turn from the case
    private static long QuickSpells(JsonObject s, Calls calls)
    {
        var world = DifferentialParty.World(new byte[71], new byte[58]);
        world.CombatAi.Tables = AiTables.FromExecutable(DifferentialNext.PlayerExecutable());
        var rows = Bytes(s, "rows");
        for (var i = 0; i < rows.Length; i++)
        {
            world.ItemUse.SetMemoryByte(0x4AFD + i, rows[i]);
        }
        Bytes(s, "acted").CopyTo(world.CombatState.Acted, 0);
        world.Registers.Mode = ReadShort(s, "mode");
        world.PartyPresentation = new SlotPresentation(calls, ReadUInt(s, "icon_answer") != 0);
        var records = Enumerable.Range(0, 6).Select(i =>
        {
            var r = ReadWords(s, $"c{i}_rect");
            return new GuiControlRecord(GuiControlTag.Apfm, 0x2BCD + i, r[0], r[1], 0, 0, StoredRectangle: new GuiRectangle(r[0], r[1], r[2], r[3]));
        });
        var outOfPlay = new Queue<short>(ReadWords(s, "out_of_play"));
        var canStart = new Queue<short>(ReadWords(s, "can_start"));
        var panel = new QuickSpellPanel(world)
        {
            Member = ReadShort(s, "member"),
            Controls = new GuiControls(records),
            WindowLeft = ReadShort(s, "window_x"),
            WindowTop = ReadShort(s, "window_y"),
            FramesLoaded = ReadUInt(s, "frames") != 0,
            OutOfPlayAnswer = member =>
            {
                calls.Add(3, member);
                return (outOfPlay.Count > 1 ? outOfPlay.Dequeue() : outOfPlay.Peek()) != 0;
            },
            CanStartAnswer = (member, index) =>
            {
                calls.Add(4, member, index);
                return (canStart.Count > 1 ? canStart.Dequeue() : canStart.Peek()) != 0;
            },
        };
        return panel.Redraw();
    }

    // the new game's preset party: the free-spot search (callee 1), the actor creation (2: template, slot, x, y, z, class, flags) and the four setup steps
    // (3..6: the slot), all answered; the sphere mask the steps leave written back
    private static long CreateParty(JsonObject s, Calls calls)
    {
        var world = Party();
        world.PlaceFollowers = ReadShort(s, "followers") != 0;
        world.Registers.SelectedActor = ReadShort(s, "selected");
        var exe = (byte[])DifferentialNext.PlayerExecutable().Clone();
        Bytes(s, "masks").CopyTo(exe, DataSegment + 0x0DAA);
        var place = new[] { ReadShort(s, "place_x"), ReadShort(s, "place_y") };
        var spot = ReadWords(s, "spot");
        var moves = ReadNumber(s, "spot_moves") != 0;
        var start = new NewGame(world, CreationTables.FromExecutable(exe))
        {
            PartyPlace = () => (place[0], place[1]),
            FreeSpotAnswer = (x, y) =>
            {
                calls.Add(1);
                return moves ? (spot[0], spot[1]) : (x, y);
            },
            CreateAnswer = (template, handle, x, y, z, placementClass, flags) =>
            {
                calls.Add(2, template, handle, x, y, z, placementClass, flags);
                return handle;
            },
        };
        start.Creation.SphereMask = (ushort)ReadShort(s, "sphere");
        start.StepAnswer = (step, slot) => calls.Add(3 + (int)step, slot);
        start.CreateParty();
        s["sphere"] = (short)start.Creation.SphereMask;
        return 0;
    }

    // the effect screen's button callback: the frame draw (callee 1: 1, x, y, 0, the frame), the description line (2: the control, the text's bytes), the
    // prepared power (3: the index; answered), its name (4: the power; answered), the dismissal (5: the mode, the index) and the redraw (6)
    private static long EffectButton(JsonObject a, JsonObject s, Calls calls)
    {
        var world = DifferentialParty.World(new byte[71], new byte[58]);
        var exe = (byte[])DifferentialNext.PlayerExecutable().Clone();
        Bytes(s, "leave_text").CopyTo(exe, DataSegment + 0x1FF0);
        world.InterfaceData = PartsData.FromExecutable(exe);
        world.PartyPresentation = new FramePresentation(calls);
        var records = Enumerable.Range(0, 8).Select(i =>
        {
            var r = ReadWords(s, $"c{i}_rect");
            return new GuiControlRecord(GuiControlTag.Apfm, 0x2BCD + i, r[0], r[1], 0, 0, StoredRectangle: new GuiRectangle(r[0], r[1], r[2], r[3]));
        });
        var kindName = Text(Bytes(s, "kind_name"));
        var powerName = Text(Bytes(s, "power_name"));
        var screen = new EffectScreen(world)
        {
            Window = Recorder<IWindowCanvas>.Wrap(new GuiControls(records), null, ReadShort(s, "window_x"), ReadShort(s, "window_y"), () => calls.Add(6)),
            EffectCount = ReadShort(s, "effects"),
            PreparedCount = ReadShort(s, "prepared"),
            LockedCount = ReadShort(s, "locked"),
            Kinds = Enumerable.Repeat(new EffectKindEntry(kindName, 0), EffectListOperations.MaxKinds).ToArray(),
            PreparedPowerAnswer = index =>
            {
                calls.Add(3, index);
                return ReadShort(s, "prepared_power");
            },
            PowerNameAnswer = power =>
            {
                calls.Add(4, power);
                return powerName;
            },
            DismissAnswer = (mode, index) => calls.Add(5, mode, index),
            DescriptionAnswer = (_, control, text) => calls.Add([2, control, .. TextWords(text, 16)]),
        };
        Bytes(s, "list").CopyTo(screen.List, 0);
        return screen.ButtonCallback(ReadWords(a, "message"));
    }

    // the statistics screen's weapon-line callback: the description line (callee 1: the control, the text's bytes), the details' close (2) and open (3: the
    // item, the corner, the flag), all answered
    private static long StatisticsItem(JsonObject a, JsonObject s, Calls calls)
    {
        var world = Party(Bytes(s, "names"));
        var exe = (byte[])DifferentialNext.PlayerExecutable().Clone();
        Bytes(s, "missile_text").CopyTo(exe, DataSegment + 0x33AA);
        Bytes(s, "hand_text").CopyTo(exe, DataSegment + 0x3398);
        Bytes(s, "leave_text").CopyTo(exe, DataSegment + 0x32A3);
        world.InterfaceData = PartsData.FromExecutable(exe);
        var screens = world.Screens;
        world.Inventory.Presentation = new MessagePresentation(calls);
        var texts = ReadWords(s, "texts");
        var items = ReadWords(s, "items");
        for (var line = 0; line < 3; line++)
        {
            world.StatisticsHover.Texts[line] = texts[line];
            world.Screens.StatisticsItems[line] = items[line];
        }
        SetProperty(screens, nameof(CharacterScreens.Open), CharacterScreen.Statistics);
        screens.DetailsOpen = ReadUInt(s, "details") != 0;
        screens.CloseDetailsAnswer = () => calls.Add(2);
        screens.OpenDetailsAnswer = (item, x, y, flag) => calls.Add(3, item, x, y, flag);
        var records = Enumerable.Range(0, 3).Select(i =>
        {
            var r = ReadWords(s, $"c{i}_rect");
            return new GuiControlRecord(GuiControlTag.Apfm, 0x2BCF + i, r[0], r[1], 0, 0, StoredRectangle: new GuiRectangle(r[0], r[1], r[2], r[3]));
        });
        var message = ReadWords(a, "message");
        screens.StatisticsItem((ushort)message[1], (ushort)message[2], new GuiControls(records));
        return 0;
    }

    // the description line of the inventory's presentation (code 1: the control 0x2C06, the text's bytes)
    private sealed class MessagePresentation(Calls calls) : IInventoryPresentation
    {
        private const int DescriptionControl = 0x2C06;

        public void Message(string text) => calls.Add([1, DescriptionControl, .. TextWords(text, 16)]);

        public void DrawCellFrame(int cell, int frame) => throw new InvalidDataException("Unexpected cell frame");

        public void DrawCellItem(int cell) => throw new InvalidDataException("Unexpected cell item");

        public void DrawPortraits(int actor) => throw new InvalidDataException("Unexpected portraits");
    }

    // a synthetic text of the case (letters, then zeros)
    private static string Text(byte[] bytes) => Encoding.Latin1.GetString(bytes, 0, Array.IndexOf(bytes, (byte)0) is var end and >= 0 ? end : bytes.Length);

    // the bytes of a text as the trace reads them through its pointer: the letters, the terminator and zeros, two to a word
    private static int[] TextWords(string text, int count)
    {
        var bytes = new byte[count];
        var encoded = Encoding.Latin1.GetBytes(text);
        encoded.AsSpan(0, Math.Min(encoded.Length, count)).CopyTo(bytes);
        return Enumerable.Range(0, count / 2).Select(i => bytes[2 * i] | bytes[2 * i + 1] << 8).ToArray();
    }

    // the data segment's place in the player's DSUN.EXE (paragraph 4356), as PartsData reads it
    private const int DataSegment = 297312;

    // the fixture's character records (8000:1000)
    private const int Characters = 0x1000;

    // four party members: catalog handles 0..3 are combatants 0..3, with character records 0..3
    private static GameWorld Party(byte[]? names = null)
    {
        var layout = new ObjectLayout(new short[ObjectLayout.Kinds * ObjectLayout.FieldCount], new byte[ObjectLayout.FieldCount], [21, 58, 25, 71, 20]);
        var objects = new ObjectStore(layout, [2, 0, 0, 2, 1, 0, 2, 2, 0, 2, 3, 0],
            new byte[]?[] { new byte[21], new byte[4 * 58], names ?? new byte[25], new byte[4 * 71], new byte[20] });
        return new GameWorld(objects, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => throw new InvalidDataException("Unexpected script")));
    }

    private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();

    // the calls the product made, as trace records
    private sealed class Calls
    {
        private readonly List<int[]> _records = [];

        public int Count => _records.Count;

        public void Add(params int[] record) => _records.Add(record);

        public void Write(JsonObject s)
        {
            if (_records.Count > Records)
            {
                throw new InvalidDataException("Trace records overflow");
            }
            var values = new int[1 + Records * Width];
            values[0] = _records.Count;
            for (var r = 0; r < _records.Count; r++)
            {
                if (_records[r].Length > Width)
                {
                    throw new InvalidDataException("Trace record too wide");
                }
                for (var i = 0; i < _records[r].Length; i++)
                {
                    values[1 + r * Width + i] = _records[r][i] & 0xFFFF;
                }
            }
            PutNumbers(s, "calls", values);
        }
    }

    // the piece pictures: a read gives a bitmap whose draw is the traced piece draw (picture, x, y, frame); code 0 rejects any read
    private sealed class RecordingPieces(Calls calls, int code) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => code == 0 ? throw new InvalidDataException("Unexpected piece read") : new Piece(calls, code, index);

        private sealed class Piece(Calls calls, int code, int index) : IPieceBitmap
        {
            public int Width(int frame) => throw new InvalidDataException("Unexpected piece width");

            public int Height(int frame) => throw new InvalidDataException("Unexpected piece height");

            public void Draw(int x, int y, int frame) => calls.Add(code, index, x, y, frame);
        }
    }

    // the resume is seen by the scene mode leaving Suspended (the case's world starts suspended), and recorded before the call that follows it
    // the piece pictures of a load answered with a picture or nothing: the load (code 1, the picture) and the draw (2: 1, x, y, 0, the frame)
    private sealed class LoadingPieces(Calls calls, bool loads) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index)
        {
            calls.Add(1, index);
            return loads ? new Piece(calls) : null;
        }

        private sealed class Piece(Calls calls) : IPieceBitmap
        {
            public int Width(int frame) => throw new InvalidDataException("Unexpected piece width");

            public int Height(int frame) => throw new InvalidDataException("Unexpected piece height");

            public void Draw(int x, int y, int frame) => calls.Add(2, 1, x, y, 0, frame);
        }
    }

    // a window whose button state (code 1) and texts (2) are recorded; nothing else of it may be used
    private sealed class TextWindow
    {
        private const int TextBytes = 18;

        public TextWindow(Calls calls)
        {
            var controls = new GuiControls([new GuiControlRecord(GuiControlTag.Button, UseButton, 0, 0, 1, 1)]);
            controls.StateChanged = (id, state) => calls.Add(1, id, 0, state);
            Canvas = Recorder<IWindowCanvas>.Wrap(controls, (text, x, y, foreground, background) =>
            {
                var bytes = new byte[TextBytes];
                var encoded = Encoding.Latin1.GetBytes(text);
                encoded.AsSpan(0, Math.Min(encoded.Length, TextBytes)).CopyTo(bytes);
                var record = new List<int> { 2, x, y, foreground, background };
                for (var i = 0; i < TextBytes; i += 2)
                {
                    record.Add(bytes[i] | bytes[i + 1] << 8);
                }
                calls.Add([.. record]);
            });
        }

        private const int UseButton = 0x3BC9;

        public IWindowCanvas Canvas { get; }
    }

    // the slot frames (code 1: 1, x, y, 0, the frame) and the icons: the ICON read (2: the tag 'ICON', the id, 0) and, when it answers a picture, its draw
    private sealed class SlotPresentation(Calls calls, bool iconLoads) : IPartyPresentation
    {
        private const int IconLow = 0x4349;
        private const int IconHigh = 0x4E4F;

        public void DrawSlotFrame(int x, int y, int frame) => calls.Add(1, 1, x, y, 0, frame);

        public void DrawIcon(int icon, int x, int y)
        {
            calls.Add(2, IconLow, IconHigh, icon & 0xFFFF, icon >> 16);
            if (iconLoads)
            {
                calls.Add(1, 1, x, y, 0, 0);
            }
        }
    }

    // the frame set's draws (code 1: 1, x, y, 0, the frame)
    private sealed class FramePresentation(Calls calls) : IPartyPresentation
    {
        public void DrawBitmap(object? bitmap, int x, int y, int frame, bool present) => calls.Add(1, 1, x, y, 0, frame);
    }

    private sealed class GameOverRecorder(Calls calls, GameWorld world) : IGameOverHost
    {
        private bool _resumed;

        public void Resumed()
        {
            if (!_resumed && world.SceneMode != SceneModes.Suspended)
            {
                _resumed = true;
                calls.Add(2);
            }
        }

        public IGuiMessageSource Messages => throw new InvalidDataException("Unexpected message source");

        public GuiControls OpenWindow() => throw new InvalidDataException("Unexpected window open");

        public void CloseWindow()
        {
            Resumed();
            calls.Add(1, 0);
        }

        public void Present()
        {
            Resumed();
            calls.Add(3);
        }
    }

    private sealed class StringDialogRecorder(Calls calls, bool handler) : IStringDialogWindow
    {
        public bool HasForwardHandler => handler;

        public void SetInputMode(int mode) => calls.Add(1, mode);

        public void Forward(GuiMessage message) => calls.Add([2, .. Enumerable.Range(0, GuiMessage.Words).Select(i => (int)message[i])]);

        public void RedrawEdit(int control) => calls.Add(3, control, 0);

        public void RedrawWindow() => calls.Add(4);

        public void Refresh(int force) => calls.Add(5, force);
    }

    // an interface whose methods are recorded under a code (0: rejected)
    private class Recorder<T> : DispatchProxy where T : class
    {
        private Func<string, int> _code = _ => 0;
        private Calls _calls = null!;

        public static T Create(Func<string, int> code, Calls calls)
        {
            var proxy = DispatchProxy.Create<T, Recorder<T>>();
            var recorder = (Recorder<T>)(object)proxy;
            recorder._code = code;
            recorder._calls = calls;
            return proxy;
        }

        private GuiControls? _controls;
        private Action<string, int, int, int, int>? _text;
        private Action? _redraw;
        private int _left, _top;

        // a window canvas: its controls and corner, its DrawText and Redraw recorded (the default method that formats the text is not used)
        public static T Wrap(GuiControls controls, Action<string, int, int, int, int>? text, int left = 0, int top = 0, Action? redraw = null)
        {
            var proxy = DispatchProxy.Create<T, Recorder<T>>();
            var recorder = (Recorder<T>)(object)proxy;
            recorder._controls = controls;
            recorder._text = text;
            recorder._left = left;
            recorder._top = top;
            recorder._redraw = redraw;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (_controls is not null)
            {
                switch (method!.Name)
                {
                    case "get_Controls":
                        return _controls;
                    case "get_Left":
                        return _left;
                    case "get_Top":
                        return _top;
                    case "Redraw" when _redraw is not null:
                        _redraw();
                        return null;
                    case "DrawText" when _text is not null:
                        _text((string)args![0]!, (int)args[1]!, (int)args[2]!, (int)args[3]!, (int)args[4]!);
                        return null;
                    default:
                        throw new InvalidDataException("Unexpected window call " + method.Name);
                }
            }
            var code = _code(method!.Name);
            if (code == 0)
            {
                throw new InvalidDataException("Unexpected call " + method.Name);
            }
            _calls.Add(code);
            return null;
        }
    }
}
