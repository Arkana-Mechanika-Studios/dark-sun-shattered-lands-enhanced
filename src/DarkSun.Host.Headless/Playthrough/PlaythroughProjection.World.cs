using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Nodes;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;

namespace DarkSun.Host.Headless.Playthrough;

// The world part of the playthrough projection (part "pworld"): the families of the original's travel.project that describe the world.
internal static partial class PlaythroughProjection
{
    internal static readonly string[] WorldFamilies =
    [
        "active_order_head", "actors", "actors_enabled", "animation_enabled", "animation_pending", "camera", "catalog", "catalog_counts",
        "current_actor", "cursor_mode", "encounter_last_id", "formation_direction", "formation_offsets", "free_lists", "game_time", "input_actor",
        "map_flags", "mode", "orders", "other", "party_guest_handle", "party_guest_joined", "paths", "random_state", "region", "region_session",
        "rolling_cursor", "rolling_time", "scheduler_enabled", "selected", "triggers", "visible", "visible_count", "vm", "world_enabled",
    ];

    // the triggers' list heads in the order of their words in segment 377E (offsets 5, 7, ... 23)
    private static readonly TriggerList[] TriggerLists =
        [TriggerList.MoveTile, TriggerList.DoorTile, TriggerList.MoveBox, TriggerList.DoorBox, TriggerList.Use, TriggerList.Talk,
         TriggerList.Attack, TriggerList.Look, TriggerList.DoorAction, TriggerList.UseWith];

    private static JsonNode N(long value) => JsonValue.Create(value);

    private static JsonArray Ints(IEnumerable<long> values) => new([.. values.Select(N)]);

    private static void ProjectWorld(PlayedGame game, JsonObject state, List<string> unmodelled)
    {
        var world = game.World;
        var registers = world.Registers;
        var animations = world.Engine.Animations;
        var lists = world.Resolver.FreeLists;
        var visible = world.Resolver.Visible;
        // orig: world_step.project (the recorder (not published)), travel.project, playthrough.project
        state["region"] = world.Region;
        state["world_enabled"] = world.WorldEnabled ? 1 : 0;
        state["mode"] = registers.Mode;
        state["selected"] = registers.SelectedActor;
        state["current_actor"] = world.Engine.Input.CursorSource;
        state["other"] = registers.EventActor;
        state["random_state"] = world.Random.State;
        state["game_time"] = registers.Time;
        state["cursor_mode"] = world.Engine.Input.UpdateMode;
        state["input_actor"] = (short)world.CombatState.TurnActor;
        state["party_guest_joined"] = world.Objects.Party.GuestJoined ? 1 : 0;
        state["party_guest_handle"] = world.Objects.Party.GuestHandle;
        state["formation_direction"] = world.PathService.SelectedDirection;
        state["formation_offsets"] = Ints(ActorUpdatePass.FormationOffsets.Select(b => (long)b));
        state["rolling_cursor"] = (ushort)game.Update.Pass.Cursor;
        state["rolling_time"] = game.Update.Pass.LastSync;
        state["camera"] = Ints([world.Engine.View.X, world.Engine.View.Y]);
        state["active_order_head"] = world.Orders.Head;
        state["free_lists"] = Ints([lists.Head(CatalogList.OrderSlots), lists.Head(CatalogList.Reserved), lists.Head(CatalogList.Actors), (short)world.Objects.FreeItemRecord]);
        state["catalog_counts"] = Ints([lists.Count(CatalogList.Reserved), lists.Count(CatalogList.Actors)]);
        state["visible_count"] = (ushort)visible.Count;
        state["actors_enabled"] = animations.CommandsEnabled ? 1 : 0;
        state["animation_enabled"] = animations.ResourcesEnabled ? 1 : 0;
        state["animation_pending"] = game.Update.TickPending ? 1 : 0;
        state["scheduler_enabled"] = world.Time.Queue.Enabled ? 1 : 0;
        if (world.Encounters is { } encounters)
        {
            state["encounter_last_id"] = encounters.LastId;
        }
        else
        {
            unmodelled.Add("encounter_last_id");
        }

        var catalog = world.Objects.Catalog;
        var catalogRows = new JsonArray();
        for (var handle = 0; handle < world.Objects.Count; handle++)
        {
            catalogRows.Add(new JsonObject
            {
                ["index"] = handle, ["kind"] = catalog[handle * 3], ["pool_index"] = BinaryPrimitives.ReadInt16LittleEndian(catalog[(handle * 3 + 1)..]),
            });
        }
        state["catalog"] = catalogRows;

        var actorRows = new JsonArray();
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            var row = new JsonObject { ["index"] = actor };
            var record = world.Actors.Records[(actor * ActorTable.RecordSize)..];
            foreach (var (field, (offset, width, signed)) in WorldFieldTables.ActorFields)
            {
                row[field] = WorldFieldTables.Read(record[offset..], width, signed);
            }
            actorRows.Add(row);
        }
        state["actors"] = actorRows;

        var orderRows = new JsonArray();
        var pathRows = new JsonArray();
        for (var slot = 0; slot < OrderTable.Slots; slot++)
        {
            var row = new JsonObject { ["index"] = slot };
            var record = world.Orders.Records[(slot * OrderTable.RecordSize)..];
            foreach (var (field, offset, width, signed) in WorldFieldTables.CanonicalOrderFields)
            {
                row[field] = WorldFieldTables.Read(record[offset..], width, signed);
            }
            orderRows.Add(row);
            var path = world.Paths.Records.Slice(slot * PathTable.RecordSize, PathTable.RecordSize);
            pathRows.Add(new JsonObject
            {
                ["index"] = slot, ["steps"] = Ints(path[..16].ToArray().Select(b => (long)(sbyte)b)), ["cursor"] = path[16], ["direction"] = (sbyte)path[17],
                ["tail"] = Ints(path[18..28].ToArray().Select(b => (long)b)),
            });
        }
        state["orders"] = orderRows;
        state["paths"] = pathRows;

