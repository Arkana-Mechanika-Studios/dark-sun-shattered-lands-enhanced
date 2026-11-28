using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using static DarkSun.Core.Tests.Step6ScontainerTests;

namespace DarkSun.Core.Tests;

/// <summary>The six-cell container's pickup, place, select and currency absorption over the small world of <see cref="Step6ScontainerTests"/>.</summary>
public sealed class Step6ScontainerContainerTests
{
    private static World_ Open()
    {
        var w = new World_();
        w.World.Resolver.FreeLists.Push(100, CatalogList.Actors);                // the temporary owner of an exchange
        w.Item(5)[17] = 1;                                                       // the chest's pack: item 5 in cell 0, item 6 in cell 1
        w.Item(6)[17] = 2;
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(5), -100);
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(6), -101);
        w.World.Inventory.State.HeldOwner = Held;
        w.World.Inventory.State.HeldNode = -1;
        w.World.Inventory.State.SixCellOwner = ChestHandle;
        w.World.Containers.Rebuild();
        return w;
    }

    [Fact]
    public void ThePickupMovesTheItemToTheHeldOwnerAndSelectsItsNode()
    {
        var w = Open();
        w.World.Containers.Select(0);
        var state = w.World.Inventory.State;
        Assert.Equal((ObjectKind.Item, 5), w.Store.Entry(Held));
        Assert.Equal(0, state.HeldNode);
        Assert.Equal(-1, state.SixCellNodes[0]);                                 // the rebuild after it: item 6 alone, in cell 1
        Assert.NotEqual(-1, state.SixCellNodes[1]);
    }

    [Fact]
    public void ThePlaceMovesTheHeldItemIntoAnEmptyCellAndWritesItsPosition()
    {
        var w = Open();
        w.World.Containers.Select(0);
        w.World.Containers.Select(3);
        var state = w.World.Inventory.State;
        Assert.Equal(-1, state.HeldNode);
        Assert.Equal(4, w.Item(5)[17]);                                          // cell 3 + 1
        Assert.NotEqual(-1, state.SixCellNodes[3]);
    }

    [Fact]
    public void AnOccupiedCellExchangesWithTheHeldItem()
    {
        var w = Open();
        w.World.Containers.Select(0);                                            // item 5 in hand
        w.World.Containers.Select(1);                                            // item 6's cell
        var state = w.World.Inventory.State;
        Assert.Equal((ObjectKind.Item, 6), w.Store.Entry(Held));
        Assert.Equal(0, state.HeldNode);
        Assert.Equal(2, w.Item(5)[17]);
        var graph = w.World.Contents.Gather(ChestHandle, new byte[800]);
        Assert.Equal(5, graph[state.SixCellNodes[1]].Index);
    }

    [Fact]
    public void MoneyIsAbsorbedIntoTheCurrencyOnPickup()
    {
        var w = Open();
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(5), -1385);
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(5)[2..], 3);
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(5)[6..], 10);
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(5)[10..], 1);
        w.Templates[20 + 15] = 2;                                                // quantity counts
        w.World.Containers.Select(0);
        Assert.Equal(30u, w.World.Inventory.State.Currency);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
        Assert.Contains("message YOU GET 30$", w.Host.Log);
    }

    [Fact]
    public void ACoinWithoutTheQuantityFlagAddsItsValueOnly()
    {
        var w = Open();
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(5), -1399);
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(5)[2..], 3);
        BinaryPrimitives.WriteInt16LittleEndian(w.Item(5)[6..], 10);
        w.World.Containers.Select(0);
        Assert.Equal(10u, w.World.Inventory.State.Currency);
    }

    [Fact]
    public void AnEmptyCellWithAnEmptyCursorDoesNothing()
    {
        var w = Open();
        w.World.Containers.Select(4);
        Assert.Equal(-1, w.World.Inventory.State.HeldNode);
    }

    [Fact]
    public void TheCallbackClosesTheDetailsAndSelectsOnAPress()
    {
        var w = Open();
        w.World.Containers.Callback(0x2BCD, 0x20);
        Assert.Equal(0, w.World.Inventory.State.HeldNode);
        w.World.Containers.Callback(0x2BCE, 2);
        Assert.Equal(1, w.World.Inventory.State.SixCellState);
    }

    [Fact]
    public void ARightPressOpensTheDetailsOfTheCellsItem()
    {
        var w = Open();
        w.World.Containers.Callback(0x2BCE, 0x80, 7, 9);
        Assert.Equal(6, w.World.Inventory.State.DetailsItem);
        Assert.Equal((7, 9), w.World.ItemUse.DetailsPosition);
    }
}
