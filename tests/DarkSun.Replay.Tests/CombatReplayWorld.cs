using System.Buffers.Binary;
using System.Reflection;
using System.Runtime.InteropServices;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The C# world a combat case is replayed in: the party save the case was captured from, restored as the original restores it, with
/// the projected cells of a checkpoint written over it (<see cref="Apply"/>) and read back under the case's names
/// (<see cref="Project"/>). A cell <see cref="Project"/> does not emit is one the C# has no counterpart for; the comparison then
/// requires the original to have left it unchanged.
/// </summary>
internal sealed class CombatReplayWorld
{
    private sealed class NoInput : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window) => 1;
    }

    // oracle/combat.py COMBAT, EFFECT: offset, name, width, signed
    internal static readonly (int Offset, string Name, int Width, bool Signed)[] CombatFields =
    [
        (0, "hit_points", 2, true), (2, "psionic_points", 2, true), (4, "character_index", 2, true), (6, "external_id", 2, true),
        (8, "ready_item", 2, true), (10, "weapon", 2, true), (12, "pack", 2, true), (22, "special_attack", 1, false),
        (23, "special_defense", 1, false), (24, "icon", 2, true), (26, "armor_class", 1, true), (27, "movement", 1, true),
        (28, "status", 1, true), (29, "allegiance", 1, false), (31, "thac0", 1, true), (32, "priority", 1, false), (33, "flags", 1, false),
        (34, "strength", 1, false), (35, "dexterity", 1, false), (36, "constitution", 1, false), (37, "intelligence", 1, false),
        (38, "wisdom", 1, false), (39, "charisma", 1, false), (56, "last_direction", 2, true),
    ];

    private static readonly (int Offset, string Name, int Width, bool Signed)[] EffectFields =
    [
        (0, "owner", 2, true), (2, "source", 2, true), (4, "parameter", 2, true), (6, "kind", 1, false), (7, "serial", 1, false),
        (8, "countdown", 1, false), (9, "auxiliary", 1, false),
    ];

    private static readonly (int Offset, string Name, int Width, bool Signed)[] VisibleFields =
        [(0, "x", 2, false), (2, "y", 2, false), (4, "z", 1, true), (5, "flags", 1, false), (6, "actor", 2, true)];

    public required GameWorld World { get; init; }

    public required WorldUpdate Update { get; init; }

    public required ScriptEvents Events { get; init; }

    public static CombatReplayWorld Restore(string game, string savePath)
    {
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath))).Banks[0];
        var gpl = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(game, "GPLDATA.GFF")));
        var region = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(game, "RGN02.GFF")));
        var segobj = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(game, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(game, "RESOURCE.GFF")));
        var names = new WorldRegisters();
        var world = SavedWorld.Restore(bank, gpl, region, names, new LoggedScriptWorld(_ => { }), new GameResources(segobj, resource));
        world.BitmapSizes = new BitmapSizes(resource, segobj, gpl, region);
        var machine = new ScriptMachine(new ScriptLibrary(gpl), new ScriptHost(names, world.Objects, new TextWindow(new NoInput()), world, world.Random.Next),
            SavedScriptVariables.Read(bank));
        var events = new ScriptEvents(machine, world);
        var update = new WorldUpdate(world, events);
        world.LoadExecutableTables(TestInputs.ReadGameFile(Path.Combine(game, "DSUN.EXE")));
        return new CombatReplayWorld { World = world, Update = update, Events = events };
    }

    private static Span<byte> Writable(ReadOnlySpan<byte> span) => MemoryMarshal.CreateSpan(ref MemoryMarshal.GetReference(span), span.Length);

    private static void Write(Span<byte> at, int width, long value)
    {
        switch (width)
        {
            case 1:
                at[0] = (byte)value;
                break;
            case 2:
                BinaryPrimitives.WriteUInt16LittleEndian(at, (ushort)value);
                break;
            default:
                BinaryPrimitives.WriteUInt32LittleEndian(at, (uint)value);
                break;
        }
    }

    private static long Read(ReadOnlySpan<byte> at, int width, bool signed) => WorldFieldTables.Read(at, width, signed);

    private byte[] CombatPool => World.Objects.Pool(ObjectKind.Combatant)!;

    private int CombatStride => World.Objects.Layout.Stride(ObjectKind.Combatant);

    /// <summary>The cells the C# models, under the case's names.</summary>
    public Cells Project()
    {
        var w = World;
        var cells = new Cells();
        var state = w.CombatState;
        cells["region"] = w.Region;
        cells["world_enabled"] = Update.Running ? 1 : 0;
        cells["mode"] = w.Registers.Mode;
        cells["selected"] = w.Registers.SelectedActor;
        cells["current_actor"] = w.Engine.Input.CursorSource;
        cells["other"] = w.Registers.RegionContext;
        cells["clock"] = w.Engine.Animations.Clock;
        cells["random_state"] = w.Random.State;
        cells["game_time"] = w.Registers.Time;
        cells["cursor_mode"] = w.Engine.Input.UpdateMode;
        cells["input_actor"] = (short)state.TurnActor;
        cells["party_guest_joined"] = w.Objects.Party.GuestJoined ? 1 : 0;
        cells["party_guest_handle"] = w.Objects.Party.GuestHandle;
        cells["formation_direction"] = w.PathService.SelectedDirection;
        cells["rolling_cursor"] = (ushort)Update.Pass.Cursor;
        cells["rolling_time"] = Update.Pass.LastSync;
        cells["camera/0"] = w.Engine.View.X;
        cells["camera/1"] = w.Engine.View.Y;
        cells["active_order_head"] = w.Orders.Head;
        var lists = w.Resolver.FreeLists;
        cells["free_lists/0"] = lists.Head(CatalogList.OrderSlots);
        cells["free_lists/1"] = lists.Head(CatalogList.Reserved);
        cells["free_lists/2"] = lists.Head(CatalogList.Actors);
        cells["free_lists/3"] = (short)w.Objects.FreeItemRecord;
        cells["catalog_counts/0"] = lists.Count(CatalogList.Reserved);
        cells["catalog_counts/1"] = lists.Count(CatalogList.Actors);
        cells["visible_count"] = w.Resolver.Visible.Count;
        cells["actors_enabled"] = w.Engine.Animations.CommandsEnabled ? 1 : 0;
        cells["animation_enabled"] = w.Engine.Animations.ResourcesEnabled ? 1 : 0;
        cells["animation_pending"] = Update.TickPending ? 1 : 0;
        cells["death_count"] = state.DeathCount;
        for (var i = 0; i < CombatState.Pool; i++)
        {
            cells[$"death_queue/{i}"] = state.DeathQueue[i];
        }
        cells["combat_first_round"] = state.FirstRound ? 1 : 0;
        cells["combat_saved_selected"] = state.SavedActor;
        cells["combat_defeat"] = w.GameOver ? 1 : 0;
        cells["combat_actor_scratch"] = (short)state.CycleCursor;

        for (var handle = 0; handle < w.Objects.Count; handle++)
        {
            var (kind, index) = w.Objects.Entry(handle);
            cells[$"catalog/{handle}/kind"] = (byte)kind;
            cells[$"catalog/{handle}/pool_index"] = (short)index;
        }
        for (var actor = 0; actor < ActorTable.Capacity; actor++)
        {
            var record = w.Actors.Records[(actor * ActorTable.RecordSize)..];
            foreach (var (field, (offset, width, signed)) in WorldFieldTables.ActorFields)
            {
                cells[$"actors/{actor}/{field}"] = Read(record[offset..], width, signed);
            }
        }
        for (var slot = 0; slot < OrderTable.Slots; slot++)
        {
            var record = w.Orders.Records[(slot * OrderTable.RecordSize)..];
            foreach (var (field, offset, width, signed) in WorldFieldTables.CanonicalOrderFields)
            {
                cells[$"orders/{slot}/{field}"] = Read(record[offset..], width, signed);
            }
            var path = w.Paths.Records[(slot * PathTable.RecordSize)..];
            for (var step = 0; step < 16; step++)
            {
                cells[$"paths/{slot}/steps/{step}"] = (sbyte)path[step];
            }
            cells[$"paths/{slot}/cursor"] = path[16];
            cells[$"paths/{slot}/direction"] = (sbyte)path[17];
            for (var tail = 0; tail < 10; tail++)
            {
                cells[$"paths/{slot}/tail/{tail}"] = path[18 + tail];
            }
        }
        var visible = w.Resolver.Visible;
        var listed = 0;
        for (var index = 0; index < VisibleObjects.Capacity; index++)
        {
            var record = visible.Records[(index * VisibleObjects.RecordSize)..];
            foreach (var (offset, name, width, signed) in VisibleFields)
            {
                cells[$"visible/{index}/{name}"] = Read(record[offset..], width, signed);
            }
            listed++;
            if ((record[5] & VisibleObjects.InUse) == 0)
            {
                break;
            }
        }
        cells["visible#listed"] = listed;
        for (var pool = 0; pool < CombatState.Pool; pool++)
        {
            var record = CombatPool.AsSpan(pool * CombatStride);
            foreach (var (offset, name, width, signed) in CombatFields)
            {
                cells[$"combat/{pool}/{name}"] = Read(record[offset..], width, signed);
            }
            cells[$"turns/{pool}/priority"] = state.Initiative[pool];
            cells[$"turns/{pool}/tie_break"] = state.TieBreak[pool];
            cells[$"turns/{pool}/actions"] = state.ActionWords[pool];
            cells[$"turns/{pool}/movement"] = state.Moves(pool);
            cells[$"turns/{pool}/target"] = state.PlannedTarget[pool];
            cells[$"turns/{pool}/target_auxiliary"] = state.Waiting[pool];
            cells[$"turns/{pool}/attack_direction"] = (sbyte)state.FirstAttackDirection[pool];
            cells[$"turns/{pool}/ai_state"] = (sbyte)state.TargetFound[pool];
            cells[$"turns/{pool}/hit"] = state.Acted[pool];
            cells[$"turns/{pool}/attack_count"] = state.BlowsUsed[pool];
            cells[$"turns/{pool}/attack_slot"] = state.Swings[pool];
        }
        if (w.Effects is { } effects)
        {
            cells["effect_count"] = effects.Table.Count;
            for (var index = 0; index < EffectTable.Capacity; index++)
            {
                var record = effects.Table.Bytes[(index * EffectTable.RecordSize)..];
                foreach (var (offset, name, width, signed) in EffectFields)
                {
                    cells[$"effects/{index}/{name}"] = Read(record[offset..], width, signed);
                }
            }
        }
        return cells;
    }

    /// <summary>Writes the cells <see cref="Project"/> emits from the case's state; the cells the case does not name keep their value.</summary>
    public void Apply(Cells cells)
    {
        var w = World;
        var state = w.CombatState;
        long Get(string key, long otherwise) => cells.TryGetValue(key, out var v) ? v : otherwise;
        bool Has(string key) => cells.ContainsKey(key);
        w.Region = (short)Get("region", w.Region);
        Update.Running = Get("world_enabled", 1) != 0;
        w.Registers.Mode = (short)Get("mode", 0);
        w.Registers.SelectedActor = (short)Get("selected", 0);
        w.Engine.Input.CursorSource = (short)Get("current_actor", 0);
        w.Registers.RegionContext = (short)Get("other", w.Registers.RegionContext);
        w.Engine.Animations.Clock = (uint)Get("clock", 0);
        w.Random.State = (uint)Get("random_state", 1);
        w.Registers.Time = (int)Get("game_time", 0);
        w.Engine.Input.UpdateMode = (short)Get("cursor_mode", 1);
        state.TurnActor = (ushort)Get("input_actor", CombatState.NoActor);
        w.Objects.Party.GuestJoined = Get("party_guest_joined", 0) != 0;
        w.Objects.Party.GuestHandle = (int)Get("party_guest_handle", w.Objects.Party.GuestHandle);
        w.PathService.SelectedDirection = (short)Get("formation_direction", w.PathService.SelectedDirection);
        Update.Pass.Cursor = (short)Get("rolling_cursor", 0);
        Update.Pass.LastSync = (int)Get("rolling_time", 0);
        w.Engine.View.X = (short)Get("camera/0", w.Engine.View.X);
        w.Engine.View.Y = (short)Get("camera/1", w.Engine.View.Y);
        SetOrderHead((short)Get("active_order_head", w.Orders.Head));
        var lists = w.Resolver.FreeLists;
        lists.SetHead(CatalogList.OrderSlots, (int)Get("free_lists/0", lists.Head(CatalogList.OrderSlots)));
        lists.SetHead(CatalogList.Reserved, (int)Get("free_lists/1", lists.Head(CatalogList.Reserved)));
        lists.SetHead(CatalogList.Actors, (int)Get("free_lists/2", lists.Head(CatalogList.Actors)));
        w.Objects.FreeItemRecord = (int)Get("free_lists/3", w.Objects.FreeItemRecord);
        lists.SetCount(CatalogList.Reserved, (int)Get("catalog_counts/0", lists.Count(CatalogList.Reserved)));
        lists.SetCount(CatalogList.Actors, (int)Get("catalog_counts/1", lists.Count(CatalogList.Actors)));
        w.Resolver.Visible.Count = (int)Get("visible_count", w.Resolver.Visible.Count);
        w.Engine.Animations.CommandsEnabled = Get("actors_enabled", 1) != 0;
        w.Engine.Animations.ResourcesEnabled = Get("animation_enabled", 1) != 0;
        Update.TickPending = Get("animation_pending", 0) != 0;
        state.DeathCount = (short)Get("death_count", 0);
        state.FirstRound = Get("combat_first_round", 0) != 0;
        state.SavedActor = (short)Get("combat_saved_selected", -1);
        w.SetGameOverFlag(Get("combat_defeat", 0) != 0);
        state.CycleCursor = (ushort)Get("combat_actor_scratch", CombatState.NoActor);

        for (var handle = 0; handle < w.Objects.Count; handle++)
        {
            if (Has($"catalog/{handle}/kind"))
            {
                w.Objects.SetEntry(handle, (ObjectKind)Get($"catalog/{handle}/kind", 0), (int)Get($"catalog/{handle}/pool_index", 0));
            }
        }
        foreach (var (field, (offset, width, _)) in WorldFieldTables.ActorFields)
        {
            for (var actor = 0; actor < ActorTable.Capacity; actor++)
            {
                if (Has($"actors/{actor}/{field}"))
                {
                    Write(w.Actors.RecordBytes(actor)[offset..], width, Get($"actors/{actor}/{field}", 0));
                }
            }
        }
        var orders = Writable(w.Orders.Records);
        var paths = Writable(w.Paths.Records);
        for (var slot = 0; slot < OrderTable.Slots; slot++)
        {
            foreach (var (field, offset, width, _) in WorldFieldTables.CanonicalOrderFields)
            {
                if (Has($"orders/{slot}/{field}"))
                {
                    Write(orders[(slot * OrderTable.RecordSize + offset)..], width, Get($"orders/{slot}/{field}", 0));
                }
            }
            for (var step = 0; step < 16; step++)
            {
                if (Has($"paths/{slot}/steps/{step}"))
                {
                    paths[slot * PathTable.RecordSize + step] = (byte)Get($"paths/{slot}/steps/{step}", 0);
                }
            }
            if (Has($"paths/{slot}/cursor"))
            {
                paths[slot * PathTable.RecordSize + 16] = (byte)Get($"paths/{slot}/cursor", 0);
                paths[slot * PathTable.RecordSize + 17] = (byte)Get($"paths/{slot}/direction", 0);
            }
            for (var tail = 0; tail < 10; tail++)
            {
                if (Has($"paths/{slot}/tail/{tail}"))
                {
                    paths[slot * PathTable.RecordSize + 18 + tail] = (byte)Get($"paths/{slot}/tail/{tail}", 0);
                }
            }
        }
        var visible = Writable(w.Resolver.Visible.Records);
        for (var index = 0; index < VisibleObjects.Capacity; index++)
        {
            foreach (var (offset, name, width, _) in VisibleFields)
            {
                if (Has($"visible/{index}/{name}"))
                {
                    Write(visible[(index * VisibleObjects.RecordSize + offset)..], width, Get($"visible/{index}/{name}", 0));
                }
            }
        }
        for (var pool = 0; pool < CombatState.Pool; pool++)
        {
            foreach (var (offset, name, width, _) in CombatFields)
            {
                if (Has($"combat/{pool}/{name}"))
                {
                    Write(CombatPool.AsSpan(pool * CombatStride + offset), width, Get($"combat/{pool}/{name}", 0));
                }
            }
            state.Initiative[pool] = (short)Get($"turns/{pool}/priority", state.Initiative[pool]);
            state.TieBreak[pool] = (short)Get($"turns/{pool}/tie_break", state.TieBreak[pool]);
            state.ActionWords[pool] = (ushort)Get($"turns/{pool}/actions", state.ActionWords[pool]);
            state.SetMoves(pool, (short)Get($"turns/{pool}/movement", state.Moves(pool)));
            state.PlannedTarget[pool] = (short)Get($"turns/{pool}/target", state.PlannedTarget[pool]);
            state.Waiting[pool] = (byte)Get($"turns/{pool}/target_auxiliary", state.Waiting[pool]);
            state.FirstAttackDirection[pool] = (byte)Get($"turns/{pool}/attack_direction", state.FirstAttackDirection[pool]);
            state.TargetFound[pool] = (byte)Get($"turns/{pool}/ai_state", state.TargetFound[pool]);
            state.Acted[pool] = (byte)Get($"turns/{pool}/hit", state.Acted[pool]);
            state.BlowsUsed[pool] = (byte)Get($"turns/{pool}/attack_count", state.BlowsUsed[pool]);
            state.Swings[pool] = (byte)Get($"turns/{pool}/attack_slot", state.Swings[pool]);
            state.DeathQueue[pool] = (short)Get($"death_queue/{pool}", state.DeathQueue[pool]);
        }
        if (w.Effects is { } effects)
        {
            var bytes = Writable(effects.Table.Bytes);
            for (var index = 0; index < EffectTable.Capacity; index++)
            {
                foreach (var (offset, name, width, _) in EffectFields)
                {
                    if (Has($"effects/{index}/{name}"))
                    {
                        Write(bytes[(index * EffectTable.RecordSize + offset)..], width, Get($"effects/{index}/{name}", 0));
                    }
                }
            }
            typeof(EffectTable).GetProperty(nameof(EffectTable.Count))!.GetSetMethod(true)!.Invoke(effects.Table, [(short)Get("effect_count", effects.Table.Count)]);
        }
    }

    private void SetOrderHead(short head) =>
        typeof(OrderTable).GetProperty(nameof(OrderTable.Head))!.GetSetMethod(true)!.Invoke(World.Orders, [head]);

    /// <summary>
    /// Counts the host calls combat makes (pumps are where the original lets the GUI and animations run; the C# world has none here).
    /// </summary>
    public sealed class CountingHost : ICombatHost
    {
        public int Pumps { get; private set; }
        public int Redraws { get; private set; }
        public List<int> Centered { get; } = [];
        public List<int> MusicIds { get; } = [];

        public void Pump() => Pumps++;

        public void Redraw() => Redraws++;

        public void CenterOn(int actor) => Centered.Add(actor);

        public int Menu(string title, IReadOnlyList<string> options) => 0;

        public void Message(string text)
        {
        }

        public void Sound(int id)
        {
        }

        void ICombatHost.Music(int id) => MusicIds.Add(id);
    }
}
