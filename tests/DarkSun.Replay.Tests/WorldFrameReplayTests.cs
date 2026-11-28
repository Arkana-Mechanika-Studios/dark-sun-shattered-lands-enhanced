using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;
using static DarkSun.Replay.Tests.CaseStore;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's isolated world-frame calls (oracle/contracts/world_frame, the maintainers' notes (not published)): the active-actor
/// update (exe 0x1C7B3), the animation collection (0x25A0C), one SCMD command (0x24F1F) and the finishing of collected actors
/// (0x25ADC) against <see cref="WorldUpdate"/> and <see cref="AnimationStepping"/>. A case records only the cells the original
/// read or wrote, so the C# world is built from them alone: the actor, visible-object and name cells it names, the catalog, the
/// engine words, and the sprite bitmap and animation stream read through the case's memory map (the bytes the original saw).
/// Every projected cell is compared; a cell the C# does not model must be unchanged by the original too.
/// </summary>
public sealed partial class WorldFrameReplayTests(ITestOutputHelper output)
{
    [GeneratedRegex(@"^actor_(\d+)_(.+)$")]
    private static partial Regex ActorKey();

    [GeneratedRegex(@"^visible_(\d+)_(x|y|z|flags|actor)$")]
    private static partial Regex VisibleKey();

    [GeneratedRegex("^name_[0-9a-f]{2}$")]
    private static partial Regex NameKey();

