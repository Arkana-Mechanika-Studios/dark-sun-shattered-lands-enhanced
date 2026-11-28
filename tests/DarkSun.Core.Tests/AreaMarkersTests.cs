using System.Buffers.Binary;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The cells that mark the area of an aimed power (sub_8CAAD), worked out by hand from its assembly; the original has no captured case for it. The shapes
/// are checked against the outline routines it calls (sub_6A210, sub_6A30B, sub_6A336, sub_6A19F), which have their own tests.
/// </summary>
public sealed class AreaMarkersTests
{
    private const short Descriptor = 180;
    private const short Source = 1;
    private const short Spacing = 8;
    private const int RowOne = 1;

    // a descriptor of the direct powers (level 6) of the given targeting kind, with an effect visual row (0xFF for none) of the given shape bits
    private static ChampionRig Make(int kind, int selector, byte row5 = 0, sbyte row7 = 16, sbyte row8 = 32, int reachBase = 0, int reachStep = 0, byte row6 = 0)
    {
        var rig = new ChampionRig();
        rig.Creature(Source, 50, 50);
        var at = Descriptor * 32;
        rig.Descriptors[at + 12] = (byte)kind;
        rig.Descriptors[at + 23] = (byte)selector;
        BinaryPrimitives.WriteInt16LittleEndian(rig.Descriptors.AsSpan(at + 9), (short)reachBase);
        rig.Descriptors[at + 11] = (byte)reachStep;
        if (selector != 0xFF)
        {
            rig.RowByte(selector, 5, row5);
            rig.RowByte(selector, 6, row6);
            rig.RowByte(selector, 7, (byte)row7);
            rig.RowByte(selector, 8, (byte)row8);
            // no displacement of the outline from the centre
            rig.RowByte(selector, 9, 0x50);
        }
        rig.World.PowerTable = ExecutablePowerTable.FromRecords(rig.Descriptors);
        return rig;
    }

    private static PointRotation RealTurn(GameWorld world) => (short cx, short cy, ref short px, ref short py, int turn) =>
    {
        px = (short)(px - cx);
        py = (short)(py - cy);
        var angle = world.Areas.Angle(0, 0, px, py);
        var distance = (short)world.Areas.PixelDistance(0, 0, px, py);
        var entry = world.Areas.AngleTable[(angle + turn) & 0xFF];
        px = (short)((long)entry.X * distance >> 8);
        py = (short)((long)entry.Y * distance >> 8);
        px = (short)(px + cx);
        py = (short)(py + cy);
    };

    private static EffectOutlines Outlines(ChampionRig rig) => new(rig.World, RealTurn(rig.World), (low, _) => low);

    private static int Markers(ChampionRig rig, OutlinePoint[] list, int room, int descriptor = Descriptor, int x1 = 150, int y1 = 50, int x2 = 150, int y2 = 50) =>
        rig.World.Powers.AreaMarkers((short)descriptor, Source, (short)x1, (short)y1, (short)x2, (short)y2, Spacing, list, (short)room);

    private static string Cells(ReadOnlySpan<OutlinePoint> points, int count)
    {
        var cells = new List<string>();
        for (var index = 0; index < count; index++)
        {
            cells.Add($"{points[index].X},{points[index].Y}");
        }
        return string.Join(" ", cells);
    }

    [Fact]
    public void NoPowerAndTheKindsThatAimAtACreatureOrTheCasterMarkNothing()
    {
        var list = new OutlinePoint[0x40];
        Assert.Equal(0, Markers(Make(1, RowOne), list, 0x40, descriptor: -1));
        foreach (var kind in new[] { 3, 4, 5, 7, 8 })
        {
            Assert.Equal(0, Markers(Make(kind, RowOne, reachBase: 40), list, 0x40));
        }
    }

    [Fact]
    public void ARectangleIsTheOutlineOfTheRowsWidthAndLengthTurnedToTheLineAndMovedToTheFirstPoint()
    {
        // kind 2: the two points (100, 100) and (140, 100): size = their distance, the centre between them, the turn the line's angle
        var rig = Make(2, RowOne, row5: 0, row7: 16, row8: 32);
        var list = new OutlinePoint[0x100];
        var count = Markers(rig, list, 0x100, x1: 100, y1: 100, x2: 140, y2: 100);

        var size = rig.World.Areas.PixelDistance(100, 100, 140, 100);
        var angle = rig.World.Areas.Angle(100, 100, 140, 100) & 0xFF;
        // sub_8C293: width = size, scale = (size << 8) / 16, length = 32 * scale >> 8
        var length = 32 * ((size << 8) / 16) >> 8;
        var expected = new OutlinePoint[0x100];
        var made = Outlines(rig).RectangleOutline(angle, (short)size, (short)length, 0, 0, Spacing, expected);
        Assert.True(made > 4);
        Assert.Equal(made, count);
        // the first point (100, 100) is 20 left of the centre (120, 100): the points move 20 to the right
        Assert.Equal(Cells(expected.Select(p => new OutlinePoint((short)(p.X + 20), p.Y)).ToArray(), made), Cells(list, count));
    }

    [Fact]
    public void AFirstPointAtTheCentreMovesNothing()
    {
        var rig = Make(1, RowOne, row5: 0, row7: 16, row8: 32, reachBase: 24);
        var list = new OutlinePoint[0x100];
        var count = Markers(rig, list, 0x100);

        var size = rig.World.Targeting.ReachOf(Descriptor, 6);
        var angle = (rig.World.Areas.Angle(50, 50, 150, 50)) & 0xFF;
        var length = 32 * ((size << 8) / 16) >> 8;
        var expected = new OutlinePoint[0x100];
        var made = Outlines(rig).RectangleOutline(angle, (short)size, (short)length, 0, 0, Spacing, expected);
        Assert.Equal(made, count);
        Assert.Equal(Cells(expected, made), Cells(list, count));
    }

