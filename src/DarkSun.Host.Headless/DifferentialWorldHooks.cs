using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.Text;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using DarkSun.Core.World.Time;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the world hooks wave (contracts/differential/world-hooks-v1, keys hooks1_*): the door action trigger, the tile trigger
/// matcher, the window scroll by a screen offset, the queued-effect event and the item made in a slot by a power. Each case builds a small world from the
/// typed state: the trigger pool as stored, a target combatant whose external id is the prepared one, a script library whose every chunk exits at once and
/// logs its run, a time host and a combat host that log their calls. It calls the product method and writes the exit state back.
/// </summary>
// Checks the hooks1_* entries (sub_13CE9 exe 0x90E9, sub_13EB9 exe 0x92B9, sub_25E49 exe 0x1B249, sub_32B47 exe 0x27F47, sub_81DBE exe 0x799CE);
// tests: DifferentialWorldHooksTests
internal static class DifferentialWorldHooks
{
    private const int ExternalIdOffset = 6;
    private const int CombatRecord = 58;

    // the DS offset of the notice's text: OriginalText WeaponInHand is exe 0x4A7E9, the data group starts at exe 0x48960
    private const int WeaponInHandText = 0x1E89;

    // the summon's notice DS:1EC7: OriginalText SummoningUnanswered
    private const int SummoningUnansweredText = 0x1EC7;

    public static bool Supports(string key) => key.StartsWith("hooks1_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        switch (key[7..])
        {
            case "door":
            {
                var target = (int)ReadNumber(a, "target");
                var (world, registers) = World(target, unchecked((short)ReadNumber(s, "external_id")), Triggers(s, ReadShort(s, "door_head")));
                var names = ReadWords(s, "names");
                (registers.SecondTarget, registers.Target, registers.EventActor) = (names[0], names[1], names[2]);
                var (events, machine, library) = Events(world, registers);
                events.Enabled = ReadShort(s, "gate") == ScriptBoot.Open;
                var ran = events.DoorAction((int)ReadNumber(a, "actor"), target);
                s["names"] = Numbers(registers.SecondTarget, registers.Target, registers.EventActor);
                Runs(s, machine, library);
                return ran ? 1 : 0;
            }
            case "tile":
            {
                var (world, registers) = World(null, 0, Triggers(s, TriggerTable.End));
                var (events, machine, library) = Events(world, registers);
                var ran = events.RunTile((int)ReadNumber(a, "head"), ReadShort(s, "event_x"), ReadShort(s, "event_y"), ReadShort(s, "priority"));
                Runs(s, machine, library);
                return ran ? 1 : 0;
            }
            case "scroll":
            {
                var (world, _) = World(null, 0, new TriggerTable(0));
                if (ReadShort(s, "resources") == 1)
                {
                    throw new InvalidDataException("The scroll redraw is outside the profile.");
                }
                world.Engine.Animations.ResourcesEnabled = false;
                var view = world.Engine.View;
                var origin = ReadWords(s, "view");
                (view.X, view.Y, view.Pending) = (origin[0], origin[1], ReadShort(s, "pending"));
                var margins = ReadWords(s, "margins");
                var camera = world.Camera;
                (camera.LeftMargin, camera.TopMargin, camera.RightMargin, camera.BottomMargin) = (margins[0], margins[1], margins[2], margins[3]);
                (camera.StepX, camera.StepY) = (ReadShort(s, "step_x"), ReadShort(s, "step_y"));
                camera.ScrollBy((int)ReadNumber(a, "x"), (int)ReadNumber(a, "y"));
                s["view"] = Numbers(view.X, view.Y);
                s["pending"] = view.Pending;
                return 0;
            }
            case "effect_event":
            {
                if (ReadUInt(a, "payload") != 0x8000_0000u)
                {
                    throw new InvalidDataException("The payload lies outside the fixture.");
                }
                var (world, _) = World(null, 0, new TriggerTable(0));
                var host = new TimeLog();
                world.Time.Host = host;
                // orig: sub_32AD1's case for the kind 5 calls sub_32B47 with the payload
                world.Time.Queue.DispatchEvent(0, 5, s["payload_bytes"]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray(), 0);
                s["visuals"] = host.Calls.Count == 0 ? Numbers(0, 0, 0) : Numbers(host.Calls.Count, host.Calls[0], 0);
                return 0;
            }
            case "item_in_slot":
            {
                if (ReadNumber(a, "giver") != ObjectStore.NoObject)
                {
                    throw new InvalidDataException("The giver is always 9999.");
                }
                var (world, _) = World(null, 0, new TriggerTable(0));
                var host = new MessageLog();
                world.CombatHost = host;
                var made = new PowerEngine(world).CreateItemInSlot((int)ReadNumber(a, "count"), (int)ReadNumber(a, "template"), (int)ReadNumber(a, "receiver"),
                    (int)ReadNumber(a, "slot"));
                s["notices"] = host.Messages.Count == 0 ? Numbers(0, 0)
                    : Numbers(host.Messages.Count, host.Messages[0] == OriginalText.Get(OriginalMessage.WeaponInHand) ? WeaponInHandText : 0xFFFF);
                return made ? 1 : 0;
            }
            case "summon_taken":
            {
                var (world, _) = World(4, 0, new TriggerTable(0), (ObjectKind)ReadNumber(s, "handle4_kind"));
                var host = new MessageLog();
                world.CombatHost = host;
                new PowerEngine(world).FlagVisualCast(new NoPresentation(), 0, ReadShort(a, "descriptor"), ReadShort(a, "x"), ReadShort(a, "y"),
                    (byte)ReadNumber(a, "side"));
                s["notices"] = host.Messages.Count == 0 ? Numbers(0, 0)
                    : Numbers(host.Messages.Count, host.Messages[0] == OriginalText.Get(OriginalMessage.SummoningUnanswered) ? SummoningUnansweredText : 0xFFFF);
                return 0;
            }
            default:
                throw new NotSupportedException(key);
        }
    }

