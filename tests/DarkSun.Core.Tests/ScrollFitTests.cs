using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The scroll fit test sub_32445 exe 0x27845, worked out by hand from the original's code: directions 0 to 7 clockwise from north
/// (the byte tables DS:2F52 and DS:2F5B), 8 for no step; the answer 1 when the whole view must be drawn again. The test is
/// <see cref="CameraScroll"/>'s, with the four words DS:2F6F..2F75 and the step words DS:9B5C, DS:9B5A set to the limits of each case.
/// </summary>
public sealed class ScrollFitTests
{
    // the words the test reads: DS:2F6F, 2F71, 2F73, 2F75 and the step words DS:9B5C (x) and DS:9B5A (y)
    private sealed record ScrollLimits(short Left, short Top, short Right, short Bottom, short ScaleX, short ScaleY);

    private static class ScrollFit
    {
        public static int Run(int direction, int oldX, int oldY, int newX, int newY, ScrollLimits limits)
        {
            var layout = new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(), new byte[ObjectLayout.FieldCount],
                [1, 58, 1, 71, 1]);
            var world = new GameWorld(new ObjectStore(layout, new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]),
                new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8), new LoggedScriptWorld(_ => { }));
            var camera = new CameraScroll(world)
            {
                LeftMargin = limits.Left, TopMargin = limits.Top, RightMargin = limits.Right, BottomMargin = limits.Bottom, StepX = limits.ScaleX,
                StepY = limits.ScaleY,
            };
            return camera.NeedsStep(direction, (short)oldX, (short)oldY, (short)newX, (short)newY) ? 1 : 0;
        }
    }

    // clip 0..320 by 0..200, the steps scaled by 8 and 16
    private static readonly ScrollLimits Limits = new(0, 0, 320, 200, 8, 16);

    [Theory]
    [InlineData(8, 100, 100, 100, 100, 0)]      // no step, no move: relative (0, 0), inside
    [InlineData(8, 100, 100, 99, 100, 1)]       // the new x is left of the old
    [InlineData(8, 100, 100, 100, 99, 1)]       // above
    [InlineData(8, 100, 100, 421, 100, 1)]      // more than 320 to the right
    [InlineData(8, 100, 100, 420, 100, 0)]      // exactly 320: the window's edge (the relative x equals the width)
    [InlineData(8, 100, 100, 100, 301, 1)]      // more than 200 down
    [InlineData(8, 100, 100, 100, 300, 0)]
    [InlineData(2, 0, 0, 0, 0, 0)]              // east: x = 0 + 8, y = 0
    [InlineData(6, 0, 0, 0, 0, 1)]              // west: x = -8 is below the left limit while heading left
    [InlineData(0, 0, 0, 0, 0, 1)]              // north: y = -16 leaves the top while heading up
    [InlineData(4, 0, 0, 0, 200, 1)]            // south from the bottom row: y = 200 + 16 passes the bottom limit while heading down
    [InlineData(4, 0, 0, 0, 100, 0)]            // south from the middle: y = 116
    [InlineData(2, 0, 0, 320, 0, 1)]            // east from the right edge: x = 320 + 8 passes the right limit
    public void ADirectionAndTwoOriginsGiveTheAnswer(int direction, int oldX, int oldY, int newX, int newY, int expected) =>
        Assert.Equal(expected, ScrollFit.Run(direction, oldX, oldY, newX, newY, Limits));

    [Fact]
    public void TheClipRectangleOnlyCountsOnTheSideTheDirectionHeadsFor()
    {
        // a clip that starts at 50: a point left of it fails only when the x step is 0 or less
        var limits = new ScrollLimits(50, 0, 320, 200, 0, 0);
        Assert.Equal(1, ScrollFit.Run(8, 0, 0, 10, 0, limits));      // no step: 10 < 50
        Assert.Equal(1, ScrollFit.Run(6, 0, 0, 10, 0, limits));      // west
        Assert.Equal(0, ScrollFit.Run(2, 0, 0, 10, 0, limits));      // east: the strip is allowed to start left of it
        // the right limit counts for steps of 0 or more
        var narrow = new ScrollLimits(0, 0, 100, 200, 0, 0);
        Assert.Equal(1, ScrollFit.Run(2, 0, 0, 150, 0, narrow));
        Assert.Equal(0, ScrollFit.Run(6, 0, 0, 150, 0, narrow));
    }

    [Fact]
    public void ADirectionPastTheTablesHasNoStep() =>
        Assert.Equal(ScrollFit.Run(8, 10, 10, 20, 20, Limits), ScrollFit.Run(12, 10, 10, 20, 20, Limits));

    [Fact]
    public void TheArithmeticIsInSignedWords()
    {
        // the old origin + 320 wraps to a negative word, which the new x is above: the test asks for a redraw
        Assert.Equal(1, ScrollFit.Run(8, 32700, 0, 32760, 0, Limits));
    }
}
