using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Tests;

/// <summary>A small world for the effect, contact and burst tests: actors, visible objects, an effect list, descriptors and effect-visual rows.</summary>
internal sealed class ChampionRig
{
    public const int CombatStride = 58;
    public const int CharacterStride = 71;

    public byte[] Combat { get; } = new byte[8 * CombatStride];
    public byte[] Characters { get; } = new byte[8 * CharacterStride];
    public byte[] Items { get; } = new byte[16 * 21];
    public byte[] Templates { get; } = new byte[16 * 20];
    public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
    public byte[] Descriptors { get; } = new byte[196 * 32];
    public byte[] Visual { get; } = new byte[256 * 18];
    public byte[] Visible { get; } = new byte[VisibleObjects.Capacity * VisibleObjects.RecordSize];
    public EffectTable Table { get; } = new();
    public GameWorld World { get; }
    public RigServices Services { get; } = new();

    public ChampionRig()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, CombatStride, 25, CharacterStride, 20]),
            Catalog, [Items, Combat, new byte[25 * 8], Characters, Templates]);
        World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
            new TriggerTable(8), new LoggedScriptWorld(_ => { }))
        {
            Effects = new ActorEffects(Table, Services),
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
        };
        World.PowerTable = ExecutablePowerTable.FromRecords(Descriptors);
        World.Powers.GateTables = new PowerGateTables(Visual, new byte[0x400], new byte[0x200]);
    }

    /// <summary>Gives an actor record's byte.</summary>
    public void Actor(int handle, int offset, byte value) => World.Actors.RecordBytes(handle)[offset] = value;

    /// <summary>Sets a signed byte of an actor record.</summary>
    public void Actor(int handle, int offset, sbyte value) => World.Actors.RecordBytes(handle)[offset] = (byte)value;

    /// <summary>An actor that is an effect object of a kind with a size (half sizes +18 / +19) and the strength byte (+20).</summary>
    public void EffectObject(int handle, int kind, int halfWidth, int halfHeight, byte strength = 0)
    {
        Actor(handle, 14, (byte)kind);
        Actor(handle, 18, (sbyte)halfWidth);
        Actor(handle, 19, (sbyte)halfHeight);
        Actor(handle, 20, strength);
    }

    /// <summary>A combatant at a pixel position (a combat record and the actor's cached position) with an allegiance byte.</summary>
    public void Creature(int handle, int x, int y, int halfWidth = 8, int allegiance = 1)
    {
        Catalog[handle * 3] = (byte)ObjectKind.Combatant;
        BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)handle);
        Combat[handle * CombatStride + 29] = (byte)allegiance;
        World.Actors.SetCachedPosition(handle, (ushort)x, (ushort)y);
        Actor(handle, 18, (sbyte)halfWidth);
    }

    /// <summary>Sets the visible object records (x, y, owner) in order; the flags mark them in use.</summary>
    public void VisibleRecords(params (short X, short Y, short Owner)[] records)
    {
        Array.Clear(Visible);
        for (var i = 0; i < records.Length; i++)
        {
            var at = i * VisibleObjects.RecordSize;
            BinaryPrimitives.WriteInt16LittleEndian(Visible.AsSpan(at), records[i].X);
            BinaryPrimitives.WriteInt16LittleEndian(Visible.AsSpan(at + 2), records[i].Y);
            Visible[at + 5] = VisibleObjects.InUse;
            BinaryPrimitives.WriteInt16LittleEndian(Visible.AsSpan(at + 6), records[i].Owner);
        }
        World.Resolver.Visible.ReadPlacements(Visible);
    }

    /// <summary>Sets a byte of an effect-visual row (18 bytes a row).</summary>
    public void RowByte(int kind, int offset, byte value) => Visual[kind * 18 + offset] = value;

    /// <summary>Sets the power (word 0) and class (byte 2 low nibble) of a row.</summary>
    public void Row(int kind, short power, int cls)
    {
        BinaryPrimitives.WriteInt16LittleEndian(Visual.AsSpan(kind * 18), power);
        Visual[kind * 18 + 2] = (byte)cls;
    }

    /// <summary>The effect services of the rig: records what the list calls out to.</summary>
    internal sealed class RigServices : IEffectServices
    {
        public List<string> Calls { get; } = [];

        public int Clock => 0;

        public sbyte ClockDivisor => 1;

        public void ScheduleExpiry(int due, short owner, byte serial) => Calls.Add($"schedule {owner} {serial}");

        public void CancelExpiry(short owner, byte serial) => Calls.Add($"cancel {owner} {serial}");

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind) => Calls.Add($"before {actor} {kind}");

        public void Recalculate(short actor) => Calls.Add($"recalculate {actor}");

        public void RewriteTimedOwners(short oldHandle, short newHandle)
        {
        }
    }
}
