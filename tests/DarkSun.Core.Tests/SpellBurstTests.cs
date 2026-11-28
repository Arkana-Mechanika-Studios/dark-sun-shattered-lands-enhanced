using System.Buffers.Binary;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>The spell burst (sub_7F83D): the scroll, the effect object, the six thinning frames and the removal, worked out by hand from the assembly.</summary>
public sealed class SpellBurstTests
{
    private const int Handle = 9;
    private const int Kind = 5;

    private sealed class Recording : IBurstView
    {
        public List<string> Calls { get; } = [];

        public void Begin() => Calls.Add("begin");

        public void Particle(int pass, int x, int y, int image, int handle) => Calls.Add($"p{pass} {x} {y} {image} {handle}");

        public void ShowFrame() => Calls.Add("show");

        public void Restore() => Calls.Add("restore");
    }

    private static (ChampionRig Rig, SpellBurst Burst, Recording View, List<string> Log) Make()
    {
        var rig = new ChampionRig();
        var log = new List<string>();
        var view = new Recording();
        var burst = new SpellBurst(rig.World) { View = view };
        // the row's word +3 is the effect object's template
        BinaryPrimitives.WriteInt16LittleEndian(rig.Visual.AsSpan(Kind * 18 + 3), 77);
        var record = rig.World.Actors.RecordBytes(Handle);
        BinaryPrimitives.WriteInt16LittleEndian(record[1..], 3);
        BinaryPrimitives.WriteInt16LittleEndian(record[3..], 200);
        BinaryPrimitives.WriteInt16LittleEndian(record[5..], 150);
        BinaryPrimitives.WriteInt16LittleEndian(record[0xF..], 42);
        rig.World.Engine.View.Creator = (template, x, y) =>
        {
            log.Add($"create {template} {x} {y}");
            return Handle;
        };
        rig.World.Engine.View.Remover = index => log.Add($"remove {index}");
        return (rig, burst, view, log);
    }

    [Fact]
    public void ThePointInTheWindowDrawsTheFirstPassThenSixFramesOfFewerParticles()
    {
        var (rig, burst, view, log) = Make();
        burst.Play(100, 100, [(1, 2), (3, 4), (5, 6), (7, 8)], 4, Kind);
        Assert.Equal(0, rig.World.Engine.View.X);
        Assert.Equal(["create 77 100 100", "remove 3"], log);
        Assert.Equal(
        [
            "begin",
            "p0 201 152 42 9", "p0 203 154 42 9", "p0 205 156 42 9", "p0 207 158 42 9",
            // 4 * 6 / 8 = 3, then 2, 2, 1, 1, 0 particles
            "p1 201 152 42 9", "p1 203 154 42 9", "p1 205 156 42 9", "show",
            "p1 201 152 42 9", "p1 203 154 42 9", "show",
            "p1 201 152 42 9", "p1 203 154 42 9", "show",
            "p1 201 152 42 9", "show",
            "p1 201 152 42 9", "show",
            "show",
            "restore",
        ], view.Calls);
    }

    [Fact]
    public void AParticleIsPlacedRelativeToTheWindowsOrigin()
    {
        var (rig, burst, view, _) = Make();
        rig.World.Engine.View.X = 80;
        rig.World.Engine.View.Y = 40;
        burst.Play(100, 100, [(0, 0)], 1, Kind);
        Assert.Equal("p0 120 110 42 9", view.Calls[1]);
    }

    [Fact]
    public void APointOutsideTheWindowScrollsTheViewToIt()
    {
        var (rig, burst, _, log) = Make();
        burst.Play(500, 100, [], 0, Kind);
        // the origin is the point less half the window snapped down to 8: 340 -> 336, 100 - 100 = 0
        Assert.Equal(336, rig.World.Engine.View.X);
        Assert.Equal(0, rig.World.Engine.View.Y);
        Assert.Equal("create 77 500 100", log[0]);
    }

    [Fact]
    public void ThePointOnTheWindowsFarEdgeIsInside()
    {
        var (rig, burst, _, _) = Make();
        burst.Play(0x140, 0xC8, [], 0, Kind);
        Assert.Equal(0, rig.World.Engine.View.X);
    }

    [Fact]
    public void NoObjectMeansNothingIsDrawnOrRemoved()
    {
        var (rig, burst, view, log) = Make();
        rig.World.Engine.View.Creator = (_, _, _) => -1;
        burst.Play(100, 100, [(1, 2)], 1, Kind);
        Assert.Empty(view.Calls);
        Assert.Empty(log);
    }
}