    [Fact]
    public void ARingShapeIsTheWholeRingOfTheRowsWidthAndLength()
    {
        // shape 1 in row byte 5 bits 2..3 also doubles the reach (the condition names the row itself)
        var rig = Make(1, RowOne, row5: 0x04, row7: 16, row8: 32, reachBase: 24);
        var list = new OutlinePoint[0x100];
        var count = Markers(rig, list, 0x100);

        var size = rig.World.Targeting.ReachOf(Descriptor, 6);
        Assert.Equal(48, size);
        var angle = (rig.World.Areas.Angle(50, 50, 150, 50)) & 0xFF;
        var length = 32 * ((size << 8) / 16) >> 8;
        var expected = new OutlinePoint[0x100];
        var made = Outlines(rig).FullRingPoints((short)angle, (short)size, (short)length, 0, 0, Spacing, expected, 0x100);
        Assert.True(made > 4);
        Assert.Equal(made, count);
        Assert.Equal(Cells(expected, made), Cells(list, count));
    }

    [Fact]
    public void ARoomCutsTheListShort()
    {
        var rig = Make(1, RowOne, row5: 0x04, reachBase: 24);
        var list = new OutlinePoint[0x100];
        Assert.Equal(5, Markers(rig, list, 5));
        var rectangle = Make(1, RowOne, row5: 0, reachBase: 24);
        Assert.Equal(5, Markers(rectangle, list, 5));
        // a room over the list's length is cut to it
        Assert.Equal(8, Markers(rig, new OutlinePoint[8], 0x100));
        Assert.Equal(0, Markers(rig, list, 0));
        Assert.Equal(0, Markers(rig, list, -3));
    }

    [Fact]
    public void ASectorIsTheArcBetweenTwoAnglesAndAnEdgeAtEach()
    {
        var rig = Make(1, RowOne, row5: 0x08, row7: 16, row8: 32, reachBase: 24);
        var list = new OutlinePoint[0x100];
        var count = Markers(rig, list, 0x100);

        var size = rig.World.Targeting.ReachOf(Descriptor, 6);
        var turn = rig.World.Areas.Angle(50, 50, 150, 50) & 0xFF;
        var length = 32 * ((size << 8) / 16) >> 8;
        var width = size;
        // the angle of the line (0, 0) - (length / 2, -width); the arc runs from 256 - a + turn to a + turn
        var angle = rig.World.Areas.Angle(0, 0, length / 2, -width);
        var first = (short)(0x100 - angle + turn & 0xFF);
        var last = (short)(angle + turn & 0xFF);
        var outlines = Outlines(rig);
        var expected = new OutlinePoint[0x100];
        var ring = outlines.RingPoints(first, last, 0, (short)width, (short)width, 0, 0, Spacing, expected, 0x100);
        var firstEdge = outlines.EdgePoints(first, (short)(width / 2), 0, 0, 0, Spacing, expected.AsSpan(ring, 0x100 - ring));
        var secondEdge = outlines.EdgePoints(last, (short)(width / 2), 0, 0, 0, Spacing, expected.AsSpan(ring + firstEdge, 0x100 - ring - firstEdge));
        var made = ring + firstEdge + secondEdge;
        Assert.True(ring > 0 && firstEdge > 0 && secondEdge > 0);
        Assert.Equal(made, count);
        Assert.Equal(Cells(expected, made), Cells(list, count));
    }

    [Fact]
    public void ASectorsEdgesTakeOnlyTheRoomTheArcLeaves()
    {
        var rig = Make(1, RowOne, row5: 0x08, row7: 16, row8: 32, reachBase: 24);
        var full = new OutlinePoint[0x100];
        var all = Markers(rig, full, 0x100);
        var list = new OutlinePoint[0x100];
        var few = Markers(rig, list, all - 2);
        Assert.Equal(all - 2, few);
        Assert.Equal(Cells(full, all - 2), Cells(list, few));
    }

    [Fact]
    public void APowerWithoutAnEffectVisualIsTheWholeRingWhenItReachesAtLevelOne()
    {
        var rig = Make(1, 0xFF, reachBase: 32);
        var list = new OutlinePoint[0x100];
        var count = Markers(rig, list, 0x100);

        // no row: the size is the reach at level 6 (32 + 0 * 6), the width and length are the size, the turn is the direction of the first point
        var angle = rig.World.Areas.Angle(50, 50, 150, 50) & 0xFF;
        var expected = new OutlinePoint[0x100];
        var made = Outlines(rig).FullRingPoints((short)angle, 32, 32, 0, 0, Spacing, expected, 0x100);
        Assert.True(made > 4);
        Assert.Equal(made, count);
        Assert.Equal(Cells(expected, made), Cells(list, count));
    }

    [Fact]
    public void APowerWithoutAnEffectVisualAndWithoutReachMarksNothing()
    {
        var rig = Make(1, 0xFF, reachBase: 0, reachStep: 0);
        Assert.Equal(0, Markers(rig, new OutlinePoint[0x100], 0x100));
        // the reach is tested at level 1 though the size is that of level 6: a step alone gives a reach
        var stepped = Make(1, 0xFF, reachBase: 0, reachStep: 3);
        Assert.True(Markers(stepped, new OutlinePoint[0x100], 0x100) > 0);
    }

    [Fact]
    public void TheFourthShapeMarksNothing()
    {
        var rig = Make(1, RowOne, row5: 0x0C, reachBase: 24);
        Assert.Equal(0, Markers(rig, new OutlinePoint[0x100], 0x100));
    }
}
