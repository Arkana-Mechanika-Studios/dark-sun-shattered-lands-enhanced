using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>The spell and psionic screen's opener (sub_8F535, symbolic assembly read against the disassembly). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class SpellScreenOpenerTests
{
    private const int DataSegment = 297312;

    private sealed class Rig
    {
        public Rig(short sceneMode = 1, short partyMode = 0)
        {
            Base = new EffectScreenOpenerTests.Rig(sceneMode);
            World = Base.World;
            World.InterfaceData = PartsData.FromExecutable(Executable());
            var s = Base.Services with { PartyMode = () => partyMode };
            Opener = new SpellScreenOpener(World, s, new ScreenHandles(_ => 1, _ => 2, _ => 3, 0x88592), member => Validated.Add(member));
        }

        public EffectScreenOpenerTests.Rig Base { get; }

        public GameWorld World { get; }

        public List<int> Validated { get; } = [];

        public SpellScreenOpener Opener { get; }

        public SpellScreenState State => World.SpellScreenState;

        public GuiControls Controls => Base.Window.Controls;

        private static byte[] Executable()
        {
            var exe = new byte[DataSegment + 0x3600];
            void Text(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
            void Pointer(int table, int index, int offset) => BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + table + 4 * index), (ushort)offset);
            string[] kinds = ["NONE", "PRIEST", "WIZARD", "PSIONIC"];
            string[] groups = ["Kinetics", "Metabolic", "Telepath", "Psi-port"];
            for (var k = 0; k < 4; k++)
            {
                Text(0x3300 + 0x10 * k, kinds[k]);
                Pointer(0x1240, k, 0x3300 + 0x10 * k);
                Text(0x3400 + 0x10 * k, groups[k]);
                Pointer(0x30FA, k, 0x3400 + 0x10 * k);
            }
            Text(0x314F, "TOGGLE");
            Text(0x3168, OriginalText.Get(OriginalMessage.SelectSpellLevel));
            Text(0x317B, "DISCIPLINE");
            Text(0x1BF6, "LEVEL %d");
            return exe;
        }
    }

    private static string LabelOf(Rig rig, int control) => rig.Controls.Button(control)!.Label.TrimEnd('\0');

    [Fact]
    public void TheMemberBecomesTheSelectedActorAndEveryMemberIsValidatedInOrder()
    {
        var rig = new Rig();

        rig.Opener.Open(2);

        Assert.Equal(2, rig.World.Inventory.State.SelectedActor);
        Assert.Equal(2, rig.World.Screens.ActiveActor);
        Assert.Equal(2, rig.World.SceneMode);
        Assert.Equal([0, 1, 2, 3], rig.Validated);
    }

    [Fact]
    public void TheWindowIsOpenedAndTheSpellWindowAndTheMainWindowAreTheSameCanvas()
    {
        var rig = new Rig();

        rig.Opener.Open(2);

        Assert.Equal(["2CEC 0,9"], rig.Base.Opened);
        Assert.Equal(["backdrop", "mode 4", "pieces 8", "cursor 1771 1"], rig.Base.Log);
        Assert.Same(rig.Base.Canvas, rig.World.SpellWindow.Window);
        Assert.Same(rig.Base.Canvas, rig.World.HudText.Window);
        Assert.Same(rig.Base.Window.Controls, rig.World.ScreenWindow.Controls);
        Assert.Same(rig.Base.Frames, rig.World.ScreenWindow.Frames);
    }

    [Fact]
    public void TheHelpControlsGetTheHelpHandleAndTheListControlsStopBeforeTheLastOne()
    {
        var rig = new Rig();

        rig.Opener.Open(2);

        Assert.Equal(0x88592u, rig.Controls.Find(GuiControlTag.Apfm, 0x2BCD)!.UserData);
        Assert.Equal(0u, rig.Controls.Find(GuiControlTag.Apfm, 0x2BEF)!.UserData);               // the loop ends before 0x2BEF
        Assert.Equal(0x6FE3Du, rig.Controls.Find(GuiControlTag.Apfm, 0x2BC0)!.UserData);
        Assert.Equal(0x6FE3Du, rig.Controls.Find(GuiControlTag.Apfm, 0x27E5)!.UserData);
    }

    [Fact]
    public void AMemberWithNoListHasEmptyLabelsAndNoHints()
    {
        var rig = new Rig();
        rig.World.HudHelp.FirstPowerHelp = "old";
        rig.World.HudHelp.SecondPowerHelp = "old";
        rig.State.Listed = 5;

        rig.Opener.Open(2);

        Assert.Equal(0, rig.State.Listed);
        Assert.Equal("", LabelOf(rig, 0x2C37));
        Assert.Equal("", LabelOf(rig, 0x2C38));
        Assert.Null(rig.World.HudHelp.FirstPowerHelp);
        Assert.Null(rig.World.HudHelp.SecondPowerHelp);
        Assert.Equal(0x4000, rig.Controls.Button(0x2C37)!.Flags & 0x4000);                         // state 1 dims the button (the inert flag)
    }

    [Fact]
    public void AWizardListNamesTheKindShowsTheLevelAndSetsTheHints()
    {
        var rig = new Rig();
        rig.State.Kind[2] = SpellScreenState.WizardSpells;
        rig.State.WizardLevel[2] = 3;

        rig.Opener.Open(2);

        Assert.Equal("WIZARD", LabelOf(rig, 0x2C37));
        Assert.Equal("TOGGLE", rig.World.HudHelp.FirstPowerHelp);
        Assert.Equal(OriginalText.Get(OriginalMessage.SelectSpellLevel), rig.World.HudHelp.SecondPowerHelp);
        Assert.Equal(3, rig.World.HudText.LevelOrPicks);
        Assert.Contains("control 2C38 'LEVEL 3'", rig.Base.Canvas.Log);                                // the level label is drawn on the main window
    }

    [Fact]
    public void APriestListTakesThePriestLevel()
    {
        var rig = new Rig();
        rig.State.Kind[1] = SpellScreenState.PriestSpells;
        rig.State.PriestLevel[1] = 4;
        rig.State.WizardLevel[1] = 2;

        rig.Opener.Open(1);

        Assert.Equal("PRIEST", LabelOf(rig, 0x2C37));
        Assert.Equal(4, rig.World.HudText.LevelOrPicks);
        Assert.Equal(1, rig.State.BothKinds);
    }

    [Fact]
    public void AnOnlyPriestMemberDoesNotSetTheBothKindsWord()
    {
        var rig = new Rig();
        rig.State.Kind[1] = SpellScreenState.PriestSpells;
        rig.State.PriestLevel[1] = 4;

        rig.Opener.Open(1);

        Assert.Equal(0, rig.State.BothKinds);
    }

    [Fact]
    public void APsionicListNamesTheGroupOnTheLevelButtonAndSetsTheDisciplineHint()
    {
        var rig = new Rig();
        rig.State.Kind[2] = SpellScreenState.PsionicPowers;
        rig.State.PowerGroup[2] = 2;

        rig.Opener.Open(2);

        Assert.Equal("PSIONIC", LabelOf(rig, 0x2C37));
        Assert.Equal("Telepath", LabelOf(rig, 0x2C38));
        Assert.Equal("TOGGLE", rig.World.HudHelp.FirstPowerHelp);
        Assert.Equal("DISCIPLINE", rig.World.HudHelp.SecondPowerHelp);
    }

    [Fact]
    public void ThePortraitAndTheModeButtonArePressedAndThePickingStateIsCleared()
    {
        var rig = new Rig();
        rig.World.SpellWindow.GroupPictureArmed = true;
        rig.World.Inventory.State.PortraitTarget = 1;

        rig.Opener.Open(1);

        Assert.Equal(1, rig.Controls.Button(0x2C29)!.Status & 1);
        Assert.Equal(1, rig.Controls.Button(0x2C25)!.Status & 1);
        Assert.Equal(1, rig.Controls.Button(0x2C2F)!.Status & 1);
        Assert.False(rig.World.SpellWindow.GroupPictureArmed);
        Assert.Equal(0, rig.World.Inventory.State.PortraitTarget);
        Assert.NotNull(rig.Base.Dispatcher.IdleCallback);
        Assert.Same(rig.Base.Window, rig.Base.Manager.Windows.Active);
    }

    [Fact]
    public void WithAPartyModeTheActiveActorIsTheMemberAndTheOldPortraitIsReleased()
    {
        var rig = new Rig(partyMode: 1);
        rig.Opener.Open(0);
        Assert.Equal(0, rig.World.Inventory.State.SelectedActor);                                 // the active actor of the world is 0
        rig.World.Engine.Input.CursorSource = 3;
        rig.Controls.SetState(0x2C24, Pressed);

        rig.Opener.Open(0);

        Assert.Equal(3, rig.World.Inventory.State.SelectedActor);
        Assert.Equal(0, rig.Controls.Button(0x2C24)!.Status & 1);                                // the portrait of the slot given is released (state 5)
    }

    private const int Pressed = 4;

    [Fact]
    public void ASecondOpenReusesTheWindow()
    {
        var rig = new Rig();
        rig.Opener.Open(1);

        rig.Opener.Open(2);

        Assert.Equal(["2CEC 0,9"], rig.Base.Opened);
        Assert.Equal(2, rig.World.Inventory.State.SelectedActor);
    }
}
