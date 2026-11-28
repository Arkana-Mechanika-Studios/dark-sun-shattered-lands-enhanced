using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The list buttons of the party's spell and psionic screen (sub_90391, mechanical symbolic assembly read against the disassembly). No original case captured the callback; the
/// expectations are worked out from the code.
/// </summary>
public sealed class SpellListButtonTests
{
    private const int Member = 1;
    private const int Left = 100;
    private const int Top = 50;
    private const int DataSegment = 297312;
    private const int PowerBlock = 282512;
    private const int Spell = 5;
    private const int Power = 3;

    // a spell number past the power table: it needs no target and its cast does nothing
    private const int Blank = 200;

    // the texts the callback reads, at the data-segment offsets the original uses
    private static readonly (int Offset, string Text)[] Texts =
    [
        (0x31AF, OriginalText.Get(OriginalMessage.SpellListHelpFormat)), (0x31CB, " "), (0x31CD, "S "), (0x31D0, OriginalText.Get(OriginalMessage.SpellListZeroFormat)), (0x31ED, OriginalText.Get(OriginalMessage.SpellListPluralFormat)),
        (0x3208, "%Fs %u^ %u|"), (0x3112, ""), (0x3214, "CANT START"), (0x322D, "NEED REST"), (0x323E, "WAS HIT"), (0x324B, "NO CASTING"),
        (0x3300, "Fireball"), (0x3310, "Mind Thrust"),
    ];

