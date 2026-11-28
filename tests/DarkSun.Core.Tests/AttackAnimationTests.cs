using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The attack stance (sub_898C1 exe 0x81E21, AttackAnimation.Stance), the direction of a screen point (sub_291F9 exe 0x1E5F9) and the sound gate (sub_29C5F exe 0x1F05F), worked out by hand from
/// the matched C; the original has no captured case for them.
/// </summary>
public sealed class AttackAnimationTests
{
    /// <summary>An animation whose selector for an entry is 100 + the entry.</summary>
    private sealed class Animations : IResourceSource
    {
        public byte[]? Read(ResourceKind kind, int resource)
        {
            if (kind != ResourceKind.Animation)
            {
                return null;
            }
            var bytes = new byte[AnimationCache.HeaderSize + 8];
            for (var entry = 0; entry < 36; entry++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(entry * 2), (ushort)(100 + entry));
            }
            return bytes;
        }
    }

    // actors 0 (a creature) and 1 (an item), both with the animation in the first cache slot
    private static (GameWorld World, AttackAnimation Attack) Rig()
    {
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        catalog[0] = (byte)ObjectKind.Combatant;
        catalog[3] = (byte)ObjectKind.Item;
        var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, new byte[58], null, new byte[71], null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var world = new GameWorld(store, actors, new WorldRegisters(), new TriggerTable(8), new LoggedScriptWorld(_ => { }));
        var cache = new AnimationCache(new Animations(), world.Engine.Animations);
        var slot = cache.Acquire(1);
        actors.SetAnimation(0, slot);
        actors.SetAnimation(1, slot);
        return (world, new AttackAnimation(world));
    }

    [Theory]
    [InlineData(0, 1 + 0)]           // the first frame keeps the facing and picks entry DS:1184[facing]
    [InlineData(4, 17)]
    [InlineData(5, 23)]              // an odd diagonal stays
    [InlineData(7, 31)]
    public void TheFirstFrameKeepsTheFacingAndPicksTheEntryOfItsWalk(int facing, int entry)
    {
        var (world, attack) = Rig();
        short state = (short)facing;
        { int stance = state; attack.Stance(0, ref stance, 1); state = (short)stance; }
        Assert.Equal(facing, state);
        Assert.Equal((byte)(100 + entry), world.Actors.Command(0));
        Assert.NotEqual(0, world.Actors.Flags(0) & 1);
    }

    [Theory]
    [InlineData(5, 6, 25 + 2 - 1)]
    [InlineData(7, 6, 25 + 2 - 1)]
    [InlineData(1, 2, 9 + 2 - 1)]
    [InlineData(3, 2, 9 + 2 - 1)]
    [InlineData(0, 0, 1 + 2 - 1)]
    [InlineData(2, 2, 9 + 2 - 1)]
    [InlineData(4, 4, 17 + 2 - 1)]
    [InlineData(6, 6, 25 + 2 - 1)]
    public void AnotherFrameTurnsAnOddDiagonalToTheStraightDirectionBefore(int facing, int expectedFacing, int entry)
    {
        var (world, attack) = Rig();
        short state = (short)facing;
        { int stance = state; attack.Stance(0, ref stance, 2); state = (short)stance; }
        Assert.Equal(expectedFacing, state);
        Assert.Equal((byte)(100 + entry), world.Actors.Command(0));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(8)]
    [InlineData(300)]
    public void AFacingOutsideZeroToSevenBecomesZero(int facing)
    {
        var (world, attack) = Rig();
        short state = (short)facing;
        { int stance = state; attack.Stance(0, ref stance, 1); state = (short)stance; }
        Assert.Equal(0, state);
        Assert.Equal((byte)101, world.Actors.Command(0));
    }

    [Fact]
    public void ActorsThatAreNotCreaturesAreLeftAlone()
    {
        var (world, attack) = Rig();
        short state = 9;
        { int stance = state; attack.Stance(1, ref stance, 1); state = (short)stance; }
        Assert.Equal(9, state);
        Assert.Equal(0, world.Actors.Flags(1));
        Assert.Equal(0, world.Actors.Command(1));
    }

    [Theory]
    [InlineData(160, 100, 0)]              // the middle gives up
    [InlineData(160, 40, 0)]               // straight up
    [InlineData(160, 160, 4)]              // straight down
    [InlineData(300, 100, 2)]              // straight right
    [InlineData(10, 100, 6)]               // straight left
    [InlineData(300, 160, 3)]              // far right and far down, the slope near the diagonal: 140 across scaled 112, 60 down scaled 76
    [InlineData(300, 40, 1)]
    [InlineData(20, 40, 7)]
    [InlineData(20, 160, 5)]
    [InlineData(300, 95, 2)]               // nearly flat: right
    [InlineData(165, 10, 0)]               // nearly vertical: up
    [InlineData(155, 190, 4)]
    [InlineData(5, 105, 6)]
    public void APointOnTheScreenGivesTheDirectionFromTheMiddle(short x, short y, int direction)
    {
        Assert.Equal(direction, ScreenDirection.Of(x, y));
    }

    [Fact]
    public void ThePointsOnTheLimitsOfTheStraightAndDiagonalBandsFollowTheRatios()
    {
        // a point 160 across and 100 down scales to 128 and 128: the limits are 128 * 0x32 >> 7 = 50 and 128 * 0x50 >> 7 = 80: |dy| = 100 > 50 and |dx| = 160 > 80, a diagonal
        Assert.Equal(3, ScreenDirection.Of(320, 200));
        // 160 across, 50 down: scaled 128 and 64; the limit on |dy| is 128 * 0x32 >> 7 = 50, and 50 is not above it: right
        Assert.Equal(2, ScreenDirection.Of(320, 150));
        // 160 across, 51 down: 51 > 50, and |dx| = 160 > the limit 0x50 * (51 * 128 / 100 = 65) >> 7 = 40: the diagonal
        Assert.Equal(3, ScreenDirection.Of(320, 151));
        // 80 across, 100 down: scaled 64 and 128, limits 25 and 80: |dy| 100 > 25; |dx| 80 is not above 80: down
        Assert.Equal(4, ScreenDirection.Of(240, 200));
        Assert.Equal(3, ScreenDirection.Of(241, 200));
    }

    [Fact]
    public void TheSoundGateNeedsSoundOnAnEffectAndEffectsOn()
    {
        var music = new MusicState();
        var gate = new SoundGate(music);
        Assert.True(gate.Play(5));
        Assert.True(gate.Play(0));
        Assert.False(gate.Play(0xFF));              // -1 is no sound
        gate.EffectsEnabled = false;
        Assert.False(gate.Play(5));
        gate.EffectsEnabled = true;
        music.Enabled = false;
        Assert.False(gate.Play(5));
        Assert.Equal(0x17711770, SoundGate.TriggerArgument);
    }
}