    private static JsonNode Numbers(params int[] values) => new JsonArray(values.Select(v => (JsonNode)v).ToArray());

    // the trigger pool as stored at 8000:2000 (DS:42CC names it); only the door list's head is a list head here
    private static TriggerTable Triggers(JsonObject s, short doorHead)
    {
        if (ReadUInt(s, "pool_pointer") != 0x8000_2000u)
        {
            throw new InvalidDataException("The pool lies outside the fixture.");
        }
        var pool = s["pool"]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();
        return new TriggerTable(pool, TriggerTable.End, new Dictionary<TriggerList, short> { [TriggerList.DoorAction] = doorHead });
    }

    // a world whose catalog holds one combatant (the target, record 0, with the external id) or nothing
    private static (GameWorld World, WorldRegisters Registers) World(int? target, short externalId, TriggerTable triggers, ObjectKind kind = ObjectKind.Combatant)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + ObjectStore.ExternalIdField] = ExternalIdOffset;
        var types = new byte[ObjectLayout.FieldCount];
        types[ObjectStore.ExternalIdField] = 0x12;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[CombatRecord];
        if (target is { } handle)
        {
            catalog[handle * 3] = (byte)kind;
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(ExternalIdOffset), externalId);
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, CombatRecord, 1, 71, 1]), catalog, [null, combat, null, new byte[71], null]);
        var registers = new WorldRegisters();
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), registers, triggers, new LoggedScriptWorld(_ => { }));
        return (world, registers);
    }

    private static (ScriptEvents Events, ScriptMachine Machine, ExitLibrary Library) Events(GameWorld world, WorldRegisters registers)
    {
        var library = new ExitLibrary();
        var machine = new ScriptMachine(library, new ScriptHost(registers, world.Objects, new NoText(), world, () => 0));
        return (new ScriptEvents(machine, world), machine, library);
    }

    // the logged script run: its chunk, the entry the machine stopped after, its type
    private static void Runs(JsonObject s, ScriptMachine machine, ExitLibrary library) =>
        s["runs"] = library.Runs.Count == 0 ? Numbers(0, 0, 0, 0)
            : Numbers(library.Runs.Count, library.Runs[0].Chunk & 0xFFFF, (machine.Ip - 1) & 0xFFFF, library.Runs[0].Type);

    // every chunk: the exit opcode at every entry
    private sealed class ExitLibrary : IScriptLibrary
    {
        public List<(int Chunk, int Type)> Runs { get; } = [];

        public byte[]? Load(int chunk, int type)
        {
            Runs.Add((chunk, type));
            return Enumerable.Repeat((byte)0x31, 0x10000).ToArray();
        }
    }

    private sealed class NoText : IScriptText
    {
        public byte[] ReadLine() => throw new InvalidOperationException("No line is asked.");

        public void Print(ReadOnlySpan<byte> text, int mode) => throw new InvalidOperationException("No text is printed.");

        public void PrintValue(int value, int mode) => throw new InvalidOperationException("No text is printed.");

        public void NewLine() => throw new InvalidOperationException("No text is printed.");

        public void Continue() => throw new InvalidOperationException("No text is printed.");

        public int YesNo() => throw new InvalidOperationException("No question is asked.");

        public void ShowPicture(int picture) => throw new InvalidOperationException("No picture is shown.");

        public void ClearPicture() => throw new InvalidOperationException("No picture is shown.");

        public void MenuLine(int line, ReadOnlySpan<byte> text) => throw new InvalidOperationException("No menu is shown.");

        public int MenuChoice() => throw new InvalidOperationException("No menu is shown.");
    }

    private sealed class TimeLog : ITimeHost
    {
        public List<int> Calls { get; } = [];

        public void BeginDispatch() => throw new InvalidOperationException("No dispatch pass.");

        public void EndDispatch() => throw new InvalidOperationException("No dispatch pass.");

        public void ActorFade(short owner, int flag) => throw new InvalidOperationException("No fade.");

        public void QueuedEffectEvent(short owner) => Calls.Add((ushort)owner);

        public void QueuedEffectVisual(short owner, byte kind, int flag) => throw new InvalidOperationException("No pool visual.");
    }

    // the summon's flag visual is presentation; the taken handle ends the summon before anything else is drawn
    private sealed class NoPresentation : IPowerPresentation
    {
        public int Mode => 0;

        public void Sound(int sound) => throw new InvalidOperationException("No sound.");

        public void BeginAnimation() => throw new InvalidOperationException("No animation.");

        public int CreateObject(int image, int x, int y, int z) => throw new InvalidOperationException("No object.");

        public void PlayObject(int handle) => throw new InvalidOperationException("No object.");

        public void StartImpact(int handle, int x, int y) => throw new InvalidOperationException("No impact.");

        public void EndAnimation() => throw new InvalidOperationException("No animation.");

        public void EffectVisual(int descriptor, int level, int allegiance, int sourceX, int sourceY, int x1, int y1, int x2, int y2) =>
            throw new InvalidOperationException("No effect visual.");

        public void FlagVisual(int descriptor, int x1, int y1, int allegiance)
        {
        }

        public void Pump() => throw new InvalidOperationException("No frame.");

        public void AfterDamage(int source, int descriptor) => throw new InvalidOperationException("No damage.");

        public void Message(int text) => throw new InvalidOperationException("No message.");

        public void DamageShown(short actor, short source, ushort amount) => throw new InvalidOperationException("No damage.");

        public void TargetShown(short actor) => throw new InvalidOperationException("No target.");
    }

    private sealed class MessageLog : ICombatHost
    {
        public List<string> Messages { get; } = [];

        public void Pump() => throw new InvalidOperationException("No frame.");

        public void Redraw() => throw new InvalidOperationException("No redraw.");

        public void CenterOn(int actor) => throw new InvalidOperationException("No centring.");

        public int Menu(string title, IReadOnlyList<string> options) => throw new InvalidOperationException("No menu.");

        public void Message(string text) => Messages.Add(text);

        public void Sound(int id) => throw new InvalidOperationException("No sound.");

        public void Music(int id) => throw new InvalidOperationException("No music.");
    }
}
