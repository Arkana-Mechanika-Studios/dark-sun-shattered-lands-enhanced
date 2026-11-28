using System.Text;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Powers;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>The message callback of the class selection window (src/DarkSun.Core/World/PartyScreens/ClassWindow.Message.cs): sub_8E2EF from its assembly. The original has no captured case.</summary>
public sealed class ClassWindowMessageTests
{
    private const int DataSegment = 297312;
    private const int PowerBlock = 282512;

    private sealed class Rig
    {
        public Rig()
        {
            World = new PartsWorld();
            World.World.Resolver.FreeLists.Push(401, CatalogList.Reserved);
            World.World.Resolver.FreeLists.Push(400, CatalogList.Reserved);
            foreach (var handle in new[] { 72, 71, 70 })
            {
                World.World.Resolver.FreeLists.Push(handle, CatalogList.Actors);
            }
            var tables = CreationTables.FromExecutable(new byte[320_000]);
            var rules = new CharacterRules(World.World, tables);
            var memory = new SpellMemory(World.World);
            memory.LoadTables(new byte[PowerBlock + 1378]);
            var equipment = new StartingEquipment(World.World, tables, (_, _, _) => 1);
            World.World.ClassWindow.ClassAdder = new PartyClassAdder(rules, memory, new StartingEquipmentPass(World.World, equipment));
            Character = rules;
            Draws = new RecordingPartyPresentation();
            World.World.PartyPresentation = Draws;
            Menus = new RecordingMenuHost();
            World.World.CombatHost = Menus;
            var exe = new byte[DataSegment + 0x3600];
            foreach (var (offset, text) in new[] { (0x30A5, OriginalText.Get(OriginalMessage.SphereAir)), (0x30B1, "EARTH"), (0x30B7, "FIRE"), (0x30BC, "WATER") })
            {
                Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
            }
            World.World.InterfaceData = PartsData.FromExecutable(exe);
            World.World.ClassWindow.IsOpen = true;
            World.World.Inventory.State.SelectedActor = 0;
        }

        public PartsWorld World { get; }

        public CharacterRules Character { get; }

        public RecordingPartyPresentation Draws { get; }

        public RecordingMenuHost Menus { get; }

        public ClassWindow Window => World.World.ClassWindow;

        public int Class => Character.Character(0)[33];

        public int Send(int control) => Window.Callback(GuiMessage.Of(GuiEvent.Control, control));
    }

    [Fact]
    public void ACloseRequestClosesTheWindowEndsTheDialogAndAnswersMinusOne()
    {
        var rig = new Rig();
        rig.World.World.Inventory.State.CharacterDialog = 1;

        Assert.Equal(-1, rig.Window.Callback(GuiMessage.Of(GuiEvent.Close)));

        Assert.Equal(0, rig.World.World.Inventory.State.CharacterDialog);
        Assert.Equal(["close class"], rig.Draws.Calls);
        Assert.False(rig.Window.IsOpen);
    }

    [Fact]
    public void EscapeClosesTheWindowAndOtherKeysDoNothing()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Window.Callback(GuiMessage.KeyPressed(0x0231)));
        Assert.True(rig.Window.IsOpen);
        Assert.Equal(0, rig.Window.Callback(GuiMessage.KeyPressed(BiosKey.Escape)));

        Assert.False(rig.Window.IsOpen);
        Assert.Equal(["close class"], rig.Draws.Calls);
    }

    [Fact]
    public void TheCloseControlClosesTheWindowWithoutAddingAClass()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Send(ClassWindow.CloseControl));

        Assert.Equal(["close class"], rig.Draws.Calls);
        Assert.Equal(0, rig.Class);
    }

    [Theory]
    [InlineData(0x4397, 0, 1)]
    [InlineData(0x4397, 1, 2)]
    [InlineData(0x4397, 2, 3)]
    [InlineData(0x4397, 3, 4)]
    [InlineData(0x4397, 9, 1)]
    [InlineData(0x4398, 0, 5)]
    [InlineData(0x4398, 3, 8)]
    [InlineData(0x439D, 0, 13)]
    [InlineData(0x439D, 2, 15)]
    [InlineData(0x439D, 3, 16)]
    public void ARaceOfClassesAsksForTheElementAndTheAnswerIsAddedToTheClass(int control, int answer, int expected)
    {

        var rig = new Rig();
        rig.Menus.Answers.Enqueue(answer);

        Assert.Equal(0, rig.Send(control));

        Assert.Equal(expected, rig.Class);
        Assert.Equal([("menu '" + OriginalText.Get(OriginalMessage.SphereAir) + "' [EARTH|FIRE|WATER]")], rig.Menus.Calls);
        Assert.Equal(["close class"], rig.Draws.Calls);
    }

    [Theory]
    [InlineData(0x4399, 9)]
    [InlineData(0x439A, 10)]
    [InlineData(0x439B, 11)]
    [InlineData(0x439C, 12)]
    [InlineData(0x439E, 17)]
    public void TheOtherClassButtonsGiveTheirClassAtOnce(int control, int expected)
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Send(control));

        Assert.Equal(expected, rig.Class);
        Assert.Equal(["close class"], rig.Draws.Calls);
    }

    [Theory]
    [InlineData(0x4395)]
    [InlineData(0x439F)]
    [InlineData(0x2844)]
    public void AControlOutsideTheWindowsButtonsDoesNothing(int control)
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Send(control));

        Assert.Empty(rig.Draws.Calls);
        Assert.True(rig.Window.IsOpen);
        Assert.Equal(0, rig.Class);
    }
}
