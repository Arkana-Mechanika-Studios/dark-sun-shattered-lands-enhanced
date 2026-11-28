using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The effect screen's list and its buttons' callback (overlay 187, sub_86C1A and sub_86AB7), from the original's symbolic assembly. The original has no captured
/// case for them.
/// </summary>
public sealed class EffectScreenLinesTests
{
    private const short Member = 1;
    private const int Left = 100;
    private const int Top = 50;
    private const int DataSegment = 297312;
    private const int PowerBlock = 282512;

    // the effect kinds of the test: 1 and 2 are of the clear class (bit 3 and 4 of byte 0 mark the kinds 3 and 4), kind 3 has no icon
    private static readonly EffectKindEntry[] Kinds = [new("Blessed", 0x100), new("Hasted", 0x101), new("Slowed", 0), new("Poisoned", 0x103)];

    private sealed class Rig
    {
        public GameWorld World { get; }

        public RecordingPartyPresentation Draws { get; } = new();

        public PartsCanvas Window { get; } = new() { Left = Left, Top = Top };

        public List<string> Log { get; } = [];

        public ChampionRig.RigServices Services { get; } = new();

        public Rig(params (short Owner, short Source, short Parameter, byte Kind, byte Serial)[] records)
        {
            var bytes = new byte[EffectTable.BlockSize];
            for (var i = 0; i < records.Length; i++)
            {
                var at = i * EffectTable.RecordSize;
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at), records[i].Owner);
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at + 2), records[i].Source);
                BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(at + 4), records[i].Parameter);
                bytes[at + 6] = records[i].Kind;
                bytes[at + 7] = records[i].Serial;
            }
            World = PartyScreenRulesTests.PartyWorld(effects: new ActorEffects(new EffectTable(bytes, records.Length), Services));
            World.PartyPresentation = Draws;
            World.Inventory.State.SelectedActor = Member;
            World.ScreenWindow.Frames = new NamedBitmap("frames", 20, 20, Log);
            // 35 list buttons, 20 by 20 pixels in a row of 30, and the description line's control
            Window.Controls = new GuiControls(Enumerable.Range(0, 0x23)
                .Select(i => new GuiControlRecord("APFM", EffectScreen.FirstControl + i, 10 + 30 * i, 5, 20, 20))
                .Append(new GuiControlRecord("APFM", HudText.DescriptionControl, 20, 30, 150, 8)));
            var exe = new byte[DataSegment + 0x3600];
            Encoding.Latin1.GetBytes("%C%C%C%s").CopyTo(exe, DataSegment + 0x1CEA);
            // power 0x18's name: "Mind Blast"
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(PowerBlock + 6 + 8 * 0x18), 0x3000);
            Encoding.Latin1.GetBytes("Mind Blast").CopyTo(exe, DataSegment + 0x3000);
            World.InterfaceData = PartsData.FromExecutable(exe);
            World.Spells.LoadTables(exe);
            var screen = World.EffectScreen;
            screen.Window = Window;
            screen.KindFlags = new EffectKindFlags([0x18, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
            screen.Kinds = Kinds;
        }

        public EffectScreen Screen => World.EffectScreen;

        public NamedBitmap Icon(int id)
        {
            var icon = new NamedBitmap($"icon{id:X}", 16, 16, Log);
            Draws.Icons[id] = icon;
            return icon;
        }
    }

    private static string Frame(int button) => $"draw frames {Left + 10 + 30 * button} {Top + 5} 2 shown";

    private static string Picture(int button, int id) => $"draw icon{id:X} {Left + 11 + 30 * button} {Top + 6} 0 shown";

    // ---- the list

    [Fact]
    public void TheListHoldsTheClearKindsFirstThenTheSetOnesAndDropsAKindWithoutAnIcon()
    {
        // the member's effects in the order of the list: kinds 1, 3, 4, 2
        var rig = new Rig((Member, 0, 0, 1, 1), (Member, 0, 0, 3, 2), (Member, 0, 0, 4, 3), (Member, 0, 0, 2, 4));
        rig.Icon(0x100);
        rig.Icon(0x101);
        rig.Icon(0x103);

        rig.Screen.Draw();

        // kinds 1 and 2 (clear bit) are the locked entries, then 3 and 4 (set bit); kind 3 has icon 0 and is cut out
        Assert.Equal((short)2, rig.Screen.LockedCount);
        Assert.Equal((short)3, rig.Screen.EffectCount);
        Assert.Equal([1, 2, 4], Enumerable.Range(0, 3).Select(i => (int)rig.Screen.Kind(i)));
        Assert.Equal(["load icon 100", "load icon 101", "load icon 103"], rig.Draws.Calls.Where(c => c.StartsWith("load", StringComparison.Ordinal)));
        Assert.Equal([Frame(0), Picture(0, 0x100), Frame(1), Picture(1, 0x101), Frame(2), Picture(2, 0x103)], rig.Draws.Calls.Where(c => !c.StartsWith("load", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheMembersPreparedPowersFollowTheEffectsEachOnItsOwnButton()
    {
        var rig = new Rig((Member, 0, 0, 1, 1));
        rig.Icon(0x100);
        rig.Icon(0xBB8 + 0x18);
        rig.Icon(0xBB8 + 0x1B);
        // powers 0x18 and 0x1B are prepared (bit 1); 0x19 is prepared too but is never listed; 0x1C is only known
        foreach (var power in new[] { 0x18, 0x19, 0x1B })
        {
            rig.World.CombatState.PowerFlags[Member * 0x22 + power] = 0x0A;
        }
        rig.World.CombatState.PowerFlags[Member * 0x22 + 0x1C] = 0x08;

        rig.Screen.Draw();

        Assert.Equal((short)1, rig.Screen.EffectCount);
        Assert.Equal((short)2, rig.Screen.PreparedCount);
        Assert.Equal([Frame(0), Picture(0, 0x100), Frame(1), Picture(1, 0xBB8 + 0x18), Frame(2), Picture(2, 0xBB8 + 0x1B)], rig.Draws.Calls.Where(c => !c.StartsWith("load", StringComparison.Ordinal)));
    }

    [Fact]
    public void APreparedPowerWithoutAnIconIsCountedButTakesNoButton()
    {
        var rig = new Rig();
        rig.World.CombatState.PowerFlags[Member * 0x22 + 0x18] = 0x0A;
        rig.World.CombatState.PowerFlags[Member * 0x22 + 0x1B] = 0x0A;
        rig.Icon(0xBB8 + 0x1B);

        rig.Screen.Draw();

        Assert.Equal((short)2, rig.Screen.PreparedCount);
        Assert.Equal([Frame(0), Picture(0, 0xBB8 + 0x1B)], rig.Draws.Calls.Where(c => !c.StartsWith("load", StringComparison.Ordinal)));
    }

    [Fact]
    public void AnEffectWhoseIconCannotBeReadKeepsItsEntryAndItsButton()
    {
        var rig = new Rig((Member, 0, 0, 1, 1), (Member, 0, 0, 2, 2));
        rig.Icon(0x101);

        rig.Screen.Draw();

        Assert.Equal((short)2, rig.Screen.EffectCount);
        Assert.Equal([Frame(1), Picture(1, 0x101)], rig.Draws.Calls.Where(c => !c.StartsWith("load", StringComparison.Ordinal)));
    }

    [Fact]
    public void AnotherMembersEffectsAreNotListed()
    {
        var rig = new Rig((0, 0, 0, 1, 1), (Member, 0, 0, 2, 2), (2, 0, 0, 4, 3));

        rig.Screen.Draw();

        Assert.Equal((short)1, rig.Screen.EffectCount);
        Assert.Equal(2, rig.Screen.Kind(0));
    }

    [Fact]
    public void AKindTheTableDoesNotHaveIsCutOutLikeOneWithoutAnIcon()
    {
        var rig = new Rig((Member, 0, 0, 1, 1));
        rig.Screen.Kinds = [];

        rig.Screen.Draw();

        Assert.Equal((short)0, rig.Screen.EffectCount);
        Assert.Empty(rig.Draws.Calls);
    }

    // ---- the buttons' callback

    // a member with the effects 1 and 2 (locked) and 4 (not), and the prepared power 0x18
    private static Rig Listed()
    {
        var rig = new Rig((Member, 0, 0, 1, 1), (Member, 0, 0, 2, 2), (Member, 0, 0, 4, 3));
        rig.World.CombatState.PowerFlags[Member * 0x22 + 0x18] = 0x0A;
        rig.Icon(0x100);
        rig.Icon(0x101);
        rig.Icon(0x103);
        rig.Icon(0xBB8 + 0x18);
        rig.Screen.Draw();
        rig.Draws.Calls.Clear();
        rig.Window.Log.Clear();
        return rig;
    }

    private static short[] Message(int button, int action) => [2, (short)(EffectScreen.FirstControl + button), (short)action, 0];

    [Fact]
    public void ThePointerEnteringAnEffectFramesItAndWritesItsNameOnTheHelpLine()
    {
        var rig = Listed();

        Assert.Equal(0, rig.Screen.ButtonCallback(Message(1, EffectScreen.ActionEnter)));

        Assert.Equal([$"draw frames {Left + 40} {Top + 5} 8 shown"], rig.Draws.Calls);
        Assert.Contains(rig.Window.Log, line => line.Contains("HASTED", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePointerEnteringAPreparedPowerWritesThePowersName()
    {
        var rig = Listed();

        rig.Screen.ButtonCallback(Message(3, EffectScreen.ActionEnter));

        Assert.Contains(rig.Window.Log, line => line.Contains("MIND BLAST", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePointerLeavingFramesTheButtonAgainAndClearsTheHelpLine()
    {
        var rig = Listed();
        rig.World.HudText.DescriptionSum = 7;

        rig.Screen.ButtonCallback(Message(0, EffectScreen.ActionLeave));

        Assert.Equal([$"draw frames {Left + 10} {Top + 5} 5 shown"], rig.Draws.Calls);
        // the line was last written with a text of another sum: the bar is cleared and nothing is written
        Assert.Contains(rig.Window.Log, line => line.StartsWith("fill", StringComparison.Ordinal));
        Assert.Equal((short)0, rig.World.HudText.DescriptionSum);
    }

    [Fact]
    public void PressingALockedEffectOnlyFramesItAndRedraws()
    {
        var rig = Listed();

        rig.Screen.ButtonCallback(Message(1, EffectScreen.ActionPress));

        Assert.Equal([$"draw frames {Left + 40} {Top + 5} 5 shown"], rig.Draws.Calls);
        Assert.Equal(3, rig.World.Effects!.Table.Count);
        Assert.Equal("redraw", rig.Window.Log[^1]);
    }

    [Fact]
    public void PressingAnEffectBeyondTheLockedOnesEndsIt()
    {
        var rig = Listed();

        rig.Screen.ButtonCallback(Message(2, EffectScreen.ActionPress));

        Assert.Equal(2, rig.World.Effects!.Table.Count);
        Assert.DoesNotContain(Enumerable.Range(0, 2), i => rig.World.Effects.Table.Kind(i) == 4);
        Assert.Equal("redraw", rig.Window.Log[^1]);
    }

    [Fact]
    public void PressingAPreparedPowerClearsItsPreparedBit()
    {
        var rig = Listed();

        rig.Screen.ButtonCallback(Message(3, EffectScreen.ActionPress));

        Assert.Equal(0x08, rig.World.CombatState.PowerFlags[Member * 0x22 + 0x18]);
        Assert.Equal(3, rig.World.Effects!.Table.Count);
    }

    [Fact]
    public void AButtonPastTheListOrAnUnknownActionDoesNothing()
    {
        var rig = Listed();

        Assert.Equal(0, rig.Screen.ButtonCallback(Message(4, EffectScreen.ActionPress)));
        Assert.Equal(0, rig.Screen.ButtonCallback(Message(0, 0x80)));
        Assert.Equal(0, rig.Screen.ButtonCallback(Message(0, 1)));

        Assert.Empty(rig.Draws.Calls);
        Assert.Empty(rig.Window.Log);
    }

    [Fact]
    public void AnEmptyListAnswersNothingAtAll()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Screen.ButtonCallback(Message(0, EffectScreen.ActionEnter)));

        Assert.Empty(rig.Draws.Calls);
    }
}
