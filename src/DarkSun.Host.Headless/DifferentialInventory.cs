using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Host.Headless;

/// <summary>
/// The product-method adapter for the recorded-interface inventory, trade and creation batch (the maintainers' notes (not published),
/// contracts/differential/inventory-creation-v1-23): the inv_ profiles rebuild the owned item, template and panel records from the case's typed state, call the product
/// method and write the exit state back; the creation_ profiles are in <see cref="DifferentialCreation"/>. A canvas, picture or details effect outside the profile's guard throws.
/// </summary>
// orig: the generated-input differential oracle, inventory-creation-v1-23 entries (the panel closers, the condition queries, the object menu, the dice text, the three invalid-picture
// guards, the action window free, the container callback, the null details redraw, the background refresh, the description checksum, the absent shop, the same portrait, the empty
// container cells and the ignored help action); tests: DifferentialPartyTests
internal static class DifferentialInventory
{
    /// <summary>Whether this batch handles a function key.</summary>
    public static bool Supports(string key) => key.StartsWith("inv_", StringComparison.Ordinal);

    private static int N(JsonObject o, string k) => DifferentialNext.N(o, k);

    private static byte[] B(JsonObject o, string k) => DifferentialNext.B(o, k);

    private static int[] V(JsonObject o, string k) => DifferentialNext.V(o, k);

    private static void Put(JsonObject o, string k, IEnumerable<int> v) => DifferentialNext.Put(o, k, v);

