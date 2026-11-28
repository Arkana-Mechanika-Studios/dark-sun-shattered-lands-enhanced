using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The panel of the four party members and the two draw hooks built on it (sub_86440, sub_8F280), over <see cref="PartsWorld"/>, a window that logs what is drawn and portraits that log where
/// they go. The expectations are worked out from the code and the disassembly; the original has no captured case for them.
/// </summary>
public sealed class PartyPanelTests
{
    private const int DataSegment = ExecutableRig.DataSegment;

    private sealed class Pictures(List<string> log) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => new PartsBitmap($"picture {index}", 10, 10, log);
    }

    private static byte[] Executable()
    {
        var exe = PartsWorld.Executable();
        Array.Copy(SheetExecutable.Bytes(), DataSegment + 0xE00, exe, DataSegment + 0xE00, 0x600);
        Encoding.Latin1.GetBytes("NOBODY").CopyTo(exe, DataSegment + 0x230E);
        Encoding.Latin1.GetBytes("NOONE").CopyTo(exe, DataSegment + 0x312F);
        return exe;
    }

    private sealed class Rig
    {
        public Rig()
        {
            World = new PartsWorld();
            World.World.InterfaceData = PartsData.FromExecutable(Executable());
            World.World.EffectScreen.KindFlags = new EffectKindFlags(new byte[EffectKindFlags.Size]);
            var records = new List<GuiControlRecord>();
            foreach (var id in Enumerable.Range(0x2C24, 4).Concat(Enumerable.Range(0x2C2D, 4)).Concat(Enumerable.Range(0x2C31, 4)).Append(0x2BEF))
            {
                records.Add(new GuiControlRecord("BUTN", id, 0, 0, 5, 5));
            }
            Canvas = new PartsCanvas { Log = Log, Controls = new GuiControls(records) { StateChanged = (id, state) => Log.Add($"state {id:X} {state}") } };
            World.World.HudText.Window = Canvas;
            World.World.EffectScreen.Window = Canvas;
            World.World.ScreenWindow.Controls = Canvas.Controls;
            Panel = new PartyPanel(World.World, new PortraitBox(new PieceBitmaps(new Pictures(Log))));
            World.Name(0, "Rikus");
            World.Name(1, "Tithian");
            World.Name(2, "Lyra");
        }

        public PartsWorld World { get; }

        public List<string> Log { get; } = [];

        public PartsCanvas Canvas { get; }

        public PartyPanel Panel { get; }

        public void Picture(int id, int mode, int x, int y) => Log.Add($"backdrop {id:X} {mode} {x},{y}");

        public void NoCharacter(int member) => PartsWorld.Word(World.Characters, member * 71 + 16, 0);

        public void Select(int member) => World.World.Inventory.State.SelectedActor = (short)member;
    }

    [Fact]
    public void ThePlacesOfTheSlotsAreTwoColumnsAndTwoRows()
    {
        Assert.Equal([(54, 30), (105, 30), (54, 90), (105, 90)], Enumerable.Range(0, 4).Select(PartyPanel.Cell));
    }

    [Fact]
    public void EachMemberGetsItsPortraitHitPointsStatusAndPsionicPointsAtItsCell()
    {
        var rig = new Rig();
        rig.Select(1);
        PartsWorld.Word(rig.World.Combat, 1 * 58, 12);
        PartsWorld.Word(rig.World.Characters, 1 * 71 + 8, 30);
        PartsWorld.Word(rig.World.Combat, 1 * 58 + 2, 4);
        PartsWorld.Word(rig.World.Characters, 1 * 71 + 12, 9);

        rig.Panel.DrawMembers(rig.Canvas);

        // member 1: the cell (105, 30); the portrait stands in the box at (105, 40), the 10 by 10 picture 32 on its bottom and in its middle
        Assert.Contains("draw picture 32 116,61 frame 0", rig.Log);
        // the hit points are centred on x + 13 = 118 (40 wide) at y + 33 = 63 in the colour the slot before left (0x2F, the selected member's own), the psionic points the same way at
        // y + 40 = 70, in the colour 0x27
        Assert.Contains("format 98,63 %C%C%C%s [0,255,254,47,20,18,12/30]", rig.Log);
        Assert.Contains("format 106,70 %C%C%C%s [0,255,254,39,20,18,4/9]", rig.Log);
    }

    [Fact]
    public void TheColourIsLeftAloneForTheSelectedMemberAndTheOthersGetThirtyFour()
    {
        var rig = new Rig();
        rig.Select(1);

        rig.Panel.DrawMembers(rig.Canvas);

        // member 0 is drawn first in 0x34, then its psionic points in 0x27; member 1 (selected) keeps the 0x2F the slot before left; the hit points come before the psionic ones
        var hit = rig.Log.Where(entry => entry.StartsWith("format ", StringComparison.Ordinal) && entry.EndsWith("0/0]", StringComparison.Ordinal)).ToArray();
        Assert.Equal(8, hit.Length);
        Assert.Contains(",52,20,18,", hit[0]);
        Assert.Contains(",39,20,18,", hit[1]);
        Assert.Contains(",47,20,18,", hit[2]);
        Assert.Contains(",39,20,18,", hit[3]);
        Assert.Contains(",52,20,18,", hit[4]);
        Assert.Equal(0x2F, rig.Canvas.TextColor);
    }

    [Fact]
    public void AMarkedMemberGetsItsMarkControlPressed()
    {
        var rig = new Rig();
        rig.World.Combat[2 * 58 + CombatRecords.Flags] = 0x20;

        rig.Panel.DrawMembers(rig.Canvas);

        Assert.Contains("state 2C33 4", rig.Log);
        Assert.DoesNotContain("state 2C32 4", rig.Log);
    }

    [Fact]
    public void AnEmptySlotHidesItsControls()
    {
        var rig = new Rig();
        rig.NoCharacter(3);

        rig.Panel.DrawMembers(rig.Canvas);

        var at = rig.Log.IndexOf("state 2C27 1");
        Assert.True(at >= 0);
        Assert.Equal(["state 2C27 1", "state 2C27 0", "state 2C30 1", "state 2C34 1"], rig.Log.Skip(at).Take(4));
        Assert.DoesNotContain(rig.Log.Skip(at), entry => entry.StartsWith("draw picture", StringComparison.Ordinal));
    }

    [Fact]
    public void TheNameOfTheSelectedMemberGoesToTheBoxAndTheHeaderInCapitals()
    {
        var rig = new Rig();
        rig.Select(2);

        rig.Panel.DrawName(rig.Canvas, 0x230E);

        Assert.Equal(["textbox FA3 'Lyra'", "mode 4", "control 2C36 'LYRA'", "mode 4"], rig.Log);
    }

    [Fact]
    public void ASlotWithoutACharacterShowsTheTextOfTheOffsetGiven()
    {
        var rig = new Rig();
        rig.NoCharacter(3);
        rig.Select(3);

        rig.Panel.DrawName(rig.Canvas, 0x312F);

        Assert.Contains("textbox FA3 'NOONE'", rig.Log);
        Assert.Contains("control 2C36 'NOONE'", rig.Log);
    }

    [Fact]
    public void TheEffectScreenDrawsTheMembersThenItsBackdropThenTheListThenTheName()
    {
        var rig = new Rig();
        var draw = new EffectScreenDraw(rig.World.World, rig.Panel, rig.Picture);
        rig.Select(0);

        Assert.Equal(0, draw.Draw(rig.Canvas));

        var backdrop = rig.Log.IndexOf("backdrop 4E6B 1 320,11");
        Assert.True(backdrop > rig.Log.IndexOf("draw picture 32 65,61 frame 0"));
        Assert.True(rig.Log.IndexOf("textbox FA3 'Rikus'") > backdrop);
        Assert.Equal("control 2C36 'RIKUS'", rig.Log[rig.Log.IndexOf("textbox FA3 'Rikus'") + 2]);
    }

    [Fact]
    public void TheEffectScreenWithoutACharacterForTheSelectedMemberDrawsNoListAndTheInactiveText()
    {
        var rig = new Rig();
        rig.NoCharacter(0);
        rig.Select(0);
        rig.World.World.EffectScreen.Window = null;                              // the list's draw would fail without its window

        new EffectScreenDraw(rig.World.World, rig.Panel, rig.Picture).Draw(rig.Canvas);

        Assert.Contains("textbox FA3 'NOBODY'", rig.Log);
    }

    [Fact]
    public void TheSpellScreenDrawsItsOwnBackdropAndTheNameAndFlushesTheDisplay()
    {
        var rig = new Rig();
        rig.NoCharacter(2);
        rig.Select(2);

        Assert.Equal(0, new SpellScreenDraw(rig.World.World, rig.Panel, rig.Picture).Draw(rig.Canvas));

        Assert.Contains("backdrop 4E70 1 320,11", rig.Log);
        Assert.Contains("textbox FA3 'NOONE'", rig.Log);
        Assert.Equal("refresh", rig.Log[^1]);
        // without a character neither the list nor the group picture is built
        Assert.Equal(0, rig.World.World.SpellScreenState.Count);
    }

    [Fact]
    public void TheSpellScreenWithACharacterBuildsTheListAndTheGroupPictureBeforeTheName()
    {
        var rig = new Rig();
        rig.Select(1);
        PartsWorld.Word(rig.World.Characters, 1 * 71 + 18, 2);                  // the class group 2
        rig.World.World.SpellScreenState.Count = 5;

        new SpellScreenDraw(rig.World.World, rig.Panel, rig.Picture).Draw(rig.Canvas);

        // the list is rebuilt (the count starts again at 0: the member's kind is no list) and the group picture sets the group of the screen
        Assert.Equal(0, rig.World.World.SpellScreenState.Count);
        Assert.Equal(2, rig.World.World.SpellScreenState.GroupId);
        Assert.Contains("textbox FA3 'Tithian'", rig.Log);
    }
}
