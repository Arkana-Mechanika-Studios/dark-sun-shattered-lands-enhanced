using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Tests;

/// <summary>The per-target engine's own part: the deferred stack, the duration, the save and the damage adjustment, the early returns of the body.</summary>
public sealed class PowerCoreTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;

    private sealed class Fixture
    {
        public byte[] Combat { get; } = new byte[8 * CombatStride];
        public byte[] Characters { get; } = new byte[8 * CharacterStride];
        public byte[] Items { get; } = new byte[8 * 21];
        public byte[] Templates { get; } = new byte[8 * 20];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public byte[] Descriptors { get; } = new byte[196 * 32];
        public GameWorld World { get; }

        public Fixture()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, CombatStride, 25, CharacterStride, 20]),
                Catalog, [Items, Combat, new byte[25 * 8], Characters, Templates]);
            World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
                new TriggerTable(8), new LoggedScriptWorld(_ => { }))
            {
                Effects = new ActorEffects(new EffectTable(), UnportedEffectServices.Instance),
            };
            World.PowerTable = ExecutablePowerTable.FromRecords(Descriptors);
        }

        public void Combatant(int handle, int index, int hitPoints, int status = 1, int race = 0)
        {
            Catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)index);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(index * CombatStride), (short)hitPoints);
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(index * CombatStride + 4), (short)index);
            Combat[index * CombatStride + 28] = (byte)status;
            Characters[index * CharacterStride + 24] = (byte)race;
        }

        // the table copies the records: a change to a descriptor is loaded again
        public Span<byte> Descriptor(int index)
        {
            World.PowerTable = ExecutablePowerTable.FromRecords(Descriptors);
            return Descriptors.AsSpan(index * 32, 32);
        }

        public void Load() => World.PowerTable = ExecutablePowerTable.FromRecords(Descriptors);
    }

    [Fact]
    public void TheDeferredStackIsLastInFirstOutWithTheOriginalsRecordLayout()
    {
        var f = new Fixture();
        var engine = f.World.Powers;
        Assert.Equal(-1, engine.DeferredTop);
        engine.EnqueueCast(1, 2, 3, 4);
        engine.EnqueueCore(5, 6, 7, 0x40, 9, 8, 6, 2);
        Assert.Equal(1, engine.DeferredTop);
        var cast = engine.DeferredRecord(0);
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(cast));
        Assert.Equal(4, cast[12]);
        var core = engine.DeferredRecord(1);
        Assert.Equal(0x40, BinaryPrimitives.ReadInt16LittleEndian(core[6..]));
        Assert.Equal(9, BinaryPrimitives.ReadInt16LittleEndian(core[8..]));
        Assert.Equal(8, BinaryPrimitives.ReadInt16LittleEndian(core[10..]));
        Assert.Equal(6, core[12]);
        Assert.Equal(2, core[13]);
        // a tag the dispatch does not know is skipped, but the top still goes down
        engine.SetDeferredTag(1, 7);
        engine.SetDeferredTag(0, 7);
        engine.DrainDeferred();
        Assert.Equal(-1, engine.DeferredTop);
    }

    [Fact]
    public void AFullDeferredStackFaultsWhereTheOriginalRecursesWithoutEnd()
    {
        var f = new Fixture();
        for (var i = 0; i < 6; i++)
        {
            f.World.Powers.QueueNullCast(1, 2);
        }
        Assert.Throws<ScriptFatalException>(() => f.World.Powers.QueueSelfCast(3));
    }

    [Fact]
    public void QueueSelfCastPushesDescriptor191AtLevel6()
    {
        var f = new Fixture();
        f.World.Powers.QueueSelfCast(3);
        var record = f.World.Powers.DeferredRecord(0);
        Assert.Equal(3, BinaryPrimitives.ReadInt16LittleEndian(record));
        Assert.Equal(3, BinaryPrimitives.ReadInt16LittleEndian(record[2..]));
        Assert.Equal(191, BinaryPrimitives.ReadInt16LittleEndian(record[4..]));
        Assert.Equal(6, record[12]);
    }

    [Fact]
    public void TheDurationScalesWithTheLevelAndCapsAt32767()
    {
        var f = new Fixture();
        var d = f.Descriptor(5);
        BinaryPrimitives.WriteInt16LittleEndian(d[5..], 10);
        BinaryPrimitives.WriteInt16LittleEndian(d[7..], 2);
        d[0x1D] = 1;
        f.Load();
        Assert.Equal(120, f.World.Powers.Duration(5, 6));
        // a level of 0 counts as 1
        Assert.Equal(20, f.World.Powers.Duration(5, 0));
        d[0x1D] = 2;
        f.Load();
        Assert.Equal(60, f.World.Powers.Duration(5, 6));
        BinaryPrimitives.WriteInt16LittleEndian(d[7..], 2000);
        f.Load();
        Assert.Equal(0x7FFF, f.World.Powers.Duration(5, 6));
        BinaryPrimitives.WriteInt16LittleEndian(d[7..], -9999);
        f.Load();
        Assert.Equal(-9999, f.World.Powers.Duration(5, 6));
        Assert.Equal(0, f.World.Powers.Duration(-1, 6));
    }

    [Fact]
    public void ADescriptorWithoutASaveOrAHelplessTargetNeverSaves()
    {
        var f = new Fixture();
        f.Combatant(2, 2, 10);
        f.Combatant(3, 3, 10, status: 3);
        f.Descriptor(5)[31] = 0;
        f.Load();
        Assert.False(f.World.Powers.Save(2, 3, 5, 6));
        f.Descriptor(5)[31] = 1 | 6 << 5;
        f.Load();
        Assert.False(f.World.Powers.Save(2, 3, 5, 6));
        f.Descriptor(5)[31] = 1;
        f.Load();
        Assert.False(f.World.Powers.Save(3, 2, 5, 6));
    }

    [Fact]
    public void ASaveRollsOneD20AndTheThresholdDecides()
    {
        var f = new Fixture();
        f.Combatant(2, 2, 10);
        f.Combatant(3, 3, 10);
        f.Descriptor(5)[31] = 1;
        f.Load();
        // category 0 maps to the save byte +55: with a threshold of 0 every roll but a natural 1 saves, with 255 only a natural 20
        f.Characters[2 * CharacterStride + 55] = 0;
        var saves = 0;
        for (var i = 0; i < 200; i++)
        {
            saves += f.World.Powers.Save(2, 3, 5, 6) ? 1 : 0;
        }
        Assert.InRange(saves, 170, 199);
        f.Characters[2 * CharacterStride + 55] = 255;
        saves = 0;
        for (var i = 0; i < 400; i++)
        {
            saves += f.World.Powers.Save(2, 3, 5, 6) ? 1 : 0;
        }
        Assert.InRange(saves, 1, 60);
    }

    [Fact]
    public void TheDamageAdjustmentFollowsTheCasesOfSub81FE9()
    {
        var f = new Fixture();
        f.Combatant(2, 2, 10);
        f.Combatant(3, 3, 10);
        var clear = ActorConditions.FromBytes(new byte[10]);
        var engine = f.World.Powers;
        Assert.Equal(7, engine.AdjustDamage(7, 99, 2, 3, clear, 0, 1, 0));
        // a helpless target (status 3) takes the auxiliary
        f.Combat[2 * CombatStride + 28] = 3;
        Assert.Equal(99, engine.AdjustDamage(7, 99, 2, 3, clear, 0, 1, 0));
        f.Combat[2 * CombatStride + 28] = 1;
        // descriptor 75 doubles against race 9
        f.Characters[2 * CharacterStride + 24] = 9;
        Assert.Equal(14, engine.AdjustDamage(7, 99, 2, 3, clear, 0, 75, 0));
        // mask bits 0x38 with condition 0x10 of byte 0 take 2 off, and a negative result is 0
        var bits = new byte[10];
        bits[0] = 0x10;
        var cold = ActorConditions.FromBytes(bits);
        Assert.Equal(5, engine.AdjustDamage(7, 99, 2, 3, cold, 0x08, 1, 0));
        Assert.Equal(0, engine.AdjustDamage(1, 99, 2, 3, cold, 0x08, 1, 0));
        // an unsaved mask 0x0800 is the hit points + 10; a save keeps the damage
        Assert.Equal(20, engine.AdjustDamage(7, 99, 2, 3, clear, 0x800, 1, 0));
        Assert.Equal(7, engine.AdjustDamage(7, 99, 2, 3, clear, 0x800, 1, 1));
    }

    [Fact]
    public void TheBodyReturnsAtOnceForAHiddenIconAndDescriptor192()
    {
        var f = new Fixture();
        f.Combatant(2, 2, 10);
        f.Combatant(3, 3, 10);
        BinaryPrimitives.WriteInt16LittleEndian(f.Combat.AsSpan(2 * CombatStride + 22), 41);
        ushort damage = 5;
        Assert.Equal(PowerResult.None, f.World.Powers.Resolve(new PowerHit(2, 3, -1, 0, 10, 0, 0, 1, 99, 1, 1), ref damage));
        Assert.Equal(PowerResult.None, f.World.Powers.Resolve(new PowerHit(3, 2, 192, 0, 0, 0, 0, 1, 99, 1, 1), ref damage));
        Assert.Equal(10, BinaryPrimitives.ReadInt16LittleEndian(f.Combat.AsSpan(2 * CombatStride)));
    }

    [Fact]
    public void ThePowerKindIsTheLowTwoBitsOfByteZero()
    {
        var f = new Fixture();
        f.Descriptor(9)[0] = 0x0E;
        f.Load();
        var effects = new PowerEffects(f.World);
        Assert.Equal(2, effects.PowerKind(9));
        Assert.Equal(4, effects.PowerKind(-1));
    }
}