        // the visible list up to and including its first record without the in-use flag (world_step.project)
        var visibleRows = new JsonArray();
        for (var index = 0; index < VisibleObjects.Capacity + 1; index++)
        {
            var v = visible.Get(index);
            visibleRows.Add(new JsonObject { ["index"] = index, ["x"] = v.X, ["y"] = v.Y, ["z"] = v.Z, ["flags"] = v.Flags, ["actor"] = v.Owner });
            if ((v.Flags & VisibleObjects.InUse) == 0)
            {
                break;
            }
        }
        state["visible"] = visibleRows;

        state["region_session"] = new JsonObject
        {
            ["region"] = world.Region, ["scene_mode"] = world.SceneMode, ["scene_repair"] = world.PlaceFollowers ? 1 : 0, ["world_enabled"] = world.WorldEnabled ? 1 : 0,
        };
        state["triggers"] = ProjectTriggers(world.Triggers);
        state["vm"] = ProjectVm(game);

        // the row-major indices of the map bytes carrying bits 64 and 128
        var flags = new JsonObject();
        foreach (var mask in new[] { 64, 128 })
        {
            var tiles = new JsonArray();
            if (world.Map is { } map)
            {
                for (var i = 0; i < RegionGrid.Cells; i++)
                {
                    if ((map.Bytes[i] & mask) != 0)
                    {
                        tiles.Add(i);
                    }
                }
            }
            flags[mask.ToString(CultureInfo.InvariantCulture)] = tiles;
        }
        state["map_flags"] = flags;
    }

    private static JsonObject ProjectTriggers(TriggerTable table)
    {
        var heads = new JsonObject();
        for (var i = 0; i < TriggerLists.Length; i++)
        {
            heads[(5 + 2 * i).ToString("x4", CultureInfo.InvariantCulture)] = table.Head(TriggerLists[i]);
        }
        var records = new JsonArray();
        for (var index = 0; index < GameWorld.TriggerCapacity; index++)
        {
            var node = table.Node(index);
            records.Add(new JsonObject
            {
                ["index"] = index, ["entry"] = BinaryPrimitives.ReadUInt16LittleEndian(node), ["chunk"] = BinaryPrimitives.ReadInt16LittleEndian(node[2..]),
                ["key1"] = BinaryPrimitives.ReadInt16LittleEndian(node[4..]), ["key2"] = BinaryPrimitives.ReadInt16LittleEndian(node[6..]),
                ["byte8"] = node[8], ["byte9"] = node[9], ["priority"] = node[10], ["next"] = BinaryPrimitives.ReadInt16LittleEndian(node[11..]),
            });
        }
        return new JsonObject { ["capacity"] = GameWorld.TriggerCapacity, ["free_head"] = table.FreeHead, ["heads"] = heads, ["records"] = records };
    }

    // travel.project: VM_CONTROL + VM_FIELDS, the ip ring, the name cells and the six numeric storages
    private static JsonObject ProjectVm(PlayedGame game)
    {
        var control = game.Machine.Control;
        var variables = game.Machine.Memory.Variables;
        var names = new JsonObject();
        for (var i = 0; i < 13; i++)
        {
            names[(0x20 + i).ToString("x2", CultureInfo.InvariantCulture)] = game.World.Registers.Read(0x20 + i);
        }
        return new JsonObject
        {
            ["active_chunk"] = control.ActiveChunk, ["active_type"] = control.ActiveType,
            // the loader's cached chunk cells: the machine keeps the active chunk only
            ["chunk_id"] = control.ActiveChunk, ["chunk_offset"] = 0, ["chunk_type"] = control.ActiveType,
            ["compare_depth"] = control.CompareDepth, ["context_depth"] = control.ContextDepth, ["if_depth"] = control.IfDepth,
            ["in_script"] = control.InScript, ["ip_ring"] = Ints(control.IpRing.Select(x => (long)x)), ["ip_slot"] = control.Slot,
            ["last_opcode"] = control.LastOpcode, ["parameter_depth"] = control.ParameterDepth, ["run_flag"] = control.LockDoor ? 1 : 0,
            ["stop"] = control.Stopped ? 1 : 0, ["storage_dirty"] = control.StorageDirty ? 1 : 0, ["trace"] = control.Traced ? 1 : 0,
            // the game state gate (377C:000B): 2 while the game runs; the C# machine has no gate (its callers check that the world runs)
            ["state_gate"] = 2, ["names"] = names,
            ["global_flags"] = Ints(variables.GlobalFlags.Select(x => (long)x)), ["global_words"] = Ints(variables.GlobalWords.Select(x => (long)x)),
            ["global_longs"] = Ints(variables.GlobalLongs.Select(x => (long)x)), ["local_flags"] = Ints(variables.LocalFlags.Select(x => (long)x)),
            ["local_words"] = Ints(variables.LocalWords.Select(x => (long)x)), ["local_longs"] = Ints(variables.LocalLongs.Select(x => (long)x)),
        };
    }
}
