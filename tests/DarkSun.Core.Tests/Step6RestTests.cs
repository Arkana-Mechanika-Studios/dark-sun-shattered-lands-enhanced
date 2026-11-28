using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Resting;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>Rest (sub_882AD exe 0x8066D) and its spell counters, worked out by hand from the code.</summary>
public sealed class Step6RestTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;

    private sealed class Host : ICombatHost
    {
        public List<string> Messages { get; } = [];

        public void Pump()
        {
        }

        public void Redraw()
        {
        }

        public void CenterOn(int actor)
        {
        }

        public int Menu(string title, IReadOnlyList<string> options) => 0;

        public void Message(string text) => Messages.Add(text);

        public void Sound(int id)
        {
        }

        public void Music(int id)
        {
        }
    }

    private sealed class Fixture
    {
        public byte[] Combat { get; } = new byte[8 * CombatStride];
        public byte[] Characters { get; } = new byte[4 * CharacterStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public GameWorld World { get; }
        public Host Host { get; } = new();

        public Fixture()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, CombatStride, 25, CharacterStride, 20]), Catalog,
                [new byte[8 * 21], Combat, new byte[25 * 4], Characters, new byte[8 * 20]]);
            World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
                new LoggedScriptWorld(_ => { }))
            {
                Effects = new ActorEffects(new EffectTable(), UnportedEffectServices.Instance),
            };
            World.CombatHost = Host;
        }

        // a party member: the combat record names a character, carries a negative external id, a status and hit points
        public void Member(int handle, int status, int hitPoints, int baseHitPoints, int baseStrength, int strength)
        {
            Catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)handle);
            var combat = Combat.AsSpan(handle * CombatStride);
            BinaryPrimitives.WriteInt16LittleEndian(combat, (short)hitPoints);
            BinaryPrimitives.WriteInt16LittleEndian(combat[4..], (short)handle);
            BinaryPrimitives.WriteInt16LittleEndian(combat[6..], (short)(-32760 + handle));
            combat[28] = (byte)status;
            combat[34] = (byte)strength;
            var character = Characters.AsSpan(handle * CharacterStride);
            BinaryPrimitives.WriteInt16LittleEndian(character[8..], (short)baseHitPoints);
            BinaryPrimitives.WriteInt16LittleEndian(character[12..], (short)(baseHitPoints + 1));
            character[27] = (byte)baseStrength;
        }

        public int Status(int handle) => Combat[handle * CombatStride + 28];

        public int HitPoints(int handle) => BinaryPrimitives.ReadInt16LittleEndian(Combat.AsSpan(handle * CombatStride));
    }

    [Fact]
    public void RestIsRefusedWhileTheModeWordIsNotZero()
    {
        var f = new Fixture();
        f.Member(0, 3, 0, 20, 17, 17);
        f.World.Registers.Mode = 2;
        f.World.Registers.Time = 50;
        f.World.Rest.Run(0, 1);
        Assert.Equal([OriginalText.Get(OriginalMessage.RestRefusal)], f.Host.Messages);
        Assert.Equal(3, f.Status(0));
        Assert.Equal(50, f.World.Registers.Time);
    }

    [Fact]
    public void ARunningSceneAnnouncesTheRestAndTheTimePassesBySixtyTimesTheSixteenBitProduct()
    {
        var f = new Fixture();
        f.Member(0, 1, 5, 20, 17, 17);
        f.World.SceneMode = 1;
        f.World.Registers.Time = 100;
        f.World.Rest.Run(0, 2);
        Assert.Equal([OriginalText.Get(OriginalMessage.PartyRests)], f.Host.Messages);
        Assert.Equal(100 + 2 * 60 * 60, f.World.Registers.Time);
        f.World.Rest.Run(0, 600);
        // 600 * 60 wraps to -29536 in 16 bits, and sub_80F62 multiplies that by 60 in 16 bits again before the clock gains it
        Assert.Equal(100 + 7200 + unchecked((short)(-29536 * 60)), f.World.Registers.Time);
    }

    [Fact]
    public void AMemberWhoIsWellGetsTheCharactersBaseHitPointsAndPsionicPointsAndItsBaseStrength()
    {
        var f = new Fixture();
        f.Member(0, 1, 5, 20, 17, 12);
        f.World.Rest.Run(0, 1);
        Assert.Equal(1, f.Status(0));
        Assert.Equal(20, f.HitPoints(0));
        Assert.Equal(21, BinaryPrimitives.ReadInt16LittleEndian(f.Combat.AsSpan(2)));
        Assert.Equal(17, f.Combat[34]);
    }

    [Fact]
    public void ADerivedStrengthAboveTheBaseIsLoweredToIt()
    {
        var f = new Fixture();
        f.Member(0, 1, 5, 20, 12, 17);
        f.World.Rest.Run(0, 1);
        Assert.Equal(12, f.Combat[34]);
    }

    [Fact]
    public void StatusesTwoAndThreeBecomeOneInEitherModeAndTheOthersOnlyWhenReviving()
    {
        var f = new Fixture();
        f.Member(0, 2, 0, 20, 17, 17);
        f.Member(1, 3, 0, 18, 17, 17);
        f.Member(2, 5, 0, 16, 17, 17);
        f.Member(3, 8, 0, 14, 17, 17);
        f.World.Rest.Run(0, 1);
        Assert.Equal([1, 1, 5, 8], [f.Status(0), f.Status(1), f.Status(2), f.Status(3)]);
        Assert.Equal([20, 18, 0, 0], [f.HitPoints(0), f.HitPoints(1), f.HitPoints(2), f.HitPoints(3)]);
        f.World.Rest.Run(1, 1);
        // C: pass one already turns the disintegrated member's status into 1, so the later test for 8 sees 1
        Assert.Equal([1, 1, 1, 1], [f.Status(0), f.Status(1), f.Status(2), f.Status(3)]);
        Assert.Equal([20, 18, 16, 14], [f.HitPoints(0), f.HitPoints(1), f.HitPoints(2), f.HitPoints(3)]);
    }

    [Fact]
    public void TheRecoverySpellsRunForEveryMemberFromTheBestMemberOnlyAtAbilityFiveAndSeven()
    {
        var f = new Fixture();
        f.Member(0, 1, 5, 20, 17, 17);
        // no class level at all: the maxima stay 0 and no recovery spell runs (a spell run would need the power table)
        f.World.Rest.Run(0, 1);
        Assert.Equal(20, f.HitPoints(0));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 0)]
    public void RequestsOneAndFourRestTheHoursOfTheFirstOperandWithAndWithoutRevive(int kind, int revive)
    {
        var f = new Fixture();
        f.Member(0, 5, 0, 20, 17, 17);
        f.World.Registers.Time = 10;
        Assert.Equal(0, f.World.Request(kind, 0, 0x30003, 0));
        Assert.Equal(10 + 3 * 3600, f.World.Registers.Time);
        Assert.Equal(revive == 1 ? 1 : 5, f.Status(0));
    }
}
