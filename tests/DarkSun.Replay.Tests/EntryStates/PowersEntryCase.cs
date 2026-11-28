using System.Text.Json;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The address -> C# field map of the Powers, PartyScreens and InventoryParts entry states (the recorded function entries): the typed cells the C# world
/// is built from, read only where the bundle observed them (<see cref="EntryRam.Read"/> refuses anything else), and the comparison of the
/// original's exit state with what the C# did. The cells (image segment:offset, runtime = segment + 0x810 paragraphs) are the recorded sessions / projection names:
/// the object catalog 3972:0C36 (3 bytes per handle), the pool pointers DS:1661 (characters, 71 bytes), DS:1665 (combat records, 58), the effect
/// list 3BF6:0106 with its count DS:1E24, the power descriptors 3CB4:0030 (32 bytes each), the power block 3FB9:0000 (1378 bytes), the party spell
/// bytes 3800:0168 (4 x 0x8A) and the region context 377E:0021.
/// </summary>
internal sealed class PowersEntryCase
{
    public const int Catalog = 0x3972 * 16 + 0xC36 + 0x8100;
    public const int CatalogHandles = ObjectStore.ReferenceHandle + 4;
    public const int CombatRecords = 42;
    public const int CharacterRecords = 20;
    public const int PowerBlockAt = 282512;

    private PowersEntryCase(EntryState state) => State = state;

    public EntryState State { get; }

    /// <summary>The stack words after the return address.</summary>
    public ushort[] Args { get; private init; } = [];

    /// <summary>The 16-bit result register the original left.</summary>
    public ushort Ax => (ushort)State.ReturnedEax;

    public EntryRam Ram => State.Entry;

    public static PowersEntryCase Load(EntryState state, int words)
    {
        var frame = state.Payload.GetProperty("stack_frame");
        var at = frame.GetProperty("ss").GetInt32() * 16 + frame.GetProperty("entry_sp").GetInt32();
        var returnBytes = frame.GetProperty("return_bytes").GetInt32();
        var args = new ushort[words];
        for (var i = 0; i < words; i++)
        {
            args[i] = (ushort)state.Entry.Integer(at + returnBytes + 2 * i, 2, false, $"argument {i}");
        }
        return new PowersEntryCase(state) { Args = args };
    }

    public static int Image(int segment, int offset) => Far.Image(segment, offset);

    public byte[] Bytes(int segment, int offset, int length, string what) => Ram.Read(Image(segment, offset), length, what);

    public int Word(int segment, int offset, string what) => (int)Ram.Integer(Image(segment, offset), 2, false, what);

