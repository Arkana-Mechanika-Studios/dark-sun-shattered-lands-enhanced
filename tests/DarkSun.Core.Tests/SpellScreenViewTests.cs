using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// What the party's spell and psionic screen draws (overlay 198, sub_90C36 and sub_90E79), from the original's symbolic assembly: the list it builds, the frame and
/// icon of each entry and the dimming, and the group picture. The original has no captured case for them.
/// </summary>
public sealed class SpellScreenViewTests
{
    private const int Member = 1;
    private const int Left = 100;
    private const int Top = 50;

    // the executable's 3FB9 block: the power record of spell n has its counter group at +0x19C + 7 * n, its kinds byte next
    private const int PowerBlock = 282512;

    private sealed class Rig
    {
        public GameWorld World { get; }

        public RecordingPartyPresentation Draws { get; } = new();

        public List<string> Log { get; } = [];

        public NamedBitmap Frames { get; }

        public Rig(ExecutablePowerTable? table = null)
        {
            World = PartyScreenRulesTests.PartyWorld(table);
            Frames = new NamedBitmap("frames", 20, 20, Log);
            World.PartyPresentation = Draws;
            World.Inventory.State.SelectedActor = Member;
            var window = World.ScreenWindow;
            window.Left = Left;
            window.Top = Top;
            window.Frames = Frames;
            // the list buttons 0x2BCD to 0x2BD1 in a row, and the group picture's control 0x2BEF
            window.Controls = new GuiControls(Enumerable.Range(0, 5)
                .Select(i => new GuiControlRecord("APFM", ScreenWindow.FirstListControl + i, 10 + 30 * i, 5, 20, 20))
                .Append(new GuiControlRecord("APFM", ScreenWindow.FirstListControl + 0x22, 200, 9, 20, 20)));
            // the member is a character in play
            BinaryPrimitives.WriteInt16LittleEndian(World.CombatRecords.Character(Member)[16..], -4);
            World.CombatRecords.Combatant(Member)[CombatRecords.Status] = 1;
        }

        public NamedBitmap Icon(int id)
        {
            var icon = new NamedBitmap($"icon{id:X}", 16, 16, Log);
            Draws.Icons[id] = icon;
            return icon;
        }

        public void Screen(byte kind, byte priestLevel = 0, byte wizardLevel = 0, byte group = 0)
        {
            var state = World.SpellScreenState;
            state.Kind[Member] = kind;
            state.PriestLevel[Member] = priestLevel;
            state.WizardLevel[Member] = wizardLevel;
            state.PowerGroup[Member] = group;
        }
    }

    // the frame and the icon of the list index i, relative to the window: the control sits at (10 + 30 i, 5)
    private static string Frame(int index, int frame, string frames = "frames") => $"draw {frames} {Left + 10 + 30 * index} {Top + 5} {frame} quiet";

    private static string Picture(int index, string icon) => $"draw {icon} {Left + 11 + 30 * index} {Top + 6} 0 quiet";

    private static ExecutablePowerTable PowerTable() => PartyScreenRulesTests.Table((0, 1), (3, 2), (5, 1), (7, 1));

    [Fact]
    public void APsionicListHoldsTheKnownPowersOfTheGroupAndDrawsEachInAFrame()
    {
        var rig = new Rig(PowerTable());
        PartyScreenRulesTests.Know(rig.World, Member, 0, 3, 5);
        rig.Icon(0xBB8 + 0);
        rig.Icon(0xBB8 + 5);
        rig.Screen(SpellScreenState.PsionicPowers, group: 1);

        rig.World.SpellScreenView.BuildList();

        var state = rig.World.SpellScreenState;
        Assert.Equal((short)2, state.Count);
        Assert.Equal((short)2, state.Listed);
        Assert.Equal([0, 5], state.Entries[..2]);
        Assert.Equal(["load icon BB8", Frame(0, 2), Picture(0, "iconBB8"), "load icon BBD", Frame(1, 2), Picture(1, "iconBBD")], rig.Draws.Calls);
    }

    [Fact]
    public void AnEntryWithoutAnIconIsNotDrawnAtAll()
    {
        var rig = new Rig(PowerTable());
        PartyScreenRulesTests.Know(rig.World, Member, 0, 5);
        rig.Icon(0xBB8 + 5);
        rig.Screen(SpellScreenState.PsionicPowers, group: 1);

        rig.World.SpellScreenView.BuildList();

        Assert.Equal((short)2, rig.World.SpellScreenState.Count);
        Assert.Equal(["load icon BB8", "load icon BBD", Frame(1, 2), Picture(1, "iconBBD")], rig.Draws.Calls);
    }