    private sealed class Rig
    {
        public Rig()
        {
            Q = new QuickSpellWindowTests.Rig();
            World.Inventory.State.SelectedActor = Member;
            World.SpellWindow.Window = Canvas;
            World.ScreenWindow.Frames = new NamedBitmap("frames", 20, 20, []);
            World.ScreenWindow.Left = Left;
            World.ScreenWindow.Top = Top;
            World.ScreenWindow.Controls = new GuiControls(Enumerable.Range(0, 4)
                .Select(i => new GuiControlRecord(GuiControlTag.Apfm, SpellListButton.FirstControl + i, 10 + 30 * i, 5, 20, 20)));
            var exe = new byte[DataSegment + 0x3600];
            foreach (var (offset, text) in Texts)
            {
                Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
            }
            // the names: the spell record's near pointer at 3FB9:01A1 + 7 * spell and the psionic record's at 3FB9:0006 + 8 * power
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(PowerBlock + 0x19C + 5 + 7 * Spell), 0x3300);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(PowerBlock + 6 + 8 * Power), 0x3310);
            World.InterfaceData = PartsData.FromExecutable(exe);
            World.Spells.LoadTables(exe);
            World.SpellLists.LoadTables(exe);
            World.CombatAi.Tables = AiTables.FromExecutable(exe);
            Tables();
            Q.Draws.Calls.Clear();
            Button = new SpellListButton(World, Q.Services, () => Q.Base.Window);
        }

        public QuickSpellWindowTests.Rig Q { get; }

        public GameWorld World => Q.World;

        public PartsCanvas Canvas { get; } = new() { Left = Left, Top = Top };

        public SpellListButton Button { get; }

        public byte[] Records { get; } = new byte[196 * 32];

        public byte[] Psionic { get; } = new byte[1378];

        public List<string> Draws => Q.Draws.Calls;

        public SpellScreenState State => World.SpellScreenState;

        // the power table over the records and the psionic block as they stand now
        public void Tables() => World.PowerTable = ExecutablePowerTable.FromRecords(Records).WithBlocks(null, Psionic);

        // the screen's list: the kind of list of the member and the entries
        public void List(byte kind, params int[] entries)
        {
            State.Kind[Member] = kind;
            for (var i = 0; i < entries.Length; i++)
            {
                State.Entries[i] = (short)entries[i];
            }
            State.Listed = State.Count = (short)entries.Length;
        }

        public void Counter(int at, int level, int value) => World.ItemUse.SetMemoryByte(at + Member * 30 + level, (byte)value);

        public void DetailsOpen() => typeof(ItemUse).GetProperty(nameof(ItemUse.DetailsOpen))!.GetSetMethod(true)!.Invoke(World.ItemUse, [true]);

        public int Send(int index, int action) => Button.Message(GuiMessage.Of(GuiNotifications.NotifyEvent, SpellListButton.FirstControl + index, action));

        public string Frame(int index, int frame, bool shown = true) => $"draw frames {Left + 10 + 30 * index} {Top + 5} {frame} {(shown ? "shown" : "quiet")}";

        public bool Wrote(string text) => Canvas.Log.Any(l => l.EndsWith($",{text}]", StringComparison.Ordinal));

        public void Armed() => World.SpellWindow.GroupPictureArmed = true;

        public List<string> Cursors => Q.Base.Log.Where(entry => entry.StartsWith("cursor", StringComparison.Ordinal)).ToList();
    }

    // ---- the guard

    [Fact]
    public void AButtonPastTheEndOfTheListDoesNothing()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);

        Assert.Equal(0, rig.Send(1, GuiPointerAction.Enter));
        Assert.Equal(0, rig.Send(-1, GuiPointerAction.Enter));

        Assert.Empty(rig.Draws);
        Assert.Empty(rig.Canvas.Log);
    }

    [Fact]
    public void AnEmptyListDoesNothing()
    {
        var rig = new Rig();
        rig.State.Kind[Member] = SpellScreenState.PriestSpells;
        rig.State.Listed = 0;

        rig.Send(0, GuiPointerAction.Release);

        Assert.Empty(rig.Draws);
        Assert.Empty(rig.Canvas.Log);
    }

    [Fact]
    public void AnUnknownActionDoesNothing()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);

        Assert.Equal(0, rig.Send(0, 0x10));

        Assert.Empty(rig.Draws);
        Assert.Empty(rig.Canvas.Log);
    }

    // ---- the pointer

    [Fact]
    public void ThePointerEnteringASpellDrawsTheHoverFrameAndWritesItsName()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, 9, Spell);

        rig.Send(1, GuiPointerAction.Enter);

        Assert.Equal([rig.Frame(1, 4)], rig.Draws);
        Assert.True(rig.Wrote("FIREBALL"));
    }

    [Fact]
    public void ThePointerLeavingASpellDrawsThePlainFrameAndWritesTheCountsLeft()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);
        rig.State.PriestLevel[Member] = 3;
        rig.Counter(0x4B08, 3, 2);

        rig.Send(0, GuiPointerAction.Leave);

        Assert.Equal([rig.Frame(0, 5)], rig.Draws);
        Assert.True(rig.Wrote("2 LEVEL 3 SPELLS TO CAST"));
    }

    [Fact]
    public void OneSpellLeftIsNotPluralAndNoneLeftIsZero()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }


        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);
        rig.State.PriestLevel[Member] = 3;
        rig.Counter(0x4B08, 3, 1);

        rig.Send(0, GuiPointerAction.Leave);
        Assert.True(rig.Wrote("1 LEVEL 3 SPELL TO CAST"));

        rig.Counter(0x4B08, 3, 0);
        rig.Send(0, GuiPointerAction.Leave);
        Assert.True(rig.Wrote("ZERO LEVEL 3 SPELLS TO CAST"));
    }

    [Fact]
    public void TheWizardSpellsReadTheirOwnLevelAndCounters()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }

        var rig = new Rig();
        rig.List(SpellScreenState.WizardSpells, Spell);
        rig.State.PriestLevel[Member] = 3;
        rig.State.WizardLevel[Member] = 2;
        rig.Counter(0x4B08, 3, 7);
        rig.Counter(0x4B11, 2, 4);

        rig.Send(0, GuiPointerAction.Leave);

        Assert.True(rig.Wrote("4 LEVEL 2 SPELLS TO CAST"));
    }

    [Fact]
    public void AMembersOtherSlotsCountersAreNotRead()
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }

        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);
        rig.State.PriestLevel[Member] = 3;
        rig.World.ItemUse.SetMemoryByte(0x4B08 + 3, 5);                           // member 0's counter of level 3

        rig.Send(0, GuiPointerAction.Leave);

        Assert.True(rig.Wrote("ZERO LEVEL 3 SPELLS TO CAST"));
    }

    [Fact]
    public void WhileTheItemDetailsAreOpenThePointerDoesNothing()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);
        rig.DetailsOpen();

        rig.Send(0, GuiPointerAction.Enter);
        rig.Send(0, GuiPointerAction.Leave);

        Assert.Empty(rig.Draws);
        Assert.Empty(rig.Canvas.Log);
    }

    [Fact]
    public void ThePointerEnteringAPsionicPowerWritesItsNameAndTheFormulaAndCost()
    {
        // the record byte 0xD1: the ability 1, the adjustment 0xD1 >> 3 as a signed byte (-6); the ability score 17, the level 3, the cost byte 5
        var rig = new Rig();
        rig.Psionic[Power * 8] = 0xD1;
        rig.Psionic[Power * 8 + 1] = 5;
        rig.Tables();
        rig.List(SpellScreenState.PsionicPowers, Power);
        rig.World.CombatRecords.Combatant(Member)[CombatRecords.Abilities + 1] = 17;
        rig.World.CombatState.PowerFlags[Member * 0x22 + Power] = 3 << 3;

        rig.Send(0, GuiPointerAction.Enter);

        Assert.Equal([rig.Frame(0, 4)], rig.Draws);
        Assert.True(rig.Wrote("MIND THRUST 13^ 5|"));                             // 17 - 6 + 3 - 1
    }

    [Fact]
    public void ThePowerWithTheStrengthCostCostsTwiceTheStrengthShortOf24()
    {
        var rig = new Rig();
        rig.Tables();
        rig.List(SpellScreenState.PsionicPowers, 0x99 - 0x8A);
        rig.World.CombatRecords.Combatant(Member)[CombatRecords.Abilities] = 10;
        rig.World.CombatState.PowerFlags[Member * 0x22 + 0x0F] = 1 << 3;

        rig.Send(0, GuiPointerAction.Enter);

        Assert.Contains(rig.Canvas.Log, l => l.EndsWith("^ 28|]", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePointerLeavingAPsionicPowerWritesTheEmptyText()
    {
        var rig = new Rig();
        rig.Psionic[Power * 8 + 1] = 5;
        rig.Tables();
        rig.List(SpellScreenState.PsionicPowers, Power);
        rig.Send(0, GuiPointerAction.Enter);
        var written = rig.Canvas.Log.Count;

        rig.Send(0, GuiPointerAction.Leave);

        Assert.Equal([rig.Frame(0, 4), rig.Frame(0, 5)], rig.Draws);
        Assert.True(rig.Canvas.Log.Count > written);
        Assert.Contains(rig.Canvas.Log.Skip(written), l => l.EndsWith(",]", StringComparison.Ordinal));
    }

    // ---- the arming and the right button

    [Fact]
    public void TheArmedActionArmsTheButtons()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);

        rig.Send(0, GuiPointerAction.Press);

        Assert.True(rig.World.SpellWindow.GroupPictureArmed);
    }

    [Fact]
    public void TheRightButtonWritesTheNameAndShowsTheDescriptionOfThePowerPlusOneArmedOrNot()
    {
        var rig = new Rig();
        rig.World.ItemDescriptionWindow = new ItemDescription(rig.World, rig.Q.Description);
        rig.List(SpellScreenState.PriestSpells, Spell);

        rig.Send(0, GuiPointerAction.RightRelease);

        Assert.True(rig.Wrote("FIREBALL"));
        Assert.Contains("icon 520D", rig.Q.Description.Log);                      // the counter 6 (the spell 5 plus one): the icon 0x5208 + 5
        Assert.False(rig.World.SpellWindow.GroupPictureArmed);
    }

    [Fact]
    public void TheRightButtonOnAPsionicPowerDescribesThePowerPlus0x8BAndAnOpenDetailsAreClosedFirst()
    {
        var rig = new Rig();
        rig.World.ItemDescriptionWindow = new ItemDescription(rig.World, rig.Q.Description);
        rig.List(SpellScreenState.PsionicPowers, Power);
        rig.DetailsOpen();
        var shown = rig.Q.Base.Manager.Log.Count;

        rig.Send(0, GuiPointerAction.RightRelease);

        Assert.False(rig.World.ItemUse.DetailsOpen);
        Assert.True(rig.Q.Base.Manager.Log.Count > shown);                        // the screen shown again
        Assert.Contains("icon BBB", rig.Q.Description.Log);                       // the counter 0x8E (the power plus 0x8B): the icon 0xBB8 + 0x8D - 0x8A
    }

    // ---- the click

    [Fact]
    public void AClickOnAButtonThatIsNotArmedDoesNothing()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);

        rig.Send(0, GuiPointerAction.Release);

        Assert.Empty(rig.Draws);
        Assert.Empty(rig.Canvas.Log);
        Assert.Empty(rig.Cursors);
    }

    [Fact]
    public void APsionicPowerTheMemberCannotStartIsRefusedOnTheDescriptionLine()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PsionicPowers, Power);
        rig.Armed();

        rig.Send(0, GuiPointerAction.Release);

        Assert.True(rig.Wrote("CANT START"));
        Assert.True(rig.World.SpellWindow.GroupPictureArmed);
        Assert.Empty(rig.Draws);
    }

    [Fact]
    public void ASpellWithNoneLeftAtTheShownLevelIsRefusedForBothKinds()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);
        rig.State.PriestLevel[Member] = 3;
        rig.State.WizardLevel[Member] = 2;
        rig.Armed();

        rig.Send(0, GuiPointerAction.Release);
        Assert.True(rig.Wrote("NEED REST"));

        rig.List(SpellScreenState.WizardSpells, Spell);
        rig.Counter(0x4B08, 3, 1);
        rig.World.HudText.DescriptionSum = 0;
        rig.Canvas.Log.Clear();
        rig.Send(0, GuiPointerAction.Release);
        Assert.True(rig.Wrote("NEED REST"));                                      // the wizard counters are 0x4B11, not the priest's
        Assert.Empty(rig.Draws);
    }

    [Fact]
    public void AMemberWhoHasActedInCombatIsRefusedButOneOutsideCombatIsNot()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);
        rig.State.PriestLevel[Member] = 3;
        rig.Counter(0x4B08, 3, 2);
        rig.World.CombatState.Acted[Member] = 1;
        rig.World.Registers.Mode = 1;
        rig.Armed();

        rig.Send(0, GuiPointerAction.Release);

        Assert.True(rig.Wrote("WAS HIT"));
        Assert.Empty(rig.Draws);
    }

    [Fact]
    public void AMemberOutOfPlayIsRefusedASpellButNotAPsionicPower()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Spell);
        rig.State.PriestLevel[Member] = 3;
        rig.Counter(0x4B08, 3, 2);
        BinaryPrimitives.WriteInt16LittleEndian(rig.World.CombatRecords.Character(Member)[16..], 0);
        rig.Armed();

        rig.Send(0, GuiPointerAction.Release);

        Assert.True(rig.Wrote("NO CASTING"));
        Assert.Empty(rig.Draws);
    }

    [Fact]
    public void ASpellWithNoTargetKindIsCastAtOnceAndTheUseFinalized()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Blank);
        rig.State.PriestLevel[Member] = 3;
        rig.Counter(0x4B08, 3, 2);
        rig.Armed();

        rig.Send(0, GuiPointerAction.Release);

        Assert.False(rig.World.SpellWindow.GroupPictureArmed);
        Assert.Equal([rig.Frame(0, 5, shown: false)], rig.Draws);                 // the screen stays up outside combat
        Assert.Equal(["cursor 52D0 1", "cursor 1771 1"], rig.Cursors);
        Assert.False(rig.World.Targeting.Active);
        Assert.Equal(ItemUse.NoMode, rig.World.ItemUse.ActiveMode);               // the context was set and finalized
    }

    [Fact]
    public void ACastInCombatAlsoGivesTheScreenUpAndResumesTheScene()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Blank);
        rig.State.PriestLevel[Member] = 3;
        rig.Counter(0x4B08, 3, 2);
        rig.World.Registers.Mode = 1;
        rig.World.SceneMode = 2;
        rig.Armed();

        rig.Send(0, GuiPointerAction.Release);

        Assert.Contains("close spell", rig.Draws);
        Assert.Equal(1, rig.World.SceneMode);
    }

    [Fact]
    public void ACastPutsTheInputModesThatWereTargetingBack()
    {
        var rig = new Rig();
        rig.List(SpellScreenState.PriestSpells, Blank);
        rig.State.PriestLevel[Member] = 3;
        rig.Counter(0x4B08, 3, 2);
        rig.World.Engine.Input.ControlMode = 5;
        rig.World.Engine.Input.UpdateMode = 5;
        rig.Armed();

        rig.Send(0, GuiPointerAction.Release);

        Assert.Equal(1, rig.World.Engine.Input.ControlMode);
        Assert.Equal(1, rig.World.Engine.Input.UpdateMode);
    }

    [Fact]
    public void ASpellThatNamesAMemberWaitsForAPortrait()
    {
        var rig = new Rig();
        rig.Records[Spell * 32 + 12] = 3;
        rig.Tables();
        rig.List(SpellScreenState.PriestSpells, 9, Spell);
        rig.State.PriestLevel[Member] = 3;
        rig.Counter(0x4B08, 3, 2);
        rig.Armed();

        rig.Send(1, GuiPointerAction.Release);

        Assert.Equal(Spell, rig.World.ItemUse.PendingDescriptor);
        Assert.Equal(1, rig.World.ItemUse.PortraitPending);
        Assert.False(rig.World.Targeting.Active);
        Assert.Equal(0, rig.World.ItemUse.ActiveMode);                            // the context stays for the cast on the portrait
        Assert.Equal(Spell, rig.World.ItemUse.ActiveIndex);
        Assert.Equal(["cursor 520D 1"], rig.Cursors);
        Assert.DoesNotContain("close spell", rig.Draws);
    }

    [Fact]
    public void ASpellThatNeedsATargetOnTheMapBeginsTheTargetingAfterTheScreenIsGivenUp()
    {
        var rig = new Rig();
        rig.Records[Spell * 32 + 12] = 1;
        rig.Tables();
        rig.List(SpellScreenState.WizardSpells, Spell);
        rig.State.WizardLevel[Member] = 2;
        rig.Counter(0x4B11, 2, 1);
        rig.World.SceneMode = 2;
        rig.Armed();

        rig.Send(0, GuiPointerAction.Release);

        Assert.Contains("close spell", rig.Draws);
        Assert.Equal(1, rig.World.SceneMode);
        Assert.True(rig.World.Targeting.Active);
        Assert.Equal(Spell, rig.World.Targeting.State.Power);
        Assert.Equal(Member, rig.World.Targeting.State.Caster);
        Assert.Equal(0x5208 + Spell, rig.World.Targeting.State.Aux);
        Assert.Equal(1, rig.World.ItemUse.ActiveMode);                            // the second kind of spell
        Assert.Equal(5, rig.World.Engine.Input.ControlMode);
    }

    [Fact]
    public void APsionicPowerIsTheContextModeTwoWithItsNumberPlus0x8AAndTheIconPlus0xBB8()
    {
        var rig = new Rig();
        rig.Records[(0x8A + Power) * 32 + 12] = 1;
        rig.Psionic[Power * 8 + 1] = 5;
        rig.Tables();
        rig.List(SpellScreenState.PsionicPowers, Power);
        rig.World.CombatState.PowerFlags[Member * 0x22 + Power] = 0x08;
        BinaryPrimitives.WriteInt16LittleEndian(rig.World.CombatRecords.Combatant(Member)[CombatRecords.PsionicPoints..], 10);
        rig.Armed();

        rig.Send(0, GuiPointerAction.Release);

        Assert.Equal(2, rig.World.ItemUse.ActiveMode);
        Assert.Equal(0x8A + Power, rig.World.ItemUse.ActiveIndex);
        Assert.True(rig.World.Targeting.Active);
        Assert.Equal(0xBB8 + Power, rig.World.Targeting.State.Aux);
        Assert.Equal(0x8A + Power, rig.World.Targeting.State.Power);
    }
}
