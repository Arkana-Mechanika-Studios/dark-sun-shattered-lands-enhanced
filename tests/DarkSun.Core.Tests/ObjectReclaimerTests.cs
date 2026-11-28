using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The overlay copy of the object reclaimer (exe 0x69ECB): which handles it removes from the world. The original has no cases for it; the expectations are read from
/// the matched C of sub_7343B.
/// </summary>
public sealed class ObjectReclaimerTests
{
    private const int Party = 2;
    private const int Creature = 10;
    private const int Door = 11;
    private const int Selected = 12;
    private const byte ClassOne = 1;
    private const byte ClassThree = 3;

    private sealed class Inner : IReclaimer
    {
        public List<string> Calls { get; } = [];

        public void DropObjects(int level, int kind) => Calls.Add($"objects {level} {kind}");

        public void DropVisible(int placementClass, int anyDistance, int removeAtOnce) => Calls.Add($"visible {placementClass} {anyDistance} {removeAtOnce}");
    }

    private sealed class Services : IRemovalServices
    {
        public void FlushBackBuffer()
        {
        }

        public void Repaint(int viewX, int viewY, int mode, int left, int top, int right, int bottom)
        {
        }

        public void CancelTimedEvents(int owner)
        {
        }

        public void ClearPartyMark(int source, int parameter)
        {
        }

        public byte EffectTypeFlags(int type) => 0;
    }

    private static (GameWorld World, VisibleObjects Visible, ObjectReclaimer Reclaimer, Inner Inner) Build()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        foreach (var (handle, kind, record) in new[]
                 {
                     (Party, ObjectKind.Combatant, 0), (Creature, ObjectKind.Combatant, 1), (Door, ObjectKind.Item, 0), (Selected, ObjectKind.Combatant, 0),
                 })
        {
            catalog[handle * 3] = (byte)kind;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)record);
        }
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, 58, 1, 71, 1]), catalog,
            [new byte[21], new byte[2 * 58], null, new byte[71], null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var visible = new VisibleObjects();
        var registers = new WorldRegisters();
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), new CatalogFreeLists(store), visible, registers, NoEffectReferences.Instance);
        var world = new GameWorld(store, actors, registers, new TriggerTable(0), new LoggedScriptWorld(_ => { }), resolver)
        {
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
            RemovalServices = new Services(),
        };
        world.Registers.SelectedActor = Selected;
        var inner = new Inner();
        return (world, visible, new ObjectReclaimer(store, actors, visible, registers, world.Removal, inner), inner);
    }

    private static void Show(GameWorld world, VisibleObjects visible, int index, int actor, byte placementClass)
    {
        visible.Set(index, new VisibleRecord((ushort)(index * 16), 0, 0, (byte)(VisibleObjects.InUse | placementClass), (short)actor));
        world.Actors.SetVisibleIndex(actor, (short)index);
        visible.Count = Math.Max(visible.Count, index + 1);
    }

    private static void ShowAll(GameWorld world, VisibleObjects visible)
    {
        Show(world, visible, 0, Party, 0);
        Show(world, visible, 1, Creature, ClassOne);
        Show(world, visible, 2, Door, ClassThree);
        Show(world, visible, 3, Selected, 0);
    }

    private static int[] Owners(VisibleObjects visible) => Enumerable.Range(0, visible.Count).Select(i => (int)visible.Owner(i)).ToArray();

    [Fact]
    public void ItRemovesTheLowClassHandlesFromFiveUpExceptTheSelectedActor()
    {
        var (world, visible, reclaimer, _) = Build();
        ShowAll(world, visible);

        reclaimer.DropObjects(2, 0);

        // the creature (class 1) goes; the door (class 3) is above the level, the selected actor stays, and handle 2 is below the first handle
        Assert.Equal([Party, Door, Selected], Owners(visible));
    }

    [Fact]
    public void AHigherLevelTakesTheDoorToo()
    {
        var (world, visible, reclaimer, _) = Build();
        ShowAll(world, visible);

        reclaimer.DropObjects(3, 0);

        Assert.Equal([Party, Selected], Owners(visible));
    }

    [Fact]
    public void AKindLimitsTheRemovalToHandlesOfThatRecordKind()
    {
        var (world, visible, reclaimer, _) = Build();
        ShowAll(world, visible);

        reclaimer.DropObjects(3, (int)ObjectKind.Item);

        Assert.Equal([Party, Creature, Selected], Owners(visible));
    }

    [Fact]
    public void ALevelBelowEveryClassRemovesNothing()
    {
        var (world, visible, reclaimer, _) = Build();
        Show(world, visible, 0, Creature, ClassOne);
        Show(world, visible, 1, Door, ClassThree);

        reclaimer.DropObjects(0, 0);
        reclaimer.DropObjects(-1, 0);

        Assert.Equal([Creature, Door], Owners(visible));
    }

    [Fact]
    public void AnInUseHandleWithNoVisibleRecordIsPassedOverAndTheOthersStillGo()
    {
        var (world, visible, reclaimer, _) = Build();
        ShowAll(world, visible);
        world.Actors.SetVisibleIndex(Door, -1);

        reclaimer.DropObjects(3, 0);

        // the door's class would be read before the allocation (the far heap's block header) and the removal returns for index -1; the creature still goes
        Assert.Equal([Party, Door, Selected], Owners(visible));
    }

    [Fact]
    public void TheGameReclaimerDropsWholeObjectsAndLeavesTheVisibleDropToVisibleDropper()
    {
        var (world, visible, _, _) = Build();
        ShowAll(world, visible);

        var reclaimer = ObjectReclaimer.For(world);
        reclaimer.DropObjects(2, 0);

        Assert.Equal([Party, Door, Selected], Owners(visible));
    }

    [Fact]
    public void DroppingWholeActorsForANewVisibleObjectIsLeftToTheWrappedReclaimer()
    {
        var (_, _, reclaimer, inner) = Build();

        reclaimer.DropVisible(2, 0, 1);

        Assert.Equal(["visible 2 0 1"], inner.Calls);
    }
}
