using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>The ellipse point of the power visuals (sub_6A8A6 exe 0x60AB6), worked out by hand from the matched C and the angle search; the original has no captured case for it.</summary>
public sealed class EffectGeometryTests
{
    private static EffectGeometry Geometry()
    {
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
            new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, new byte[58], null, new byte[71], null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
        return new EffectGeometry(world);
    }

    [Theory]
    [InlineData(0, -50, 100, 60, 0, -30)]       // straight up: table entry 0 is (0, -256); y = -256 * (60 * 256 / 512 = 30) >> 8
    [InlineData(50, 0, 100, 60, 50, 0)]         // straight right: entry 64 is (256, 0); x = 256 * (100 * 256 / 512 = 50) >> 8
    [InlineData(0, 50, 100, 60, 0, 30)]         // straight down: entry 128 is (0, 256)
    [InlineData(-50, 0, 100, 60, -50, 0)]       // straight left: entry 192 is (-256, 0)
    public void ThePointMovesToTheEllipseInItsOwnDirection(int x, int y, int radiusX, int radiusY, int expectedX, int expectedY)
    {
        var (px, py) = Geometry().EllipsePoint((short)x, (short)y, (short)radiusX, (short)radiusY);
        Assert.Equal((expectedX, expectedY), ((int)px, (int)py));
    }

    [Fact]
    public void TheRadiusIsHalvedWithTheIntegerDivisionTruncatingTowardsZero()
    {
        // radius 101: (101 << 8) / 0x200 = 50; radius -101: -50 (truncated towards zero, not floored)
        var geometry = Geometry();
        Assert.Equal(((short)50, (short)0), geometry.EllipsePoint(10, 0, 101, 0));
        Assert.Equal(((short)-50, (short)0), geometry.EllipsePoint(10, 0, -101, 0));
    }

    [Fact]
    public void ThePointAtTheCentreHasAngleZero()
    {
        // no distance gives angle 0 (straight up): x = 0, y = -256 * (radius / 2) >> 8
        var (x, y) = Geometry().EllipsePoint(0, 0, 100, 60);
        Assert.Equal(((short)0, (short)-30), (x, y));
    }
}
