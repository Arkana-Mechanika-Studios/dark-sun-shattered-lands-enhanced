using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Tests;

/// <summary>The party's spell memory, the item script services and the object use callback, from the original's code (overlays 159, 160, 166, 168 and segment 039D).</summary>
public sealed class FrontPanelTests
{
    private sealed class Library : IScriptLibrary
    {
        public byte[]? Load(int chunk, int type) => null;
    }

    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    // four party combatants (handles 0..3, character i), external ids -4 - i
    private static (GameWorld World, ScriptEvents Events) Game()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 71] = 4;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        types[71] = (byte)ObjectKind.Character;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[4 * 58];
        var characters = new byte[4 * 71];
        for (var h = 0; h < 4; h++)
        {
            catalog[h * 3] = (byte)ObjectKind.Combatant;
            catalog[h * 3 + 1] = (byte)h;
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(h * 58 + 4), (short)h);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(h * 58 + 6), (short)(-4 - h));
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 58, 1, 71, 1]), catalog, [null, combat, null, characters, null]);
        var registers = new WorldRegisters();
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), registers, new TriggerTable(8),
            new LoggedScriptWorld(_ => { }));
        var machine = new ScriptMachine(new Library(), new ScriptHost(registers, store, new NoText(), world, () => 0));
        return (world, new ScriptEvents(machine, world));
    }

    [Fact]
    public void ASpellIsHeldByItsLowNibbleAndLearningKeepsTheUses()
    {
        var (world, _) = Game();
        var memory = world.Spells;
        Assert.True(memory.CanLearn(1, 20));
        memory.SetSpellByte(1, 20, 0x30);
        Assert.True(memory.CanLearn(1, 20));
        memory.Learn(1, 20);
        Assert.Equal(0x31, memory.SpellByte(1, 20));
        Assert.False(memory.CanLearn(1, 20));
        Assert.False(memory.Holds(1, 21));
        Assert.Equal(0x31, world.CombatAi.Book.PartyBytes[0x8A + 20]);
    }

    [Fact]
    public void APreserverLevelGrantsItsSpellsAndAPriestListFollowsTheClassMask()
    {
        var (world, _) = Game();
        var exe = new byte[282512 + 1378 + 16];
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(282512 + 0x19D + 7 * 0x50), 1u << 3);
        world.Spells.LoadTables(exe);
        var memory = world.Spells;
        memory.SetSpellByte(2, 30, 0x55);
        memory.SetUpSpellLists(2, 3, 0, arcane: true, divine: false);
        Assert.Equal(0, memory.SpellByte(2, 30));
        Assert.All(new[] { 7, 8, 9, 11, 15, 22 }, spell => Assert.True(memory.Holds(2, spell)));
        memory.SetUpSpellLists(2, 1, 0, arcane: true, divine: false);
        Assert.False(memory.Holds(2, 9));
        Assert.True(memory.Holds(2, 8));
        memory.SetUpSpellLists(2, 0, 2, arcane: false, divine: true);
        Assert.True(memory.Holds(2, 0x50));
        Assert.False(memory.Holds(2, 0x51));
        Assert.True(memory.Holds(2, 8));
    }

    [Fact]
    public void PsionicPowersRiseOneLevelAtATimeAndCapAtThirty()
    {
        var (world, _) = Game();
        var memory = world.Spells;
        Assert.False(memory.Knows(0, 5));
        memory.LearnPower(0, 5);
        Assert.True(memory.Knows(0, 5));
        Assert.Equal(1, memory.Level(0, 5));
        Assert.Equal(0xFF, memory.ChosenGroup(0));
        for (var i = 0; i < 40; i++)
        {
            memory.Enhance(0, 5);
        }
        Assert.Equal(30, memory.Level(0, 5));
        Assert.False(memory.Enhance(0, 5));
        Assert.True(memory.Diminish(0, 5));
        Assert.Equal(29, memory.Level(0, 5));
        Assert.False(memory.Enhance(0, 6));
        Assert.True(memory.Knows(7, 6));
        Assert.Equal(1, memory.Level(7, 6));
        memory.ForgetPower(0, 5);
        Assert.Equal(28, memory.Level(0, 5));
    }

    [Fact]
    public void TheFourSaveBlocksRoundTrip()
    {
        var (world, _) = Game();
        var spells = Enumerable.Range(0, SpellMemory.SpellBlock).Select(i => (byte)i).ToArray();
        var psionics = Enumerable.Range(0, SpellMemory.PsionicBlock).Select(i => (byte)(i * 3)).ToArray();
        var spheres = Enumerable.Range(0, SpellMemory.SphereBlock).Select(i => (byte)(i + 9)).ToArray();
        var counters = Enumerable.Range(0, SpellMemory.CounterBlock).Select(i => (byte)(i + 1)).ToArray();
        world.Spells.Load(spells, psionics, spheres, counters);
        Assert.Equal(counters[0x4B08 - 0x4AFD + 4], world.Rest.Cache.Counter(1, 0, 4));
        var saved = world.Spells.Save();
        Assert.Equal(spells, saved.Spells);
        Assert.Equal(psionics, saved.Psionics);
        Assert.Equal(spheres, saved.Spheres);
        Assert.Equal(counters, saved.Counters);
    }

    [Fact]
    public void ObjectFlagsWalkTheTriggerLists()
    {
        var (world, events) = Game();
        var services = new ItemScripts(world, events, world.Spells);
        TriggerRegistration Key(short key, short second = 0) => new(1, 2, key, second, 0, 0, 0, false);
        world.Triggers.Insert(TriggerList.Look, Key(-4));
        world.Triggers.Insert(TriggerList.DoorAction, Key(-5));
        world.Triggers.InsertTwoKey(TriggerList.UseWith, Key(-4, -6));
        Assert.Equal(ItemScripts.LookBit | ItemScripts.UseWithBit, services.ObjectFlags(0));
        Assert.Equal(ItemScripts.DoorBit, services.ObjectFlags(1));
        Assert.Equal(ItemScripts.UseWithBit, services.ObjectFlags(2));      // -6 is the head node's second key
        Assert.Equal(0, services.ObjectFlags(3));
    }

    [Fact]
    public void ScriptItemsAndHeldItemsGoThroughTheirTriggerLists()
    {
        var (world, events) = Game();
        var services = new ItemScripts(world, events, world.Spells);
        Assert.False(services.RunItemScript(1, 0));
        Assert.False(services.UseWith(0, 1, 2));
    }

    private sealed class DoorHost : IRequestHost
    {
        public bool CursorOverrideActive() => false;
        public int CursorOverrideResource() => 0;
        public void ReleaseOverlayBuffer() { }
        public void SetCursor(int resource, bool service) { }
        public short LoadAnimation(int resource) => 9;
        public ushort AnimationSelector(int slot, int entry) => (ushort)(0x100 + entry);
        public int ResolveItemTemplate(int actor) => 0;
        public int CreateView(int template, int x, int y) => -1;
        public void RedrawView() { }
        public void AnimateView(int actor) { }
        public void ReleaseView() { }
        public int CreateReplacement(int template, int x, int y, int z, int visibleClass, int flags) => -1;
    }

    private sealed class Messages : DarkSun.Core.World.Powers.IPowerPresentation
    {
        public List<int> Texts { get; } = [];
        public int Mode => 0;
        public int CreateObject(int image, int x, int y, int z) => -1;
        public void Sound(int sound) { }
        public void BeginAnimation() { }
        public void PlayObject(int handle) { }
        public void StartImpact(int handle, int x, int y) { }
        public void EndAnimation() { }
        public void EffectVisual(int descriptor, int level, int allegiance, int sourceX, int sourceY, int x1, int y1, int x2, int y2) { }
        public void FlagVisual(int descriptor, int x1, int y1, int allegiance) { }
        public void Pump() { }
        public void AfterDamage(int source, int descriptor) { }
        public void Message(int text) => Texts.Add(text);
        public void DamageShown(short damage, short target, ushort mask) { }
        public void TargetShown(short target) { }
    }

    private static (GameWorld World, byte[] Items, Messages Messages) DoorWorld()
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var items = new byte[4 * 21];
        for (var h = 0; h < 4; h++)
        {
            catalog[(10 + h) * 3] = (byte)ObjectKind.Item;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan((10 + h) * 3 + 1), (short)h);
        }
        var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, 1, 1, 1, 1]), catalog, [items, null, null, null, null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var world = new GameWorld(store, actors, new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { })) { Engine = new EngineServices(store, actors, new DoorHost()) };
        actors.SetAnimation(10, 7);
        actors.SetAnimation(11, 8);
        actors.SetCachedPosition(10, 3 * 16 + 2, 4 * 16 + 2);
        actors.SetCachedPosition(11, 9 * 16, 9 * 16);
        actors.SetTemplate(10, 1131);
        actors.SetTemplate(11, 1132);
        world.Map = new RegionGrid(new byte[RegionGrid.Cells]);
        var messages = new Messages();
        world.Powers.Presentation = messages;
        return (world, items, messages);
    }

    [Fact]
    public void UsingADoorTogglesItRunsItsScriptAndAStuckOneSaysSo()
    {
        var (world, items, messages) = DoorWorld();
        var scripts = new List<(int, int)>();
        world.ActorUse.Door = (user, actor) => { scripts.Add((user, actor)); return true; };
        world.ActorUse.Use(2, 10);
        Assert.Equal([1, 1], [items[15], items[21 + 15]]);       // opened, with its pair
        Assert.Equal([(2, 10)], scripts);
        Assert.Empty(messages.Texts);
        world.ActorUse.Use(2, 10);
        Assert.Equal(0, items[15]);                              // closed again
        items[15] = 0x04;                                        // locked: the toggle is refused, the lock bit is not one the message tests
        world.ActorUse.Use(2, 10);
        Assert.Equal(0x04, items[15]);
        items[15] = 0x0A;                                        // bits 8 and 2: the first message, and the 8 bit is cleared
        world.ActorUse.Use(2, 10);
        Assert.Equal([0xDC5], messages.Texts);
        Assert.Equal(0x02, items[15] & 0x0B);
        world.ActorUse.Use(2, 10, 1);                            // the repeat form runs no script
        Assert.Equal(4, scripts.Count);
    }

    // orig: sub_84F23 sets DS:573D when the door's script shows a text; sub_6C6D6 then prints no stock message and keeps bit 8
    [Fact]
    public void ADoorWhoseScriptShowsADialogPrintsNoStockMessage()
    {
        var (world, items, messages) = DoorWorld();
        items[15] = 0x0A;
        world.ActorUse.Door = (user, actor) => { world.OpenDialog(DialogKind.Text); return true; };
        world.ActorUse.Use(2, 10);
        Assert.Empty(messages.Texts);
        Assert.Equal(0x0A, items[15] & 0x0B);
    }
}
