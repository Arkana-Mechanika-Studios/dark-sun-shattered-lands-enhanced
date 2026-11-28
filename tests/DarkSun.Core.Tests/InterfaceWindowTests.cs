using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The six-cell container window's message handler (sub_65DD8, assembly: kinds 1..6 by the jump table at the end of the routine), the held-item test
/// (sub_7BEE0) and the loading of the table of pictures (sub_7BAB7).
/// </summary>
public sealed class InterfaceWindowTests
{
    private static short[] Message(int kind, int control = 0, int action = 0)
    {
        var message = new short[12];
        message[0] = (short)kind;
        message[1] = (short)control;
        message[2] = (short)action;
        return message;
    }

    // a world with the six-cell container "open" for owner 5 (its owner word is what closing resets)
    private static PartsWorld Container()
    {
        var w = new PartsWorld();
        w.World.Inventory.State.SixCellOwner = 5;
        return w;
    }

    private static bool Closed(PartsWorld w) => w.World.Inventory.State.SixCellOwner == ObjectStore.NoObject;

    [Fact]
    public void KindOneClosesTheContainerAndAnswersMinusOne()
    {
        var w = Container();
        Assert.Equal(-1, w.World.ContainerWindow.Callback(Message(1)));
        Assert.True(Closed(w));
    }

    [Fact]
    public void KindTwoClosesTheDetailsForAnyControlAndTheContainerForControl0x4396()
    {
        var w = Container();
        w.Describe(3, 120, 4, 14);
        w.World.ItemUse.OpenDetails(3, 10, 10, 0);
        Assert.Equal(0, w.World.ContainerWindow.Callback(Message(2)));
        Assert.True(w.World.ItemUse.DetailsOpen);                                    // no control named: the details stay
        Assert.Equal(0, w.World.ContainerWindow.Callback(Message(2, 0x1234)));
        Assert.False(w.World.ItemUse.DetailsOpen);
        Assert.False(Closed(w));
        Assert.Equal(0, w.World.ContainerWindow.Callback(Message(2, ContainerWindow.CloseControl)));
        Assert.True(Closed(w));
    }

    [Fact]
    public void KindFiveOnTheExitControlArmsOnAction0x40AndClosesOncePressedOrReleased()
    {
        var w = Container();
        var window = w.World.ContainerWindow;
        window.Callback(Message(5, ContainerWindow.ExitControl, 0x20));              // not armed yet
        Assert.False(Closed(w));
        window.Callback(Message(5, ContainerWindow.ExitControl, 0x40));
        Assert.Equal(1, w.World.Inventory.State.SixCellState);
        window.Callback(Message(5, 0x1111, 0x20));                                   // another control
        Assert.False(Closed(w));
        window.Callback(Message(5, ContainerWindow.ExitControl, 0x08));              // another action
        Assert.False(Closed(w));
        Assert.Equal(0, window.Callback(Message(5, ContainerWindow.ExitControl, 0x80)));
        Assert.True(Closed(w));
    }

    [Fact]
    public void KindFiveWithAction0x20AlsoClosesAnArmedContainer()
    {
        var w = Container();
        w.World.Inventory.State.SixCellState = 1;
        w.World.ContainerWindow.Callback(Message(5, ContainerWindow.ExitControl, 0x20));
        Assert.True(Closed(w));
    }

    [Fact]
    public void KindSixGoesToTheDefaultHandlerWithTheWholeMessage()
    {
        var w = Container();
        var seen = new List<string>();
        w.World.ContainerWindow.DefaultHandler = message =>
        {
            seen.Add(string.Join(",", message.ToArray()));
            return 99;
        };
        Assert.Equal(0, w.World.ContainerWindow.Callback(Message(6, 7, 8)));
        Assert.Equal(["6,7,8,0,0,0,0,0,0,0,0,0"], seen);
        w.World.ContainerWindow.DefaultHandler = null;
        Assert.Equal(0, w.World.ContainerWindow.Callback(Message(6)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(-1)]
    public void OtherKindsDoNothingAndAnswerZero(int kind)
    {
        var w = Container();
        w.World.ContainerWindow.DefaultHandler = _ => throw new InvalidOperationException("not for this kind");
        Assert.Equal(0, w.World.ContainerWindow.Callback(Message(kind, ContainerWindow.ExitControl, 0x80)));
        Assert.False(Closed(w));
    }

    [Fact]
    public void AnItemIsHeldWhenTheHeldNodeIsNotMinusOne()
    {
        var w = new PartsWorld();
        w.World.Inventory.State.HeldNode = -1;
        Assert.False(w.World.ItemTrade.HasHeldItem);
        w.World.Inventory.State.HeldNode = 0;
        Assert.True(w.World.ItemTrade.HasHeldItem);
        w.World.Inventory.State.HeldNode = 79;
        Assert.True(w.World.ItemTrade.HasHeldItem);
    }

    private sealed class Resources : IPieceBitmapResources
    {
        public List<string> Reads { get; } = [];

        public HashSet<int> Missing { get; } = [];

        public IPieceBitmap? Read(int resourceId, bool firstFrameOnly)
        {
            Reads.Add($"{resourceId}{(firstFrameOnly ? " first" : string.Empty)}");
            return Missing.Contains(resourceId) ? null : new PartsBitmap($"bmp{resourceId}", 8, 8, []);
        }

        public int ObjectBitmap(int objectId) => objectId == 303 ? -1 : 5000 + objectId - 300;
    }

    [Fact]
    public void ThePictureIdsComeFromTheWordTableThenTwentyThousandUpThenTheObjects()
    {
        var table = new PieceBitmapTable(new PartsWorld().World.InterfaceData!);
        Assert.Equal(1000, table.ResourceId(0));
        Assert.Equal(1017, table.ResourceId(17));
        Assert.Equal(20000, table.ResourceId(18));
        Assert.Equal(20013, table.ResourceId(31));
        Assert.Equal(-1, table.ResourceId(32));
        Assert.Equal(-1, table.ResourceId(-1));
        Assert.Equal(-1, table.ResourceId(46));
    }

    [Fact]
    public void LoadingReadsTheThreeGroupsInOrderAndTrimsTheThirdToOneFrame()
    {
        var resources = new Resources();
        var table = new PieceBitmapTable(new PartsWorld().World.InterfaceData!).Load(resources);
        Assert.Equal(46 - 1, resources.Reads.Count);                                 // object 303 has no bitmap
        Assert.Equal("1000", resources.Reads[0]);
        Assert.Equal("1017", resources.Reads[17]);
        Assert.Equal("20000", resources.Reads[18]);
        Assert.Equal("20013", resources.Reads[31]);
        Assert.Equal("5000 first", resources.Reads[32]);
        Assert.Equal("5013 first", resources.Reads[^1]);
        Assert.NotNull(table.Read(0));
        Assert.NotNull(table.Read(31));
        Assert.NotNull(table.Read(32));
        Assert.Null(table.Read(35));                                                 // object 303
        Assert.NotNull(table.Read(45));
        Assert.Null(table.Read(46));
        Assert.Null(table.Read(-1));
    }

    [Fact]
    public void APictureThatCannotBeReadLeavesItsIndexEmpty()
    {
        var resources = new Resources();
        resources.Missing.Add(1002);
        resources.Missing.Add(5001);
        var table = new PieceBitmapTable(new PartsWorld().World.InterfaceData!).Load(resources);
        Assert.Null(table.Read(2));
        Assert.NotNull(table.Read(3));
        Assert.Null(table.Read(33));
        Assert.NotNull(table.Read(34));
    }
}