    [Fact]
    public void IsolatedWorldFrameCallsReplayToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var layout = library.ReadObjectLayout();
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "world_frame");
        var values = new FixtureValues(FixtureValues.Pool(Path.Combine(root, "values.json")), library);
        var failures = new List<string>();
        var passed = new Dictionary<string, int>();
        foreach (var (function, run) in new (string, Func<FrameCase, string?>)[]
        {
            ("1c7b3", c => c.ActiveActorUpdate()),
            ("24f1f", c => c.Step()),
            ("25a0c", c => c.Collect()),
            ("25adc", c => c.Finish()),
        })
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "cases", function + ".json")));
            var (ok, bad, unsupported) = (0, 0, 0);
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var id = $"{function} case {c.GetProperty("id").GetString()}";
                if (!c.GetProperty("complete").GetBoolean())
                {
                    unsupported++;
                    output.WriteLine($"{id}: not replayable, the capture is incomplete");
                    continue;
                }
                var outcome = run(new FrameCase(c, values, layout));
                if (outcome is null)
                {
                    ok++;
                }
                else if (outcome.StartsWith("not replayable", StringComparison.Ordinal))
                {
                    unsupported++;
                    output.WriteLine($"{id}: {outcome}");
                }
                else
                {
                    bad++;
                    failures.Add($"{id}: {outcome}");
                }
            }
            output.WriteLine($"{function}: {ok} pass, {bad} fail, {unsupported} not replayable");
            passed[function] = ok;
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(30)));
        Assert.True(passed["24f1f"] >= 3, $"only {passed["24f1f"]} SCMD step cases replayed");
        Assert.True(passed["25a0c"] >= 3, $"only {passed["25a0c"]} animation collection cases replayed");
        Assert.True(passed["25adc"] >= 3, $"only {passed["25adc"]} animation finishing cases replayed");
    }

    /// <summary>The bitmap the original's sprite call read, through the case's memory: frame count at +4, a u32 frame offset per frame
    /// from +6, and each frame's width and height words at its offset.</summary>
    private sealed class MemoryBitmaps(CaseMemory memory, int bitmapBase) : IBitmapSizes
    {
        public int? FrameCount(int bitmap) => memory.Covers(bitmapBase + 4, 2) ? BitConverter.ToUInt16(memory.Read(bitmapBase + 4, 2)) : null;

        public (int Width, int Height)? FrameSize(int bitmap, int frame)
        {
            if (FrameCount(bitmap) is not { } count || (uint)frame >= (uint)count || !memory.Covers(bitmapBase + 6 + 4 * frame, 4))
            {
                return null;
            }
            var at = bitmapBase + (int)BitConverter.ToUInt32(memory.Read(bitmapBase + 6 + 4 * frame, 4));
            return memory.Covers(at, 4) ? (BitConverter.ToUInt16(memory.Read(at, 2)), BitConverter.ToUInt16(memory.Read(at + 2, 2))) : null;
        }
    }

    private sealed class Animations : IResourceSource
    {
        public byte[]? Read(ResourceKind kind, int resource) => null;
    }

    private sealed class Host : IWorldUpdateHost
    {
        public List<string> Calls { get; } = [];
        public void PlaySound(byte sound) => Calls.Add($"sound {sound}");
        public void Introduced(int actor) => Calls.Add($"introduced {actor}");
        public void HuntArrived(int tileX, int tileY) => Calls.Add("hunt");
        public void Greeted(int actor, int target) => Calls.Add("greeted");
        public void Changed(IReadOnlyList<UpdateRect> rectangles) => Calls.Add("changed");
    }

    /// <summary>The world as one case recorded it.</summary>
    private sealed class FrameCase
    {
        private readonly JsonElement _case;
        private readonly JsonElement _input;
        private readonly JsonElement _expected;
        private readonly FixtureValues _values;
        private readonly CaseMemory _memory;
        private readonly ObjectStore _store;
        private readonly byte[] _actorRecords = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        private readonly VisibleObjects _visible = new();
        private readonly WorldRegisters _registers = new();
        private readonly GameWorld _world;
        private readonly Host _host = new();
        private readonly WorldUpdate _update;

        public FrameCase(JsonElement c, FixtureValues values, ObjectLayout layout)
        {
            (_case, _values) = (c, values);
            _input = c.GetProperty("input");
            _expected = c.GetProperty("expected").GetProperty("state");
            _memory = new CaseMemory(c, _input, values);
            _store = CaseStore.Build(_input, values, layout, []);
            foreach (var slot in Enumerable.Range(0x20, 13).Where(s => Has($"name_{s:x2}")))
            {
                _registers.Write(slot, Int($"name_{slot:x2}"));
            }
            var visible = new Dictionary<int, VisibleRecord>();
            foreach (var p in _input.EnumerateObject())
            {
                if (ActorKey().Match(p.Name) is { Success: true } a && ActorFields.TryGetValue(a.Groups[2].Value, out var f))
                {
                    Write(_actorRecords.AsSpan(int.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture) * ActorTable.RecordSize + f.Offset), f.Width, Long(p.Name));
                }
                else if (VisibleKey().Match(p.Name) is { Success: true } v)
                {
                    var index = int.Parse(v.Groups[1].Value, CultureInfo.InvariantCulture);
                    var record = visible.GetValueOrDefault(index);
                    visible[index] = v.Groups[2].Value switch
                    {
                        "x" => record with { X = (ushort)Long(p.Name) },
                        "y" => record with { Y = (ushort)Long(p.Name) },
                        "z" => record with { Z = (sbyte)Long(p.Name) },
                        "flags" => record with { Flags = (byte)Long(p.Name) },
                        _ => record with { Owner = (short)Long(p.Name) },
                    };
                }
            }
            foreach (var (index, record) in visible)
            {
                _visible.Set(index, record);
            }
            if (Has("visible_count"))
            {
                _visible.Count = Int("visible_count");
            }
            var actors = new ActorTable(_actorRecords);
            var resolver = new OrderSlotResolver(_store, actors, new OrderTable(), new CatalogFreeLists(_store), _visible, _registers, NoEffectReferences.Instance);
            _world = new GameWorld(_store, actors, _registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }), resolver)
            {
                Map = new RegionGrid(new byte[RegionGrid.Cells]),
            };
            var animations = _world.Engine.Animations;
            animations.Clock = (uint)Long("clock");
            animations.CommandsEnabled = Int("actors_enabled") != 0;
            animations.ResourcesEnabled = Int("animation_enabled") != 0;
            _world.Engine.Input.CursorSource = (short)Int("current_actor");
            var machine = new ScriptMachine(new NoLibrary(), new ScriptHost(_registers, _store, new NoText(), _world, () => 0));
            _update = new WorldUpdate(_world, new ScriptEvents(machine, _world)) { Host = _host };
            _update.Running = Int("world_enabled") != 0;
            _update.TickPending = Int("animation_pending") != 0;
            _ = new AnimationCache(new Animations(), animations);
            LoadBitmaps();
            LoadRectangle();
        }

        private sealed class NoLibrary : IScriptLibrary
        {
            public byte[]? Load(int chunk, int type) => null;
        }

        private sealed class NoText : IScriptText
        {
            public void Print(ReadOnlySpan<byte> text, int mode) { }
            public void PrintValue(int value, int mode) { }
            public void NewLine() { }
            public void Continue() { }
            public int YesNo() => 0;
            public void ShowPicture(int picture) { }
            public void ClearPicture() { }
            public void MenuLine(int line, ReadOnlySpan<byte> text) { }
            public int MenuChoice() => 1;
        }

        /// <summary>
        /// The case's sprite bitmap: the cache slot the actor's record names, read where the original's first bitmap call looked, or
        /// (the call trace is sampled) where the cells it read form a bitmap: a frame count at +4, a frame offset and the frame's size.
        /// </summary>
        private void LoadBitmaps()
        {
            var bitmapBase = BitmapBase();
            if (bitmapBase is null)
            {
                return;
            }
            _world.BitmapSizes = new MemoryBitmaps(_memory, bitmapBase.Value);
            foreach (var actor in Enumerable.Range(0, ActorTable.Capacity).Where(a => Has($"actor_{a}_bitmap_cache_index")))
            {
                if (_world.Actors.BitmapSlot(actor) is var slot and >= 0)
                {
                    _world.Bitmaps.Bind(slot, slot);
                }
            }
        }

        private int? BitmapBase()
        {
            foreach (var call in _case.GetProperty("expected").GetProperty("calls").EnumerateArray())
            {
                if (call[0].GetString() is "res:ff06" or "res:10ec2" or "res:10f1c")
                {
                    return call[1][1].GetInt32() * 16 + call[1][0].GetInt32();
                }
            }
            foreach (var cell in _case.GetProperty("memory_map").EnumerateArray())
            {
                var (linear, size) = (cell.GetProperty("linear").GetInt32(), cell.GetProperty("size").GetInt32());
                if (size != 2 || linear < 0x80000 || !Has(cell.GetProperty("name").GetString()!))
                {
                    continue;
                }
                var candidate = new MemoryBitmaps(_memory, linear - 4);
                if (candidate.FrameCount(0) is { } count && Enumerable.Range(0, count).Any(f => candidate.FrameSize(0, f) is not null))
                {
                    return linear - 4;
                }
            }
            return null;
        }

        /// <summary>The first update rectangle the pass leaves at DS:57D0 (x, y, width, height, actor) and the actor word DS:57D8.</summary>
        private void LoadRectangle()
        {
            if (Has("ds_57d0"))
            {
                var w = _values.Ints(_input, "ds_57d0");
                var word = (int i) => (int)(short)(w[2 * i] | w[2 * i + 1] << 8);
                _update.Stepping.LoadRectangle(0, new UpdateRect(word(0), word(1), word(2), word(3), word(4)));
            }
            else if (Has("ds_57d8"))
            {
                _update.Stepping.LoadRectangle(0, new UpdateRect(0, 0, 0, 0, Int("ds_57d8")));
            }
        }

        /// <summary>sub_273B3: the combat branch (name 0x20 not 0) is not ported, so a case in combat checks only what the C# does.</summary>
        public string? ActiveActorUpdate()
        {
            if (Int("name_20") != 0)
            {
                // the original runs its combat arbitration (the call to exe 0x16B9D) and the combat update 0x1BFB6 here
                var moved = _update.ActiveActorUpdate();
                var differences = Compare(null);
                if (moved || differences.Count != 0)
                {
                    return $"the C# combat gap answered {moved} with {string.Join("; ", differences)}";
                }
                return "not replayable: the original runs the combat branch (sub_26BB6, exe 0x1BFB6) for name 0x20 = " + Int("name_20")
                    + ", which is not ported; the C# stops at the mode test and agrees only with the original's answer of 0 and unchanged cells";
            }
            return Finish(_update.ActiveActorUpdate() ? 1 : 0);
        }

        /// <summary>sub_2FB1F: one command record on the actor the near pointer names.</summary>
        public string? Step()
        {
            var actor = (Int("actor_near") - 0x6694) / ActorTable.RecordSize;
            var command = new byte[8];
            foreach (var (field, at) in new[] { ("bitmap_frame", 0), ("delay", 1), ("flags", 2), ("dx", 3), ("dy", 4), ("anchor_x", 5), ("anchor_y", 6), ("sound", 7) })
            {
                command[at] = (byte)Long("command_" + field);
            }
            try
            {
                _update.Stepping.Step(actor, command);
            }
            catch (ScriptUnsupportedException e)
            {
                return "not replayable: " + e.Message;
            }
            return Finish(null);
        }

        /// <summary>sub_3060C: the pass over the actors; the actor's animation stream is the one the descriptor DS:668A names.</summary>
        public string? Collect()
        {
            LoadStream();
            int count;
            bool changed;
            try
            {
                count = _update.Stepping.Pass((short)Int("camera_x"), (short)Int("camera_y"), Int("force") != 0, out changed, Int("extra"));
            }
            catch (ScriptUnsupportedException e)
            {
                return "not replayable: " + e.Message;
            }
            // DS:FEBA is the word the changed flag is returned through
            _changed = changed ? 1 : 0;
            return Finish(count);
        }

        private int? _changed;

        /// <summary>sub_306DC: the first <c>count</c> collected rectangles are finished.</summary>
        public string? Finish()
        {
            _update.Stepping.Complete(Int("count"));
            return Finish(null);
        }

        /// <summary>
        /// The animation slot 63's command stream, from the descriptor the case recorded (resource pointer, count) and the bytes the
        /// original read from it. Command bytes the original never read stay zero, except the delay byte of the command that ran: the
        /// original copies it to the actor's animation state, which the case projects, so it is taken from there.
        /// </summary>
        private void LoadStream()
        {
            var cache = _world.Engine.Animations.Cache!;
            foreach (var actor in Enumerable.Range(0, ActorTable.Capacity).Where(a => Has($"actor_{a}_animation") && Has($"actor_{a}_animation_frame")))
            {
                var slot = (int)Long($"actor_{actor}_animation");
                var descriptor = $"ds_{0x6453 + slot * 9:x4}";
                if (slot < 0 || !Has(descriptor))
                {
                    continue;
                }
                var d = _values.Bytes(_input, descriptor);
                var linear = (d[2] | d[3] << 8) * 16 + (d[0] | d[1] << 8);
                var count = d[4] | d[5] << 8;
                var stream = _memory.Read(linear, count * 8);
                var running = (int)Long($"actor_{actor}_animation_frame");
                if (!_memory.Covers(linear + running * 8 + 1, 1) && _expected.TryGetProperty($"actor_{actor}_animation_state", out _))
                {
                    stream[running * 8 + 1] = (byte)_values.Ints(_expected, $"actor_{actor}_animation_state")[0];
                }
                cache.Set(slot, 1, 1, stream, (ushort)count);
            }
        }

        private string? Finish(int? returned)
        {
            var differences = Compare(returned);
            return differences.Count == 0 ? null : string.Join("; ", differences.Take(8));
        }

        private List<string> Compare(int? returned)
        {
            var differences = new List<string>();
            if (returned is { } r && _case.GetProperty("expected").GetProperty("return_value") is { ValueKind: JsonValueKind.Number } ret && ret.GetInt64() != r)
            {
                differences.Add($"return {r} (original {ret.GetInt64()})");
            }
            var rectangle = _update.Stepping.Rectangles[0];
            foreach (var p in _expected.EnumerateObject())
            {
                var name = p.Name;
                if (NameKey().IsMatch(name))
                {
                    Check(differences, name, _registers.Read(Convert.ToInt32(name[5..], 16)), Long(_expected, name));
                }
                else if (ActorKey().Match(name) is { Success: true } a && ActorFields.TryGetValue(a.Groups[2].Value, out var f))
                {
                    var at = int.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture) * ActorTable.RecordSize + f.Offset;
                    Check(differences, name, Read(_actorRecords.AsSpan(at), f.Width, f.Signed), Long(_expected, name));
                }
                else if (VisibleKey().Match(name) is { Success: true } v)
                {
                    var record = _visible.Get(int.Parse(v.Groups[1].Value, CultureInfo.InvariantCulture));
                    Check(differences, name, v.Groups[2].Value switch
                    {
                        "x" => record.X,
                        "y" => record.Y,
                        "z" => record.Z,
                        "flags" => record.Flags,
                        _ => record.Owner,
                    }, Long(_expected, name));
                }
                else if (name == "animation_pending")
                {
                    Check(differences, name, _update.TickPending ? 1 : 0, Long(_expected, name));
                }
                else if (name == "clock")
                {
                    Check(differences, name, _world.Engine.Animations.Clock, Long(_expected, name));
                }
                else if (name == "current_actor")
                {
                    Check(differences, name, _world.Engine.Input.CursorSource, Long(_expected, name));
                }
                else if (name == "ds_57d0")
                {
                    var theirs = _values.Ints(_expected, name);
                    var ours = new[] { rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, rectangle.Actor }
                        .SelectMany(x => new long[] { (byte)x, (byte)(x >> 8) }).ToArray();
                    if (!ours.SequenceEqual(theirs))
                    {
                        differences.Add($"the first update rectangle = [{string.Join(",", ours)}] (original [{string.Join(",", theirs)}])");
                    }
                }
                else if (name == "ds_57d8")
                {
                    Check(differences, name, rectangle.Actor, Long(_expected, name));
                }
                else if (name == "ds_feba" && _changed is { } changed)
                {
                    Check(differences, name, changed, Long(_expected, name));
                }
                else if (Has(name) && !_values.Ints(_input, name).SequenceEqual(_values.Ints(_expected, name)) && !Argument(name))
                {
                    differences.Add($"{name} changed in the original and is not modelled");
                }
            }
            return differences;
        }

        // the call's own argument words and saved stack (never changed by the callee; the stack words are the original's frame)
        private static bool Argument(string name) => name is "count" or "camera_x" or "camera_y" or "force" or "extra" or "actor_near" or "command_far"
            || name.StartsWith("command_", StringComparison.Ordinal);

        private static void Check(List<string> differences, string what, long ours, long theirs)
        {
            if (ours != theirs)
            {
                differences.Add($"{what} = {ours} (original {theirs})");
            }
        }

        private bool Has(string name) => _input.TryGetProperty(name, out _);

        private int Int(string name) => _values.Int(_input, name);

        private long Long(string name) => _values.Ints(_input, name)[0];

        private long Long(JsonElement state, string name) => _values.Ints(state, name)[0];
    }
}