    private static GameWorld World(byte kind, byte[] item, byte[] template)
    {
        var layout = new ObjectLayout(new short[ObjectLayout.Kinds * ObjectLayout.FieldCount], new byte[ObjectLayout.FieldCount], [21, 58, 25, 71, 20]);
        return new GameWorld(new ObjectStore(layout, [kind, 0, 0], new byte[]?[] { item, new byte[58], new byte[25], new byte[71], template }),
            new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => throw new InvalidDataException("Unexpected script")));
    }

    /// <summary>Calls the product method for a key over the case's typed state, updating the state to the exit state, and returns the value (0 for void).</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var item = new byte[21];
        var template = new byte[20];
        if (s.ContainsKey("item_head"))
        {
            B(s, "item_head").CopyTo(item, 0);
            BinaryPrimitives.WriteUInt16LittleEndian(item.AsSpan(10), (ushort)N(s, "item_template"));
            B(s, "item_tail").CopyTo(item, 12);
            B(s, "template").CopyTo(template, 0);
        }
        var world = World(a.ContainsKey("kind") ? (byte)N(a, "kind") : (byte)2, item, template);
        var pieces = new PieceBitmaps(new RejectPieces());
        var canvas = new DifferentialParty.RejectCanvas();
        long result = 0;
        switch (key)
        {
            case "inv_close_pack":
            case "inv_close_pouch":
            case "inv_close_panels":
                var records = Enumerable.Range(0, 12).Select(i => new GuiControlRecord(GuiControlTag.Apfm, 0x2bf0 + i, 0, 0, 0, 0, UserData: (uint)s["user" + i]!.GetValue<long>())).ToArray();
                var controls = new GuiControls(records);
                var panels = new ContainerPanels(world, pieces) { Window = controls };
                world.Inventory.State.PackOpen = N(s, "pack") != 0;
                world.Inventory.State.PouchOpen = N(s, "pouch") != 0;
                if (key == "inv_close_pack")
                {
                    panels.ClosePack();
                }
                else if (key == "inv_close_pouch")
                {
                    panels.ClosePouch();
                }
                else
                {
                    panels.CloseBoth();
                }
                if (controls.All.Count != 12 || controls.StateChanged is not null || controls.All.Where((r, i) => r with { UserData = records[i].UserData } != records[i]).Any())
                {
                    throw new InvalidDataException("Unmapped container-control change");
                }
                for (var i = 0; i < 12; i++)
                {
                    s["user" + i] = controls.All[i].UserData;
                }
                s["pack"] = world.Inventory.State.PackOpen ? 1 : 0;
                s["pouch"] = world.Inventory.State.PouchOpen ? 1 : 0;
                break;
            case "inv_condition_nth":
            case "inv_condition_first":
                var bytes = new byte[EffectTable.BlockSize + EffectTable.RecordSize];
                for (var i = 0; i < 8; i++)
                {
                    var p = "e" + i + "_";
                    var row = bytes.AsSpan(i * 10, 10);
                    BinaryPrimitives.WriteInt16LittleEndian(row, (short)N(s, p + "owner"));
                    BinaryPrimitives.WriteInt16LittleEndian(row[2..], (short)N(s, p + "source"));
                    BinaryPrimitives.WriteInt16LittleEndian(row[4..], (short)N(s, p + "parameter"));
                    row[6] = (byte)N(s, p + "kind");
                    B(s, p + "tail").CopyTo(row[7..]);
                }
                var table = new EffectTable(bytes, N(s, "count"));
                var flags = new EffectKindFlags(B(s, "kind_flags"));
                var before = DifferentialGui.OwnedSnapshot(table);
                result = key == "inv_condition_nth" ? ConditionList.Nth(table, flags, 0, (short)N(a, "place"), N(a, "only_clear") != 0) : ConditionList.First(table, flags, 0);
                if (before != DifferentialGui.OwnedSnapshot(table))
                {
                    throw new InvalidDataException("Condition lookup changed effect records");
                }
                break;
            case "inv_object_menu":
                var actors = world.Actors.Records.ToArray();
                BinaryPrimitives.WriteUInt16LittleEndian(actors.AsSpan(24), (ushort)N(s, "actor_bitmap"));
                world.Actors.Load(actors);
                world.Actors.SetTemplate(0, (short)N(s, "actor_template"));
                result = world.ObjectMenu.For(0);
                Put(s, "item_head", item.AsSpan(0, 10).ToArray().Select(x => (int)x));
                s["item_template"] = BinaryPrimitives.ReadUInt16LittleEndian(item.AsSpan(10));
                Put(s, "item_tail", item.AsSpan(12, 9).ToArray().Select(x => (int)x));
                Put(s, "template", template.Select(x => (int)x));
                s["actor_bitmap"] = world.Actors.BitmapId(0);
                s["actor_template"] = (ushort)world.Actors.Template(0);
                break;
            case "inv_dice_text":
                var text = DiceText.Format(PartsData.FromExecutable(DifferentialNext.PlayerExecutable()), N(a, "blows"), N(a, "dice"), N(a, "sides"), N(a, "bonus"));
                var output = B(s, "output");
                var encoded = Encoding.Latin1.GetBytes(text);
                if (encoded.Length >= output.Length)
                {
                    throw new InvalidDataException("Dice text escaped allocation");
                }
                encoded.CopyTo(output, 0);
                output[encoded.Length] = 0;
                Put(s, "output", output.Select(x => (int)x));
                break;
            case "inv_piece_load_invalid":
                if (pieces.Load(N(a, "index")) is not null)
                {
                    throw new InvalidDataException("Unexpected picture");
                }
                break;
            case "inv_piece_draw_invalid":
                pieces.Draw(N(a, "index"), N(a, "x"), N(a, "y"), N(a, "frame"));
                break;
            case "inv_piece_centre_invalid":
                pieces.DrawCentred(N(a, "index"), N(a, "x"), N(a, "y"), N(a, "frame"));
                break;
            case "inv_action_free_absent":
                world.ActionWindow.Target = N(s, "target");
                world.ActionWindow.FlushInput = () => DifferentialGui.InvokeQueue("gui_queue_flush_input", s);
                world.ActionWindow.Free();
                s["target"] = (short)world.ActionWindow.Target;
                break;
            case "inv_container_message":
                world.Inventory.State.SixCellState = (short)N(s, "armed");
                world.ContainerWindow.FlushInput = () => DifferentialGui.InvokeQueue("gui_queue_flush_input", s);
                var message = new[] { N(a, "event"), 0 }.Concat(V(a, "message_tail").Skip(1)).Select(x => (short)x).ToArray();
                result = world.ContainerWindow.Callback(message);
                s["armed"] = world.Inventory.State.SixCellState;
                break;
            case "inv_details_redraw_null":
                result = new ItemDetailsPanel(world, new RejectDetails()).Redraw(null);
                break;
            case "inv_background_refresh":
                world.Screens.Refresh = N(s, "refresh") != 0;
                result = new WindowPictures(world, pieces).DrawScreenBackground();
                break;
            case "inv_description_checksum_hit":
                world.HudText.DescriptionSum = (short)N(s, "sum");
                world.HudText.DescriptionWidth = (short)N(s, "width");
                world.HudText.DrawDescription(canvas, N(a, "control"), "");
                s["sum"] = world.HudText.DescriptionSum;
                s["width"] = world.HudText.DescriptionWidth;
                break;
            case "inv_shop_absent":
                new ShopEntry(world).Open(ObjectStore.NoObject);
                break;
            case "inv_portrait_same":
                world.Inventory.State.SelectedActor = (short)N(s, "member");
                world.HudText.SelectPortrait(N(s, "member") + 0x2c24);
                s["member"] = world.Inventory.State.SelectedActor;
                break;
            case "inv_container_empty":
            case "inv_container_button_empty":
                world.Inventory.State.CellMap = V(s, "cell_map").Select(x => (short)x).ToArray();
                var panel = new ContainerPanels(world, pieces);
                if (key == "inv_container_empty")
                {
                    panel.Open(N(a, "cell"));
                }
                else
                {
                    panel.OpenFromControl(new short[] { 0, (short)(N(a, "cell") - 4 + 0x2bd0) });
                }
                Put(s, "cell_map", world.Inventory.State.CellMap.Select(x => (int)x));
                break;
            case "inv_help_ignored":
                world.HudText.Window = canvas;
                world.HudHelp.Hovering = N(s, "hovering") != 0;
                result = world.HudHelp.Callback(new[] { N(a, "event"), N(a, "control"), N(a, "action") }.Concat(V(a, "message_tail")).Select(x => (short)x).ToArray());
                s["hovering"] = world.HudHelp.Hovering ? 1 : 0;
                break;
            default:
                throw new NotSupportedException(key);
        }
        return result;
    }

    private sealed class RejectPieces : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => throw new InvalidDataException("Unexpected bitmap read");
    }

    private sealed class RejectDetails : IItemDetailsHost
    {
        private static InvalidDataException Fail() => new("Unexpected details effect");

        public IPieceBitmap? ItemPicture(int item) => throw Fail();

        public IPieceBitmap? Icon(int id) => throw Fail();

        public string? Description(int id) => throw Fail();

        public void SetMode(int mode) => throw Fail();

        public IWindowCanvas OpenDescriptionWindow(int x, int y) => throw Fail();

        public void SetControlCallback(IWindowCanvas w, int c, int m) => throw Fail();
    }
}