    [Fact]
    public void ThePowerGroupOfTheSlotDecidesWhichPowersAreListed()
    {
        var rig = new Rig(PowerTable());
        PartyScreenRulesTests.Know(rig.World, Member, 0, 3, 5);
        rig.Icon(0xBB8 + 3);
        rig.Screen(SpellScreenState.PsionicPowers, group: 2);

        rig.World.SpellScreenView.BuildList();

        Assert.Equal((short)1, rig.World.SpellScreenState.Count);
        Assert.Equal(3, rig.World.SpellScreenState.Entries[0]);
    }

    [Fact]
    public void APowerThatCannotBeStartedIsDimmedAfterItsIcon()
    {
        var rig = new Rig(PowerTable());
        // power 0 is known and prepared already (bit 1): the permission refuses it
        rig.World.CombatState.PowerFlags[Member * 0x22] = 0x0A;
        rig.Icon(0xBB8);
        rig.Screen(SpellScreenState.PsionicPowers, group: 1);

        rig.World.SpellScreenView.BuildList();

        Assert.Equal(["load icon BB8", Frame(0, 2), Picture(0, "iconBB8"), Frame(0, 6)], rig.Draws.Calls);
    }

    [Fact]
    public void APsionicPowerOfAMemberWhoHasActedInCombatIsDimmed()
    {
        var rig = new Rig(PowerTable());
        PartyScreenRulesTests.Know(rig.World, Member, 0);
        rig.Icon(0xBB8);
        rig.Screen(SpellScreenState.PsionicPowers, group: 1);
        rig.World.CombatState.Acted[Member] = 1;

        rig.World.SpellScreenView.BuildList();
        Assert.DoesNotContain(Frame(0, 6), rig.Draws.Calls);

        // in combat (the mode word 377E:0019 is not 0) the member has acted: the dimming frame is drawn
        rig.Draws.Calls.Clear();
        rig.World.Registers.Mode = 1;
        rig.World.SpellScreenView.BuildList();
        Assert.Equal(Frame(0, 6), rig.Draws.Calls[^1]);
    }

