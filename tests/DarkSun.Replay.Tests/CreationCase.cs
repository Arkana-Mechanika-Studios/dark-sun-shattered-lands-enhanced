using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;
using DarkSun.Content.Scripting;
using DarkSun.Core.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.World;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The world a captured actor-creation call started in, rebuilt from the cells the case projects (the maintainers' notes (not published),
/// oracle/contracts/actor_creation): the object catalog and pools, the free lists, the actor table, the visible
/// objects and the animation cache. It compares the state after the C# call with the case's expected state, cell by cell:
/// a cell the C# models must be equal; a cell it does not model must be unchanged by the original too, else it is named as
/// one the C# has no counterpart for (the case is then not a pass, however well the modelled cells agree).
/// </summary>
internal sealed class CreationCase
{
    private const int ItemCapacity = 400;
    private const int CombatCapacity = 42;
    private const int CharacterCapacity = 17;
    private const int ItemTemplateField = 4;

    private readonly ScriptLibrary _library;
    private readonly Dictionary<string, (Func<long> Get, int Width)> _words = [];
    private readonly Dictionary<string, (int Linear, int Size)> _map;
    private readonly List<(int Linear, byte[] Bytes)> _regions = [];
    private readonly Dictionary<int, Func<int>> _ds = [];

    public CreationCase(JsonElement c, FixtureValues values, ObjectLayout layout, IResourceSource resources, ScriptLibrary library)
    {
        (Case, Values, Layout, Resources, _library) = (c, values, layout, resources, library);
        Input = c.GetProperty("input");
        Expected = c.GetProperty("expected").GetProperty("state");
        Memory = new CaseMemory(c, Input, values);
        _map = c.GetProperty("memory_map").EnumerateArray().ToDictionary(m => m.GetProperty("name").GetString()!,
            m => (m.GetProperty("linear").GetInt32(), m.GetProperty("size").GetInt32()));
        Cells = CaseStore.ObjectCells(c);
        Store = BuildStore();
        FreeLists = BuildFreeLists();
        Pools = new RecordPools(Store)
        {
            ItemFreeHead = (short)Ints("free_lists")[3],
            CombatSlot = Has("rdff_combat_slot") ? Int("rdff_combat_slot") : 0,
            ReclaimBudget = Has("rdff_priority") ? Int("rdff_priority") : 0,
            Difficulty = Has("difficulty") ? Int("difficulty") : 1,
        };
        Graphs = new ObjectGraphs(Store, FreeLists, Pools);
        Slots = new ItemSlots(Pools, Graphs);
        Instantiator = new RdffInstantiator(Store, FreeLists, Pools, Graphs, Slots, resources, NoReclaimer.Instance, new PathTable());
        BuildWorld();
        Instantiator.Root = Has("rdff_root") ? Int("rdff_root") : ObjectStore.NoObject;
        Model("rdff_root", () => Instantiator.Root, 2);
        if (Has("field_format"))
        {
            Store.LastType = (byte)Int("field_format");
        }
        if (Has("field_state"))
        {
            var state = Values.Bytes(Input, "field_state");
            Store.LastError = BinaryPrimitives.ReadInt16LittleEndian(state.AsSpan(8));
            Store.LastField = CaseStore.FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(state), Input, Values, Layout);
        }
        Ds(0x4C48, () => FreeLists.Count(CatalogList.Reserved), FreeLists.SetCount, CatalogList.Reserved);
        Ds(0x4C4A, () => FreeLists.Count(CatalogList.Actors), FreeLists.SetCount, CatalogList.Actors);
        Model("rdff_combat_slot", () => Pools.CombatSlot, 2);
        Model("rdff_priority", () => Pools.ReclaimBudget, 2);
        Model("difficulty", () => Pools.Difficulty, 2);
    }

    public JsonElement Case { get; }

    public FixtureValues Values { get; }

    public ObjectLayout Layout { get; }

    public JsonElement Input { get; }

    public JsonElement Expected { get; }

    public CaseMemory Memory { get; }

    public (string Name, int Kind, int Index, int Field)[] Cells { get; }

    public ObjectStore Store { get; }

    public CatalogFreeLists FreeLists { get; }

    public RecordPools Pools { get; }

    public ObjectGraphs Graphs { get; }

    public ItemSlots Slots { get; }

    public RdffInstantiator Instantiator { get; }

    public IResourceSource Resources { get; }

    public ActorTable Actors { get; private set; } = null!;

    public VisibleObjects Visible { get; private set; } = null!;

    public AnimationCache Cache { get; private set; } = null!;

    public ActorAnimations Animations { get; private set; } = null!;

    public ActorAnimationBinding Binding { get; private set; } = null!;

    public WorldRegisters Registers { get; } = new();

    public OrderTable Orders { get; } = new();

    public OrderSlotResolver Resolver { get; private set; } = null!;

    public GameWorld World { get; private set; } = null!;

    public TileOccupancy Occupancy { get; private set; } = null!;

    public ActorBuilder Builder { get; private set; } = null!;

    public ActorCreation Creation { get; private set; } = null!;

    private static readonly Regex ActorKey = new(@"^actor_(\d+)_(.+)$", RegexOptions.Compiled);
    private static readonly Regex DestinationKey = new(@"^destination_actor_(.+)$", RegexOptions.Compiled);
    private static readonly Regex VisibleKey = new(@"^visible_(\d+)_(x|y|z|flags|actor)$", RegexOptions.Compiled);
    private static readonly Regex CacheKey = new(@"^animation_cache_(\d+)_(references|resource|commands_pointer|command_count)$", RegexOptions.Compiled);

    /// <summary>The actor table, the visible objects and the animation cache, as the case recorded them, and the services over them.</summary>
    private void BuildWorld()
    {
        var records = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        var visibleRecords = new byte[VisibleObjects.Capacity * VisibleObjects.RecordSize];
        foreach (var cell in Input.EnumerateObject())
        {
            if (DestinationKey.Match(cell.Name) is { Success: true } d && CaseStore.ActorFields.TryGetValue(d.Groups[1].Value, out var g))
            {
                CaseStore.Write(records.AsSpan(ActorAt(Ints("actor_far")[0]) * ActorTable.RecordSize + g.Offset), g.Width, Ints(cell.Name)[0]);
            }
            else if (ActorKey.Match(cell.Name) is { Success: true } a && CaseStore.ActorFields.TryGetValue(a.Groups[2].Value, out var f))
            {
                CaseStore.Write(records.AsSpan(int.Parse(a.Groups[1].Value) * ActorTable.RecordSize + f.Offset), f.Width, Ints(cell.Name)[0]);
            }
            else if (VisibleKey.Match(cell.Name) is { Success: true } v)
            {
                var (width, offset) = VisibleField(v.Groups[2].Value);
                CaseStore.Write(visibleRecords.AsSpan(int.Parse(v.Groups[1].Value) * VisibleObjects.RecordSize + offset), width, Ints(cell.Name)[0]);
            }
        }
        Actors = new ActorTable(records);
        Visible = new VisibleObjects(visibleRecords) { Count = Has("visible_count") ? Int("visible_count") : 0 };
        Model("visible_count", () => Visible.Count, 2);
        Animations = new ActorAnimations(Actors, NullRequestHost.Instance)
        {
            CommandsEnabled = !Has("actors_enabled") || Int("actors_enabled") != 0,
            ResourcesEnabled = !Has("animation_enabled") || Int("animation_enabled") != 0,
            Clock = Has("ds_11d6") ? (uint)BitConverter.ToInt32(Memory.Read(DataSegment + 0x11D6, 4)) : 0,
        };
        Cache = new AnimationCache(Resources, Animations);
        for (var slot = 0; slot < AnimationCache.Slots; slot++)
        {
            if (Has($"animation_cache_{slot}_references"))
            {
                Cache.Set(slot, (byte)Int($"animation_cache_{slot}_references"), (ushort)Int($"animation_cache_{slot}_resource"),
                    Int($"animation_cache_{slot}_commands_pointer") != 0 ? [] : null, (ushort)Int($"animation_cache_{slot}_command_count"));
            }
        }
        if (Has("animation_headers_pointer"))
        {
            var headers = CaseMemory.Linear(Ints("animation_headers_pointer")[0]);
            Memory.Read(headers, Cache.Headers.Length).CopyTo(Cache.Headers, 0);
            ModelRegion(headers, Cache.Headers);
        }
        foreach (var slot in Enumerable.Range(0x20, 13).Where(s => Has($"name_{s:x2}")))
        {
            Registers.Write(slot, Int($"name_{slot:x2}"));
            var captured = slot;
            Model($"name_{slot:x2}", () => Registers.Read(captured), captured is 0x29 or 0x2A ? 4 : 2);
        }
        Binding = new ActorAnimationBinding(Actors, Cache, Animations);
        Resolver = new OrderSlotResolver(Store, Actors, Orders, FreeLists, Visible, Registers, NoEffectReferences.Instance);
        Occupancy = new TileOccupancy(Store, Actors, () => null);
        Builder = new ActorBuilder(Store, Actors, Visible, FreeLists, Resolver, Resources, Instantiator, Binding, Animations, Cache, Pools,
            NoReclaimer.Instance);
        World = new GameWorld(Store, Actors, Registers, new TriggerTable(0), new NoWorld(), Resolver);
        var machine = new ScriptMachine(_library, new ScriptHost(Registers, Store, new NoText(), World, () => throw new NotSupportedException("rand")));
        Creation = new ActorCreation(Builder, Actors, Visible, Store, Occupancy, Registers, NoReclaimer.Instance,
            new ScriptArrivalEvents(new ScriptEvents(machine, World), NoArrivalEvents.Instance));
    }

    /// <summary>The cloning service over this case's world, on a map.</summary>
    public ActorCloning BuildCloning(RegionGrid? map)
    {
        var viewport = new Viewport(Actors, NullRequestHost.Instance)
        {
            X = Has("ds_1178") ? BitConverter.ToInt16(Memory.Read(DataSegment + 0x1178, 2)) : (short)0,
            Y = Has("ds_1178") ? BitConverter.ToInt16(Memory.Read(DataSegment + 0x117A, 2)) : (short)0,
        };
        World.Map = map;
        var factory = new ActorFactory(Instantiator, Graphs, Store, Creation, NoReclaimer.Instance);
        var cloning = new ActorCloning(FreeLists, Resolver, Registers, new PlacementSearch(() => World.Map, viewport, World.Obstructed), factory);
        World.Cloning = cloning;
        return cloning;
    }

    /// <summary>The actor whose record a far pointer points at.</summary>
    public int ActorAt(long far) => _map.Where(m => ActorKey.IsMatch(m.Key) && m.Key.EndsWith("_flags", StringComparison.Ordinal)
        && m.Value.Linear == CaseMemory.Linear(far)).Select(m => int.Parse(ActorKey.Match(m.Key).Groups[1].Value)).First();

    private static (int Width, int Offset) VisibleField(string name) => name switch
    {
        "x" => (2, 0),
        "y" => (2, 2),
        "z" => (1, 4),
        "flags" => (1, 5),
        _ => (2, 6),
    };

    private bool CompareWorld(List<string> differences, string name)
    {
        if (DestinationKey.Match(name) is { Success: true } d && CaseStore.ActorFields.TryGetValue(d.Groups[1].Value, out var g))
        {
            var at = ActorAt(Ints("actor_far")[0]) * ActorTable.RecordSize + g.Offset;
            CheckWord(differences, name, CaseStore.Read(Actors.Records.Slice(at, g.Width), g.Width, signed: false), g.Width);
            return true;
        }
        if (ActorKey.Match(name) is { Success: true } a && CaseStore.ActorFields.TryGetValue(a.Groups[2].Value, out var f))
        {
            var at = int.Parse(a.Groups[1].Value) * ActorTable.RecordSize + f.Offset;
            CheckWord(differences, name, CaseStore.Read(Actors.Records.Slice(at, f.Width), f.Width, signed: false), f.Width);
            return true;
        }
        if (VisibleKey.Match(name) is { Success: true } v)
        {
            var (width, offset) = VisibleField(v.Groups[2].Value);
            var at = int.Parse(v.Groups[1].Value) * VisibleObjects.RecordSize + offset;
            CheckWord(differences, name, CaseStore.Read(Visible.Records.Slice(at, width), width, signed: false), width);
            return true;
        }
        if (CacheKey.Match(name) is { Success: true } c)
        {
            var slot = int.Parse(c.Groups[1].Value);
            switch (c.Groups[2].Value)
            {
                case "references":
                    CheckWord(differences, name, Cache.References(slot), 1);
                    break;
                case "resource":
                    CheckWord(differences, name, Cache.Resource(slot), 2);
                    break;
                case "command_count":
                    CheckWord(differences, name, Cache.CommandCount(slot), 2);
                    break;
                default:
                    // the stream's address is the DOS heap's; only whether the slot holds one is modelled
                    if ((ExpectedInts(name)[0] != 0) != (Cache.Commands(slot) is not null))
                    {
                        differences.Add($"{name}: the slot {(Cache.Commands(slot) is null ? "holds no stream" : "holds a stream")} (original {ExpectedInts(name)[0]:X})");
                    }
                    break;
            }
            return true;
        }
        return false;
    }

    /// <summary>The linear address of DGROUP, found from the cells the case names by their DS offsets.</summary>
    public int DataSegment => _map.Where(m => m.Key.StartsWith("ds_", StringComparison.Ordinal))
        .Select(m => m.Value.Linear - Convert.ToInt32(m.Key[3..], 16)).DefaultIfEmpty(-1).First();

    /// <summary>
    /// The type the function's contract declares for its return value (i8, u8, i16, u16, i32, u32): the C# result is compared after
    /// being cut to that type, as the original's AX or AL is (the maintainers' notes (not published), semantic returns).
    /// </summary>
    public string? ReturnType { get; init; }

    /// <summary>The expected return value of the call, when the function returns one.</summary>
    public long? Returned => Case.GetProperty("expected").TryGetProperty("return_value", out var value) && value.ValueKind == JsonValueKind.Number
        ? value.GetInt64() : null;

    /// <summary>The linear address and size of a cell of the case's memory map.</summary>
    public (int Linear, int Size) Cell(string name) => _map[name];

    /// <summary>
    /// Declares an argument word of the call as modelled by the value the C# leaves in it (the original's callee stores its
    /// result over its stack argument), together with the stack cell the case projects around it: the rest of that cell must be
    /// unchanged.
    /// </summary>
    public void ModelStackArgument(string argument, Func<long> get)
    {
        Model(argument, get, 2);
        var at = Cell(argument).Linear;
        foreach (var (name, (linear, size)) in _map.Where(m => m.Key != argument && m.Value.Linear <= at && at + 2 <= m.Value.Linear + m.Value.Size))
        {
            if (!_stackCells.TryGetValue(linear, out var bytes))
            {
                _stackCells[linear] = bytes = Memory.Read(linear, size);
                ModelRegion(linear, bytes);
            }
            _stackWords.Add((linear, bytes, at - linear, get));
        }
    }

    /// <summary>Several argument words at once (the line walk's six endpoint words); the stack cell around them is checked once.</summary>
    public void ModelStackArguments(params (string Argument, Func<long> Get)[] arguments)
    {
        foreach (var (argument, get) in arguments)
        {
            ModelStackArgument(argument, get);
        }
    }

    private readonly List<(int Linear, byte[] Bytes, int At, Func<long> Word)> _stackWords = [];

    private readonly Dictionary<int, byte[]> _stackCells = [];

    public bool Has(string name) => Input.TryGetProperty(name, out _);

    private bool ExpectedHas(string name) => Expected.TryGetProperty(name, out _);

    private readonly Dictionary<string, long[]> _inputInts = [];
    private readonly Dictionary<string, long[]> _expectedInts = [];

    public int Int(string name) => (int)Ints(name)[0];

    /// <summary>A cell of the input state (read once: a recipe is rebuilt and hash-checked each time it is read).</summary>
    public long[] Ints(string name) => _inputInts.TryGetValue(name, out var ints) ? ints : _inputInts[name] = Values.Ints(Input, name);

    public long[] ExpectedInts(string name) => _expectedInts.TryGetValue(name, out var ints) ? ints : _expectedInts[name] = Values.Ints(Expected, name);

    /// <summary>Declares that a cell is modelled: its value is read from the C# state and compared with the original's.</summary>
    public void Model(string name, Func<long> get, int width) => _words[name] = (get, width);

    /// <summary>Declares a word of the data segment as modelled: it is set from the case's memory and compared by its DS offset.</summary>
    private void Ds<T>(int offset, Func<int> get, Action<T, int> set, T argument)
    {
        _ds[offset] = get;
        if (DataSegment >= 0 && Memory.Covers(DataSegment + offset, 2))
        {
            set(argument, BitConverter.ToUInt16(Memory.Read(DataSegment + offset, 2)));
        }
    }

    /// <summary>
    /// Declares a buffer the C# works on as modelled: every cell of the case that lies inside it (by linear address) is compared
    /// with the buffer's bytes at that place.
    /// </summary>
    public void ModelRegion(int linear, byte[] buffer) => _regions.Add((linear, buffer));

    /// <summary>
    /// Compares the state after the call. <paramref name="returned"/> is the C# result; the original's is the case's.
    /// </summary>
    /// <returns>the cells that differ, and the cells the original changed that the C# has no counterpart for</returns>
    public Outcome Compare(long? returned, Func<string, bool>? ignore = null)
    {
        var (differences, unmodelled) = (new List<string>(), new List<string>());
        foreach (var (_, bytes, at, word) in _stackWords)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(at, 2), (short)word());
        }
        if (returned is { } r && Returned is { } expectedReturn && Typed(r) != Typed(expectedReturn))
        {
            differences.Add($"returned {Typed(r)} (original {Typed(expectedReturn)})");
        }
        foreach (var cell in Expected.EnumerateObject())
        {
            var name = cell.Name;
            if (ignore?.Invoke(name) == true)
            {
                continue;
            }
            if (_words.TryGetValue(name, out var word))
            {
                CheckWord(differences, name, word.Get(), word.Width);
            }
            else if (CompareRegion(differences, name) || CompareDs(differences, name) || CompareWorld(differences, name))
            {
            }
            else if (CompareTyped(differences, name))
            {
            }
            else if (!Has(name) || !Ints(name).SequenceEqual(ExpectedInts(name)))
            {
                unmodelled.Add(name);
            }
        }
        return new Outcome(differences, unmodelled);
    }

    /// <summary>A value as the contract's return type holds it.</summary>
    public long Typed(long value) => ReturnType switch
    {
        "i8" => (sbyte)value,
        "u8" => (byte)value,
        "i16" => (short)value,
        "u16" => (ushort)value,
        "i32" => (int)value,
        "u32" => (uint)value,
        _ => value,
    };

    private bool CompareRegion(List<string> differences, string name)
    {
        if (!_map.TryGetValue(name, out var cell))
        {
            return false;
        }
        foreach (var (linear, bytes) in _regions)
        {
            if (cell.Linear >= linear && cell.Linear + cell.Size <= linear + bytes.Length)
            {
                var theirs = CaseMemory.CellBytes(ExpectedInts(name), cell.Size);
                var ours = bytes.AsSpan(cell.Linear - linear, cell.Size);
                if (!ours.SequenceEqual(theirs))
                {
                    differences.Add($"{name} = {Convert.ToHexString(ours)} (original {Convert.ToHexString(theirs)})");
                }
                return true;
            }
        }
        return false;
    }

    // a cell named by its DS offset whose words are all modelled
    private bool CompareDs(List<string> differences, string name)
    {
        if (!name.StartsWith("ds_", StringComparison.Ordinal) || !_map.TryGetValue(name, out var cell))
        {
            return false;
        }
        var offset = Convert.ToInt32(name[3..], 16);
        if (cell.Size % 2 != 0 || Enumerable.Range(0, cell.Size / 2).Any(w => !_ds.ContainsKey(offset + 2 * w)))
        {
            return false;
        }
        var theirs = CaseMemory.CellBytes(ExpectedInts(name), cell.Size);
        for (var w = 0; w < cell.Size / 2; w++)
        {
            var ours = (ushort)_ds[offset + 2 * w]();
            if (ours != BitConverter.ToUInt16(theirs, 2 * w))
            {
                differences.Add($"DS:{offset + 2 * w:X4} = {ours} (original {BitConverter.ToUInt16(theirs, 2 * w)})");
            }
        }
        return true;
    }

    /// <summary>Cells the typed models compare themselves: the catalog, the free lists, the object records.</summary>
    private bool CompareTyped(List<string> differences, string name)
    {
        if (name == "object_catalog")
        {
            var theirs = Values.Bytes(Expected, name);
            for (var handle = 0; handle < theirs.Length / 3; handle++)
            {
                if (!Store.Catalog.Slice(handle * 3, 3).SequenceEqual(theirs.AsSpan(handle * 3, 3)))
                {
                    differences.Add($"catalog handle {handle} = {Convert.ToHexString(Store.Catalog.Slice(handle * 3, 3))} " +
                        $"(original {Convert.ToHexString(theirs.AsSpan(handle * 3, 3))})");
                }
            }
            return true;
        }
        if (name == "field_format")
        {
            CheckWord(differences, name, Store.LastType, 1);
            return true;
        }
        if (name == "field_state")
        {
            var state = Values.Bytes(Expected, name);
            var before = Values.Bytes(Input, name);
            CheckWord(differences, "field error DS:42D0", Store.LastError, 2, BinaryPrimitives.ReadInt16LittleEndian(state.AsSpan(8)));
            var theirs = CaseStore.FieldAt(BinaryPrimitives.ReadUInt32LittleEndian(state), Input, Values, Layout);
            if (theirs != Store.LastField)
            {
                differences.Add($"last field {Store.LastField} (original {theirs})");
            }
            if (!state.AsSpan(4, 4).SequenceEqual(before.AsSpan(4, 4)))
            {
                differences.Add("DS:42CC changed in the original");
            }
            return true;
        }
        if (name == "free_lists")
        {
            var free = ExpectedInts(name);
            CheckWord(differences, "free list DS:4D70", FreeLists.Head(CatalogList.OrderSlots), 2, free[0]);
            CheckWord(differences, "free list DS:4D72", FreeLists.Head(CatalogList.Reserved), 2, free[1]);
            CheckWord(differences, "free list DS:4D74", FreeLists.Head(CatalogList.Actors), 2, free[2]);
            CheckWord(differences, "item free list DS:4D76", Pools.ItemFreeHead, 2, free[3]);
            return true;
        }
        return false;
    }

    private void CheckWord(List<string> differences, string name, long ours, int width, long? theirs = null)
    {
        var expected = theirs ?? ExpectedInts(name)[0];
        var mask = width >= 8 ? -1L : (1L << (8 * width)) - 1;
        if ((ours & mask) != (expected & mask))
        {
            differences.Add($"{name} = {ours & mask} (original {expected & mask})");
        }
    }

    /// <summary>
    /// The object store: the catalog the case recorded and the five pools at the capacities of the game, read from the memory the
    /// case recorded (by the pools' own addresses, so the typed record cells and the raw slices between them are both in it).
    /// </summary>
    private ObjectStore BuildStore()
    {
        var catalog = Values.Bytes(Input, "object_catalog");
        var pools = new byte[]?[ObjectLayout.Kinds];
        int[] capacity = [ItemCapacity, CombatCapacity, 1, CharacterCapacity, 1];
        for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
        {
            var referenced = Enumerable.Range(0, catalog.Length / 3).Where(h => catalog[h * 3] == kind)
                .Select(h => (int)BinaryPrimitives.ReadInt16LittleEndian(catalog.AsSpan(h * 3 + 1))).Where(i => i is >= 0 and < 4096)
                .Concat(Cells.Where(x => x.Kind == kind && x.Index < 4096).Select(x => x.Index)).DefaultIfEmpty(0).Max() + 1;
            var length = Math.Max(capacity[kind - 1], referenced) * Layout.Stride((ObjectKind)kind);
            var start = Has($"pool_{kind}_pointer") ? CaseMemory.Linear(Ints($"pool_{kind}_pointer")[0]) : -1;
            if (kind == (int)ObjectKind.ItemTemplate)
            {
                // the template an item record names (field 4), before or after the call, has its flag byte among the recorded cells
                var named = Cells.Where(x => x.Kind == (int)ObjectKind.Item && x.Field == ItemTemplateField).Select(x => x.Name)
                    .SelectMany(n => new[] { Has(n) ? Ints(n)[0] : -1, ExpectedHas(n) ? ExpectedInts(n)[0] : -1 })
                    .Where(i => i is >= 0 and < 4096).DefaultIfEmpty(-1).Max();
                length = Math.Max(length, ((int)named + 1) * Layout.Stride((ObjectKind)kind));
            }
            pools[kind - 1] = start >= 0 ? Memory.Read(start, length) : new byte[length];
            if (start >= 0)
            {
                ModelRegion(start, pools[kind - 1]!);
            }
        }
        return new ObjectStore(Layout, catalog, pools);
    }

    private CatalogFreeLists BuildFreeLists()
    {
        var lists = new CatalogFreeLists(Store);
        var heads = Ints("free_lists");
        lists.SetHead(CatalogList.OrderSlots, (int)heads[0]);
        lists.SetHead(CatalogList.Reserved, (int)heads[1]);
        lists.SetHead(CatalogList.Actors, (int)heads[2]);
        return lists;
    }

    /// <summary>What a comparison found.</summary>
    /// <param name="Differences">modelled cells whose values differ</param>
    /// <param name="Unmodelled">cells the original changed that the C# has no counterpart for</param>
    internal sealed record Outcome(List<string> Differences, List<string> Unmodelled)
    {
        public bool Passes => Differences.Count == 0 && Unmodelled.Count == 0;
    }
}