/// <summary>
/// The creation profiles of the recorded-interface inventory/creation batch: the label text (EXE), the twelve bullet fill calls and the alignment restriction over a scratch record.
/// </summary>
// orig: the generated-input differential oracle, creation_labelled / creation_bullets / creation_restrict_alignment entries; tests: DifferentialPartyTests
internal static class DifferentialCreation
{
    /// <summary>Whether this batch handles a function key.</summary>
    public static bool Supports(string key) => key.StartsWith("creation_", StringComparison.Ordinal);

    private static int N(JsonObject o, string k) => DifferentialNext.N(o, k);

    private static byte[] B(JsonObject o, string k) => DifferentialNext.B(o, k);

    private static void Put(JsonObject o, string k, IEnumerable<int> v) => DifferentialNext.Put(o, k, v);

    /// <summary>Calls the product method for a key over the case's typed state, updating the state to the exit state.</summary>
    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        if (key == "creation_bullets")
        {
            var fills = new List<int>();
            CreationSheet.Bullets((short)N(a, "x"), (short)N(a, "y"), (short)N(a, "shadow"), (short)N(s, "ink"), (l, t, r, b, c) => fills.AddRange([l, t, r, b, c]));
            Put(s, "fills", fills);
            return 0;
        }
        if (key == "creation_labelled")
        {
            var label = B(s, "label");
            var zero = Array.IndexOf(label, (byte)0);
            var text = CreationSheet.Labelled(Encoding.Latin1.GetString(label, 0, zero < 0 ? label.Length : zero), N(a, "value"));
            var output = B(s, "output");
            var bytes = Encoding.Latin1.GetBytes(text);
            bytes.CopyTo(output, 0);
            output[bytes.Length] = 0;
            Put(s, "output", output.Select(x => (int)x));
            return 0;
        }
        if (key != "creation_restrict_alignment")
        {
            throw new NotSupportedException(key);
        }
        var world = DifferentialParty.World(new byte[71], new byte[58]);
        var create = new CharacterCreation(world, CreationTables.FromExecutable(DifferentialNext.PlayerExecutable())) { ShiftState = () => N(s, "shift_state") };
        var scratch = create.Scratch;
        B(s, "prefix").CopyTo(scratch, 0);
        scratch[26] = (byte)N(s, "alignment");
        B(s, "abilities").CopyTo(scratch, 27);
        scratch[33] = (byte)N(s, "first_class");
        B(s, "other_classes").CopyTo(scratch, 34);
        B(s, "tail").CopyTo(scratch, 36);
        create.RestrictAlignment(N(a, "step"));
        Put(s, "prefix", scratch.AsSpan(0, 26).ToArray().Select(x => (int)x));
        s["alignment"] = scratch[26];
        Put(s, "abilities", scratch.AsSpan(27, 6).ToArray().Select(x => (int)x));
        s["first_class"] = scratch[33];
        Put(s, "other_classes", scratch.AsSpan(34, 2).ToArray().Select(x => (int)x));
        Put(s, "tail", scratch.AsSpan(36, 35).ToArray().Select(x => (int)x));
        return 0;
    }
}