    [Fact]
    public void AScreenWithNoListDrawsNothingAndKeepsTheCountAtZero()
    {
        var rig = new Rig(PowerTable());
        PartyScreenRulesTests.Know(rig.World, Member, 0);
        rig.World.SpellScreenState.Count = 7;
        rig.Screen(SpellScreenState.NoList, group: 1);

        rig.World.SpellScreenView.BuildList();

        Assert.Equal((short)0, rig.World.SpellScreenState.Count);
        Assert.Equal((short)0, rig.World.SpellScreenState.Listed);
        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void AWizardListTakesTheSpellsTheMemberMayCastOfTheScreensLevel()
    {
        var rig = new Rig();
        var image = new byte[300_000];
        for (var spell = 0; spell < 4; spell++)
        {
            // spells 0 to 3: counter group 1, kinds byte 2
            image[PowerBlock + 0x19C + 7 * spell] = 1;
            image[PowerBlock + 0x19C + 7 * spell + 1] = 2;
        }
        rig.World.CombatAi.Tables = AiTables.FromExecutable(image);
        rig.World.SpellLists.LoadTables(image);
        foreach (var spell in new[] { 1, 3 })
        {
            rig.World.CombatAi.Book.PartyBytes[Member * 0x8A + spell] = 0x11;
        }
        rig.Icon(0x5208 + 1);
        rig.Icon(0x5208 + 3);
        rig.Screen(SpellScreenState.WizardSpells, wizardLevel: 1);
        rig.World.ItemUse.SetMemoryByte(QuickSpellPanel.SecondKindCounters + Member * 30 + 1, 2);

        rig.World.SpellScreenView.BuildList();

        var state = rig.World.SpellScreenState;
        Assert.Equal((short)2, state.Count);
        Assert.Equal([1, 3], state.Entries[..2]);
        Assert.Equal(["load icon 5209", Frame(0, 2), Picture(0, "icon5209"), "load icon 520B", Frame(1, 2), Picture(1, "icon520B")], rig.Draws.Calls);
    }

    [Fact]
    public void AWizardSpellWithNoCounterLeftIsDimmedAndSoIsOneOfAMemberOutOfPlay()
    {
        var rig = new Rig();
        var image = new byte[300_000];
        image[PowerBlock + 0x19C] = 1;
        image[PowerBlock + 0x19C + 1] = 2;
        rig.World.CombatAi.Tables = AiTables.FromExecutable(image);
        rig.World.SpellLists.LoadTables(image);
        rig.World.CombatAi.Book.PartyBytes[Member * 0x8A] = 0x11;
        rig.Icon(0x5208);
        rig.Screen(SpellScreenState.WizardSpells, wizardLevel: 1);

        rig.World.SpellScreenView.BuildList();
        // the counter of level 1 is 0
        Assert.Equal(Frame(0, 6), rig.Draws.Calls[^1]);

        rig.Draws.Calls.Clear();
        rig.World.ItemUse.SetMemoryByte(QuickSpellPanel.SecondKindCounters + Member * 30 + 1, 3);
        rig.World.SpellScreenView.BuildList();
        Assert.DoesNotContain(Frame(0, 6), rig.Draws.Calls);

        // the member is out of play (status not 1): the dimming comes from the out-of-play test
        rig.Draws.Calls.Clear();
        rig.World.CombatRecords.Combatant(Member)[CombatRecords.Status] = 2;
        rig.World.SpellScreenView.BuildList();
        Assert.Equal(Frame(0, 6), rig.Draws.Calls[^1]);
    }

    // ---- the group picture

    private static void SetGroup(Rig rig, int group, bool present = true)
    {
        var character = rig.World.CombatRecords.Character(Member);
        BinaryPrimitives.WriteInt16LittleEndian(character[16..], (short)(present ? -4 : 0));
        BinaryPrimitives.WriteInt16LittleEndian(character[18..], (short)group);
    }

    private static GuiControlRecord Control(Rig rig) => rig.World.ScreenWindow.Controls!.Find("APFM", 0x2BEF)!;

    [Theory]
    [InlineData(1, 0xBE4)]
    [InlineData(2, 0xBE5)]
    [InlineData(4, 0xBE6)]
    [InlineData(8, 0xBE7)]
    [InlineData(0x1F1, 0xBE4)]
    public void TheClassGroupPicksThePictureAndTheControlTakesItsCallback(int group, int icon)
    {
        var rig = new Rig();
        // the group's low four bits are the group id: 0x1F1 is group 1
        SetGroup(rig, group);
        rig.Icon(icon);

        rig.World.SpellScreenView.DrawGroupPicture();

        Assert.Equal((short)(group & 0xF), rig.World.SpellScreenState.GroupId);
        Assert.Equal((short)icon, rig.World.SpellScreenState.GroupIconId);
        Assert.Equal(0x894E2u, Control(rig).UserData);
        Assert.Equal((ushort)0x66, Control(rig).Status);
        // the frame set's frame 2, then the icon one pixel in, both at the control (200, 9) of the window and neither flushed
        Assert.Equal([$"load icon {icon:X}", $"draw frames {Left + 200} {Top + 9} 2 quiet", $"draw icon{icon:X} {Left + 201} {Top + 10} 0 quiet"], rig.Draws.Calls);
    }

    [Fact]
    public void AGroupWithoutAPictureKeepsTheLastOneAndTheLoadedPictureIsReadOnce()
    {
        var rig = new Rig();
        SetGroup(rig, 2);
        rig.Icon(0xBE5);
        rig.World.SpellScreenView.DrawGroupPicture();

        // group 3 has no entry in the table: the icon id stays, and the picture already loaded is drawn again without a new read
        SetGroup(rig, 3);
        rig.Draws.Calls.Clear();
        rig.World.SpellScreenView.DrawGroupPicture();

        Assert.Equal((short)0xBE5, rig.World.SpellScreenState.GroupIconId);
        Assert.Equal([$"draw frames {Left + 200} {Top + 9} 2 quiet", $"draw icon{0xBE5:X} {Left + 201} {Top + 10} 0 quiet"], rig.Draws.Calls);
    }

    [Fact]
    public void AMemberWithNoCharacterClearsTheControlAndDrawsNothing()
    {
        var rig = new Rig();
        SetGroup(rig, 4);
        rig.World.SpellScreenView.DrawGroupPicture();
        rig.Draws.Calls.Clear();

        SetGroup(rig, 4, present: false);
        rig.World.SpellScreenView.DrawGroupPicture();

        Assert.Equal((short)0, rig.World.SpellScreenState.GroupId);
        Assert.Equal(0u, Control(rig).UserData);
        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void ThePictureThatCannotBeReadIsDrawnAsNothing()
    {
        var rig = new Rig();
        SetGroup(rig, 8);

        rig.World.SpellScreenView.DrawGroupPicture();

        Assert.Equal([$"load icon {0xBE7:X}", $"draw frames {Left + 200} {Top + 9} 2 quiet", $"draw  {Left + 201} {Top + 10} 0 quiet"], rig.Draws.Calls);
        Assert.Equal(0x894E2u, Control(rig).UserData);
    }
}
