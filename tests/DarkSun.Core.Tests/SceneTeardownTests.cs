using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>The scene's teardown (sub_27EA1 exe 0x1D2A1), worked out by hand from the original's code: the world's part of it.</summary>
public sealed class SceneTeardownTests
{
    private static GameWorld World()
    {
        var layout = new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(), new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]);
        var store = new ObjectStore(layout, new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var registers = new WorldRegisters();
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), new CatalogFreeLists(store), new VisibleObjects(), registers, NoEffectReferences.Instance);
        return new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }), resolver);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ASceneThatExistsGivesUpItsAnimationsItsScrollBuffersAndItsWorld(int mode)
    {
        var world = World();
        world.SceneMode = (short)mode;
        world.TearDownScene();
        Assert.Equal(0, world.SceneMode);
        Assert.False(world.WorldEnabled);
        Assert.False(world.Camera.Buffers);
        Assert.False(world.Engine.Animations.ResourcesEnabled);
    }

    [Fact]
    public void WithoutASceneNothingChanges()
    {
        var world = World();
        world.TearDownScene();
        Assert.Equal(0, world.SceneMode);
        Assert.True(world.WorldEnabled);
        Assert.True(world.Camera.Buffers);
        Assert.True(world.Engine.Animations.ResourcesEnabled);
    }
}
