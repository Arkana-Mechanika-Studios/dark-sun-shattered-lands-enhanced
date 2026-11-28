using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>The message callback of the spell and psionic screen (sub_8FAB2, symbolic assembly read against the disassembly). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class SpellScreenMessageTests
{
    private const int DataSegment = 297312;

    private sealed class ClosingHud : IHudCallbacks
    {
        public List<string> Calls { get; } = [];

        public bool CloseOnPortrait { get; set; }

        public Action? LastCloser { get; private set; }

        public int Main(GuiMessage message, Action? close)
        {
            Calls.Add($"main {message.Event}");
            LastCloser = close;
            return 5;
        }

        public int Portrait(GuiMessage message, Action? close)
        {
            Calls.Add($"portrait {message.ControlId:X}");
            LastCloser = close;
            if (CloseOnPortrait)
            {
                close!();
            }
            return 5;
        }

        public int Strip(GuiMessage message, Action? close)
        {
            Calls.Add($"strip {message.ControlId:X}");
            LastCloser = close;
            return 5;
        }
    }

    private sealed class Rig
    {
        public Rig(short sceneMode = 1)
        {
            Base = new EffectScreenOpenerTests.Rig(sceneMode);
            World = Base.World;
            World.InterfaceData = PartsData.FromExecutable(Executable());
            World.CombatHost = new RecordingMenuHost();
            World.PartyPresentation = new RecordingPartyPresentation();
            World.ScreenWindow.Controls = Base.Window.Controls;
            World.HudText.Window = Base.Canvas;
            Base.Window.Controls.StateChanged = (id, state) => States.Add($"{id:X}={state}");
            for (var member = 0; member < 4; member++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(World.CombatRecords.Character(member)[0x10..], 1);
            }
            Message = new SpellScreenMessage(World, Base.Services, () => Base.Window, Hud, member => Validated.Add(member));
        }

        public EffectScreenOpenerTests.Rig Base { get; }

        public GameWorld World { get; }

        public ClosingHud Hud { get; } = new();

        public SpellScreenMessage Message { get; }

        public List<int> Validated { get; } = [];

        public List<string> States { get; } = [];

        public SpellScreenState State => World.SpellScreenState;

        public RecordingMenuHost Host => (RecordingMenuHost)World.CombatHost;

        public int Presents => Base.Manager.Log.Count(entry => entry == "present");

        public string Label(int control) => Base.Window.Controls.Button(control)!.Label.TrimEnd('\0');

        public int Click(int control, int modifier = 0) => Message.Message(GuiMessage.Of(2, control, 0, 2, 14, 0, 0, 0, 0, modifier));

        public void Member(int member, byte kind, byte priest = 0, byte wizard = 0, byte group = 0xFF)
        {
            World.Inventory.State.SelectedActor = (short)member;
            State.Kind[member] = kind;
            State.PriestLevel[member] = priest;
            State.WizardLevel[member] = wizard;
            State.PowerGroup[member] = group;
        }
    }

    private static byte[] Executable()
    {
        var exe = new byte[DataSegment + 0x3600];
        void Text(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
        void Pointer(int table, int index, int offset) => BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + table + 4 * index), (ushort)offset);
        string[] kinds = ["NONE", "PRIEST", "WIZARD", "PSIONIC"];
        string[] groups = ["Kinetics", "Metabol", "Telepath", "Psi-port"];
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
        Text(0x3195, "NOT IN COMBAT");
        Text(0x1CEA, "%C%C%C%s");
        return exe;
    }

    // ---- the events

    [Fact]
    public void ACloseRequestClosesTheScreenEndsTheDialogAndAnswersMinusOne()
    {
        var rig = new Rig();
        rig.World.Screens.Dialog = true;
        rig.World.Inventory.State.SelectedActor = 2;

        var answer = rig.Message.Message(GuiMessage.CloseRequest());

        Assert.Equal(-1, answer);
        Assert.False(rig.World.Screens.Dialog);
        Assert.Equal(RememberedScreenKind.Spells, rig.World.Screens.RememberedScreen[2]);
        Assert.Null(rig.World.ScreenWindow.Controls);
        Assert.Empty(rig.Hud.Calls);
    }

    [Theory]
    [InlineData(0x1655, false)]
    [InlineData(0x2E43, false)]
    [InlineData(0x2E63, false)]
    [InlineData(0x1E61, true)]
    [InlineData(0x1F73, true)]
    public void AKeyGoesToTheMainCallbackExceptUAndC(int key, bool forwarded)
    {
        var rig = new Rig();

        var answer = rig.Message.Message(GuiMessage.KeyPressed(key));

        Assert.Equal(0, answer);
        Assert.Equal(forwarded ? ["main 6"] : [], rig.Hud.Calls);
    }

    [Fact]
    public void TheCloserTheCallbacksAreGivenClosesTheScreen()
    {
        var rig = new Rig();
        rig.World.Inventory.State.SelectedActor = 1;

        rig.Message.Message(GuiMessage.KeyPressed(0x1E61));
        rig.Hud.LastCloser!();

        Assert.Null(rig.World.ScreenWindow.Controls);
        Assert.Equal(RememberedScreenKind.Spells, rig.World.Screens.RememberedScreen[1]);
    }

    [Theory]
    [InlineData(0x2C28)]
    [InlineData(0x2C2A)]
    [InlineData(0x2C36)]
    [InlineData(0x2BCD)]
    [InlineData(0x283C)]
    public void AnyOtherControlGoesToThePartyStripsCallback(int control)
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Click(control));

        Assert.Equal([$"strip {control:X}"], rig.Hud.Calls);
    }

    [Fact]
    public void TheScreensOwnButtonDoesNothing()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Click(0x2C29));

        Assert.Empty(rig.Hud.Calls);
        Assert.Empty(rig.States);
    }

    // ---- the strip and the waiting power

    [Fact]
    public void AClickOnTheMapViewWhileAPowerWaitsBeginsItsTargeting()
    {
        var rig = new Rig();
        rig.World.Inventory.State.PortraitTarget = 1;
        rig.World.Inventory.State.PendingDescriptor = 5;
        rig.World.ItemUse.ActiveActor = 2;

        rig.Click(0x2844);

        Assert.Equal(["strip 2844"], rig.Hud.Calls);
        Assert.True(rig.World.Targeting.Active);
        Assert.Equal((2, 5 + 0x5208, 5), (rig.World.Targeting.State.Caster, rig.World.Targeting.State.Aux, rig.World.Targeting.State.Power));
    }

    [Theory]
    [InlineData(0x8A, 0x8A + 0xB2E)]
    [InlineData(0xAB, 0xAB + 0xB2E)]
    [InlineData(0xAC, 0x1779)]
    [InlineData(0xC3, 0x1779)]
    public void TheIconOfTheWaitingPowerDependsOnItsRange(int power, int icon)
    {
        var rig = new Rig();
        rig.World.Inventory.State.PortraitTarget = 1;
        rig.World.Inventory.State.PendingDescriptor = (short)power;

        rig.Click(0x2844);

        Assert.Equal(icon, rig.World.Targeting.State.Aux);
    }

    [Fact]
    public void APowerBeyondTheTableIsNotBegun()
    {
        var rig = new Rig();
        rig.World.Inventory.State.PortraitTarget = 1;
        rig.World.Inventory.State.PendingDescriptor = 0xC4;

        rig.Click(0x2844);

        Assert.False(rig.World.Targeting.Active);
    }

    [Fact]
    public void WithNoPowerWaitingOrAnotherControlNoTargetingBegins()
    {
        var rig = new Rig();
        rig.World.Inventory.State.PendingDescriptor = 5;
        rig.Click(0x2844);
        rig.World.Inventory.State.PortraitTarget = 1;
        rig.Click(0x2845);

        Assert.False(rig.World.Targeting.Active);
    }

    // ---- the portraits

    [Fact]
    public void APortraitInCombatGivesTheNoticeAndNothingElse()
    {
        var rig = new Rig();
        rig.World.Registers.Mode = 1;

        rig.Click(0x2C25);

        Assert.Contains("message NOT IN COMBAT", rig.Host.Calls);
        Assert.Empty(rig.Hud.Calls);
        Assert.Empty(rig.Validated);
    }

    [Fact]
    public void APortraitGoesToThePortraitCallbackAndTheMembersListsAreMadeValid()
    {
        var rig = new Rig();
        rig.Member(0, SpellScreenState.WizardSpells, wizard: 3);

        rig.Click(0x2C25);

        Assert.Equal(["portrait 2C25"], rig.Hud.Calls);
        Assert.Equal(RememberedScreenKind.Spells, rig.World.Screens.RememberedScreen[0]);
        Assert.Equal([0], rig.Validated);
        Assert.Equal("WIZARD", rig.Label(0x2C37));
        Assert.Equal(3, rig.World.HudText.LevelOrPicks);
        Assert.Equal("TOGGLE", rig.World.HudHelp.FirstPowerHelp);
        Assert.Equal(OriginalText.Get(OriginalMessage.SelectSpellLevel), rig.World.HudHelp.SecondPowerHelp);
        Assert.True(rig.Presents >= 1);
    }

    [Fact]
    public void ABothKindsMemberSetsTheFlagAndAPriestListTakesThePriestLevel()
    {
        var rig = new Rig();
        rig.Member(0, SpellScreenState.PriestSpells, priest: 2, wizard: 4);

        rig.Click(0x2C24);

        Assert.Equal(1, rig.State.BothKinds);
        Assert.Equal(2, rig.World.HudText.LevelOrPicks);
        Assert.Equal("PRIEST", rig.Label(0x2C37));
    }

    [Fact]
    public void APsionicListNamesTheGroupAndTheDisciplineHint()
    {
        var rig = new Rig();
        rig.Member(0, SpellScreenState.PsionicPowers, group: 2);

        rig.Click(0x2C24);

        Assert.Equal("PSIONIC", rig.Label(0x2C37));
        Assert.Equal("Telepath", rig.Label(0x2C38));
        Assert.Equal("DISCIPLINE", rig.World.HudHelp.SecondPowerHelp);
    }

    [Fact]
    public void AMemberWithNoListHasEmptyLabelsAndNoHints()
    {
        var rig = new Rig();
        rig.Member(0, SpellScreenState.NoList);
        rig.State.Listed = 5;
        rig.World.HudHelp.FirstPowerHelp = "old";

        rig.Click(0x2C24);

        Assert.Equal(0, rig.State.Listed);
        Assert.Equal("", rig.Label(0x2C37));
        Assert.Null(rig.World.HudHelp.FirstPowerHelp);
        Assert.Null(rig.World.HudHelp.SecondPowerHelp);
    }

    [Fact]
    public void ACallbackThatClosedTheScreenEndsTheClick()
    {
        var rig = new Rig();
        rig.Hud.CloseOnPortrait = true;
        rig.Member(0, SpellScreenState.WizardSpells, wizard: 3);

        rig.Click(0x2C26);

        Assert.Equal(["portrait 2C26"], rig.Hud.Calls);
        Assert.Empty(rig.Validated);
    }

    [Fact]
    public void AWaitingPowerIsCastOnTheMemberWhosePortraitWasClicked()
    {
        var rig = new Rig();
        rig.World.Inventory.State.PortraitTarget = 1;
        rig.World.Inventory.State.PendingDescriptor = 200;                               // beyond the table: the dispatcher answers 0 at once
        rig.World.Engine.Input.ControlMode = 5;
        rig.World.Engine.Input.UpdateMode = 5;

        rig.Click(0x2C26);

        Assert.Empty(rig.Hud.Calls);
        Assert.Equal(0, rig.World.Inventory.State.PortraitTarget);
        Assert.Equal((1, 1), (rig.World.Engine.Input.ControlMode, rig.World.Engine.Input.UpdateMode));
        Assert.Contains("cursor 1771 1", rig.Base.Log);
        Assert.NotNull(rig.World.ScreenWindow.Controls);                               // out of combat the screen stays
    }

    [Fact]
    public void AModifiedClickWhileAPowerWaitsIsTheOrdinaryClick()
    {
        var rig = new Rig();
        rig.World.Inventory.State.PortraitTarget = 1;
        rig.Member(0, SpellScreenState.NoList);

        rig.Click(0x2C26, modifier: 8);

        Assert.Equal(["portrait 2C26"], rig.Hud.Calls);
        Assert.Equal(1, rig.World.Inventory.State.PortraitTarget);
    }

    [Fact]
    public void CastingInCombatSpendsTheActionAndClosesTheScreen()
    {
        var rig = new Rig();
        rig.World.Registers.Mode = 1;
        rig.World.Inventory.State.PortraitTarget = 1;
        rig.World.Inventory.State.PendingDescriptor = 200;
        rig.World.Inventory.State.SelectedActor = 1;
        rig.World.SuspendScene();

        rig.Click(0x2C25);

        Assert.Null(rig.World.ScreenWindow.Controls);
        Assert.Equal(RememberedScreenKind.Spells, rig.World.Screens.RememberedScreen[1]);
        Assert.Equal(1, rig.World.SceneMode);                                          // the scene is resumed
    }

    // ---- the kind button

    [Theory]
    [InlineData(1, 2, 4, 0xFF, 2, 4)]                  // priest to wizard when the wizard level is above 0
    [InlineData(1, 2, 0, 1, 3, -1)]                    // priest to psionic when there is no wizard level
    [InlineData(1, 2, 0, 0xFF, 1, 2)]                  // priest, nothing else: priest again
    [InlineData(2, 2, 4, 1, 3, -1)]                    // wizard to psionic
    [InlineData(2, 2, 4, 0xFF, 1, 2)]                  // wizard, no group: priest
    [InlineData(2, 0, 4, 0xFF, 2, 4)]                  // wizard, no group, no priest level: wizard again
    [InlineData(3, 2, 4, 1, 1, 2)]                     // psionic to priest
    [InlineData(3, 0, 4, 1, 2, 4)]                     // psionic to wizard when there is no priest level
    [InlineData(3, 0, 0, 1, 3, -1)]                    // psionic with nothing else stays
    public void TheKindButtonStepsThroughTheListsThatHaveSomething(int kind, int priest, int wizard, int group, int expectedKind, int expectedLevel)
    {
        var rig = new Rig();
        rig.Member(0, (byte)kind, (byte)priest, (byte)wizard, (byte)group);
        rig.World.HudText.LevelOrPicks = 9;

        Assert.Equal(0, rig.Click(0x2C37));

        Assert.Equal(expectedKind, rig.State.Kind[0]);
        Assert.Equal(expectedLevel < 0 ? 9 : expectedLevel, rig.World.HudText.LevelOrPicks);
        Assert.Equal(new[] { "PRIEST", "WIZARD", "PSIONIC" }[expectedKind - 1], rig.Label(0x2C37));
    }

    [Fact]
    public void TheKindButtonIsPressedThenReleasedAndShowsTheWindowAndChoosesTheCursor()
    {
        var rig = new Rig();
        rig.Member(0, SpellScreenState.PriestSpells, priest: 2, wizard: 4);
        var presents = rig.Presents;

        rig.Click(0x2C37);

        Assert.Equal(["2C37=4", "2C37=5"], rig.States.Where(s => s.StartsWith("2C37", StringComparison.Ordinal)).ToList());
        Assert.True(rig.Presents >= presents + 2);
        Assert.Contains("cursor 1771 1", rig.Base.Log);
        Assert.Contains("control 2C38 'LEVEL 4'", rig.Base.Canvas.Log);
    }

    [Fact]
    public void TheKindButtonOfAPsionicListNamesTheGroup()
    {
        var rig = new Rig();
        rig.Member(0, SpellScreenState.WizardSpells, wizard: 4, group: 1);

        rig.Click(0x2C37);

        Assert.Equal("PSIONIC", rig.Label(0x2C37));
        Assert.Equal("Metabol", rig.Label(0x2C38));
    }

    [Fact]
    public void AMemberWithNoCharacterIgnoresTheHeaderButtons()
    {
        var rig = new Rig();
        rig.Member(1, SpellScreenState.PriestSpells, priest: 2, wizard: 4);
        BinaryPrimitives.WriteInt16LittleEndian(rig.World.CombatRecords.Character(1)[0x10..], 0);

        rig.Click(0x2C37);
        rig.Click(0x2C38);

        Assert.Empty(rig.States);
        Assert.Equal(SpellScreenState.PriestSpells, rig.State.Kind[1]);
    }

    // ---- the level button

    [Theory]
    [InlineData(SpellScreenState.PriestSpells)]
    [InlineData(SpellScreenState.WizardSpells)]
    public void AClickUpWithNothingCastableStartsAtLevelOne(int kind)
    {
        var rig = new Rig();
        rig.Member(0, (byte)kind, priest: 3, wizard: 3);
        rig.World.HudText.LevelOrPicks = 3;

        rig.Click(0x2C38);

        Assert.Equal(1, rig.World.HudText.LevelOrPicks);
        Assert.Equal(1, (kind == SpellScreenState.PriestSpells ? rig.State.PriestLevel : rig.State.WizardLevel)[0]);
        Assert.Equal(3, (kind == SpellScreenState.PriestSpells ? rig.State.WizardLevel : rig.State.PriestLevel)[0]);
        Assert.Contains("control 2C38 'LEVEL 1'", rig.Base.Canvas.Log);
    }

    [Theory]
    [InlineData(SpellScreenState.PriestSpells)]
    [InlineData(SpellScreenState.WizardSpells)]
    public void AClickDownTakesALevelOff(int kind)
    {
        var rig = new Rig();
        rig.Member(0, (byte)kind, priest: 3, wizard: 3);
        rig.World.HudText.LevelOrPicks = 3;

        rig.Click(0x2C38, modifier: 8);

        Assert.Equal(2, rig.World.HudText.LevelOrPicks);
        Assert.Equal(2, (kind == SpellScreenState.PriestSpells ? rig.State.PriestLevel : rig.State.WizardLevel)[0]);
    }

    [Fact]
    public void ALevelClickedDownToZeroAsksForTheFirstCastableLevelAndStops()
    {
        var rig = new Rig();
        rig.Member(0, SpellScreenState.WizardSpells, wizard: 1);
        rig.World.HudText.LevelOrPicks = 1;

        rig.Click(0x2C38, modifier: 8);

        Assert.Equal(0, rig.World.HudText.LevelOrPicks);
        Assert.Equal(0, rig.State.WizardLevel[0]);
    }

    [Fact]
    public void ThePsionicLevelButtonStepsTheGroupAndStartsOverAfterTheLast()
    {
        var rig = new Rig();
        rig.World.PowerTable = PartyScreenRulesTests.Table((0, 1), (1, 2));
        PartyScreenRulesTests.Know(rig.World, 0, 0, 1);
        rig.Member(0, SpellScreenState.PsionicPowers, group: 0xFF);

        rig.Click(0x2C38);
        Assert.Equal(1, rig.State.PowerGroup[0]);
        Assert.Equal("Metabol", rig.Label(0x2C38));

        rig.Click(0x2C38, modifier: 8);                                               // down is the same for the groups
        Assert.Equal(2, rig.State.PowerGroup[0]);

        rig.Click(0x2C38);                                                           // none after the last: it asks again and starts over
        Assert.Equal(1, rig.State.PowerGroup[0]);
    }

    [Fact]
    public void TheLevelButtonOfAMemberWithNoListDoesNothingButPressAndRelease()
    {
        var rig = new Rig();
        rig.Member(0, SpellScreenState.NoList);

        rig.Click(0x2C38);

        Assert.Equal(["2C38=4", "2C38=5"], rig.States);
        Assert.Equal(0, rig.State.PriestLevel[0]);
    }
}