    /// <summary>A world over typed cells; <paramref name="objects"/> loads the catalog and the combat and character pools, <paramref name="effects"/> the effect list.</summary>
    public GameWorld World(bool objects = false, bool effects = false)
    {
        var catalog = objects ? Ram.Read(Catalog, CatalogHandles * 3, "the object catalog") : new byte[CatalogHandles * 3];
        byte[]? combat = null, characters = null;
        if (objects)
        {
            // DS:1665 and DS:1661 are far pointer cells to the pools
            combat = Ram.Read(Far.Linear(Ram.Integer(Image(0x4356, 0x1665), 4, false, "DS:1665")), CombatRecords * 58, "the combat pool");
            characters = Ram.Read(Far.Linear(Ram.Integer(Image(0x4356, 0x1661), 4, false, "DS:1661")), CharacterRecords * 71, "the character pool");
        }
        var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [21, 58, 1, 71, 20]), catalog, [null, combat, null, characters, null]);
        ActorEffects? list = null;
        if (effects)
        {
            var table = new EffectTable(Ram.Read(Image(0x3BF6, 0x106), EffectTable.BlockSize + EffectTable.RecordSize, "the effect list"),
                (int)Ram.Integer(Image(0x4356, 0x1E24), 2, false, "the effect count DS:1E24"));
            list = new ActorEffects(table, UnportedEffectServices.Instance);
        }
        return new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { })) { Map = new RegionGrid(new byte[RegionGrid.Cells]), Effects = list };
    }

    /// <summary>The descriptors with the school masks 3FB9:019D (7 bytes per power) and the class masks 3800:0118 + 4 * class (classes -128..127), as the caster level reads them.</summary>
    public ExecutablePowerTable ExecutableTable() => ExecutablePowerTable.FromRecords(Descriptors(), Bytes(0x3FB9, 0x19D, 196 * 7, "the school masks"),
        Ram.Read(Image(0x3800, 0x118) - 128 * 4, 256 * 4, "the class masks"));

    /// <summary>
    /// A world with objects and the effect list as <see cref="World"/>, plus the game time (name slot 0x29 at 3781:035B, the divisor DS:9B70) and the two timed
    /// event queues (the far pointers DS:2FBE and DS:2FC2 to 100 and 50 rows of 17 bytes, the counts DS:2FC6 / DS:2FC8).
    /// </summary>
    public GameWorld TimedWorld()
    {
        var world = World(objects: true, effects: true);
        if ((sbyte)Ram.Integer(Image(0x4356, 0x9B70), 1, true, "the clock divisor DS:9B70") != world.Time.Divisor)
        {
            throw new InvalidOperationException("the clock divisor of the state is not the C# constant");
        }
        world.Registers.Time = (int)Ram.Integer(Image(0x3781, 0x35B), 4, true, "the game time");
        world.Time.Queue.Load(0, Ram.Read(Far.Linear(Ram.Integer(Image(0x4356, 0x2FBE), 4, false, "queue 0 pointer")), 100 * 17, "queue 0"), Word(0x4356, 0x2FC6, "queue 0 count"));
        world.Time.Queue.Load(1, Ram.Read(Far.Linear(Ram.Integer(Image(0x4356, 0x2FC2), 4, false, "queue 1 pointer")), 50 * 17, "queue 1"), Word(0x4356, 0x2FC8, "queue 1 count"));
        return world;
    }

    /// <summary>The cells the effect list, the timed queues and the pools hold after a call, for <see cref="Projection.Compare"/>.</summary>
    public void ProjectEffectsAndQueues(Projection p, GameWorld world, bool queues, byte[]? queue0 = null)
    {
        p.Cell("the effect list", Image(0x3BF6, 0x106), world.Effects!.Table.Bytes[..EffectTable.BlockSize].ToArray());
        p.Word("the effect count DS:1E24", Image(0x4356, 0x1E24), world.Effects.Table.Count);
        p.Cell("the combat pool", Far.Linear(Ram.Integer(Image(0x4356, 0x1665), 4, false, "DS:1665")), world.Objects.Pool(ObjectKind.Combatant)!.ToArray());
        p.Cell("the character pool", Far.Linear(Ram.Integer(Image(0x4356, 0x1661), 4, false, "DS:1661")), world.Objects.Pool(ObjectKind.Character)!.ToArray());
        if (queues)
        {
            p.Cell("timed queue 0", Far.Linear(Ram.Integer(Image(0x4356, 0x2FBE), 4, false, "queue 0 pointer")), queue0 ?? world.Time.Queue.Rows(0));
            p.Cell("timed queue 1", Far.Linear(Ram.Integer(Image(0x4356, 0x2FC2), 4, false, "queue 1 pointer")), world.Time.Queue.Rows(1));
            p.Word("timed queue 0 count DS:2FC6", Image(0x4356, 0x2FC6), world.Time.Queue.Count(0));
            p.Word("timed queue 1 count DS:2FC8", Image(0x4356, 0x2FC8), world.Time.Queue.Count(1));
        }
    }

    /// <summary>The power descriptors 3CB4:0030, 196 of 32 bytes.</summary>
    public byte[] Descriptors() => Bytes(0x3CB4, 0x30, 196 * 32, "the power descriptors");

    /// <summary>The 3FB9 power block placed where the executable image holds it (for <c>AiTables.FromExecutable</c>).</summary>
    public byte[] ExecutableWithPowerBlock()
    {
        var image = new byte[300_000];
        Bytes(0x3FB9, 0, 1378, "the power block").CopyTo(image, PowerBlockAt);
        return image;
    }

    /// <summary>
    /// The contract re-checked against the exit state: every recorded write has the captured before and after values, and no other observed byte
    /// outside the stack frame differs between entry and exit.
    /// </summary>
    public string? ExitProblem()
    {
        var allowed = new List<(int Start, int End)>();
        foreach (var (linear, before, after) in State.Writes())
        {
            if (!State.Entry.Bytes.AsSpan(linear, before.Length).SequenceEqual(before) || !State.Exit.Bytes.AsSpan(linear, after.Length).SequenceEqual(after))
            {
                return $"the recorded write at {linear:X5} does not match the entry/exit images";
            }
            allowed.Add((linear, linear + after.Length));
        }
        foreach (var range in State.Effects.GetProperty("stack_write_ranges").EnumerateArray())
        {
            allowed.Add((range[0].GetInt32(), range[0].GetInt32() + range[1].GetInt32()));
        }
        foreach (var range in State.Payload.GetProperty("exit").GetProperty("ram").GetProperty("observed_ranges").EnumerateArray())
        {
            var (start, end) = (range[0].GetInt32(), range[0].GetInt32() + range[1].GetInt32());
            for (var i = start; i < end; i++)
            {
                if (State.Entry.Bytes[i] != State.Exit.Bytes[i] && State.Entry.Covers(i, 1) && !allowed.Any(a => a.Start <= i && i < a.End))
                {
                    return $"observed byte {i:X5} changed ({State.Entry.Bytes[i]:X2} -> {State.Exit.Bytes[i]:X2}) outside the recorded writes";
                }
            }
        }
        return null;
    }
}
