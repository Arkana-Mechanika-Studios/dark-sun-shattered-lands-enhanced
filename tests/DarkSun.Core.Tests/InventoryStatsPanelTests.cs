using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The stats panel of the character inventory screen (sub_786F3, matched C) over <see cref="PartsWorld"/>, a window that logs what is drawn and a picture
/// table that logs where its pictures go. The expectations are worked out from the C; the original has no captured case for it.
/// </summary>
public sealed class InventoryStatsPanelTests
{
    private const int DataSegment = 297312;

    private sealed class Pictures(List<string> log) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => new PartsBitmap($"picture {index}", 10, 10, log);
    }

    // the world's texts with the data segment's 0xE00..0x13FF of the sheet's (the formats, the ability labels) and the panel's own two formats
    private static byte[] Executable()
    {
        var exe = PartsWorld.Executable();
        Array.Copy(SheetExecutable.Bytes(), DataSegment + 0xE00, exe, DataSegment + 0xE00, 0x600);
        Encoding.Latin1.GetBytes("%C%C%C%d").CopyTo(exe, DataSegment + 0x1A43);
        Encoding.Latin1.GetBytes("%C%C%CPSI:").CopyTo(exe, DataSegment + 0x1A4C);
        return exe;
    }

    private sealed class Rig
    {
        public PartsWorld World { get; } = new();
        public PartsCanvas Canvas { get; } = new();
        public List<string> Pictures { get; } = [];
        public List<string> States { get; } = [];
        public InventoryStatsPanel Panel { get; }

        public Rig(int member = 0)
        {
            World.World.InterfaceData = PartsData.FromExecutable(Executable());
            World.World.Inventory.State.SelectedActor = (short)member;
            Canvas.Controls = new GuiControls([new GuiControlRecord("BUTN", 0x33F7, 0, 0, 5, 5), new GuiControlRecord("BUTN", 0x33F8, 0, 0, 5, 5)])
            {
                StateChanged = (id, state) => States.Add($"{id:X} {state}"),
            };
            Panel = new InventoryStatsPanel(World.World, new PieceBitmaps(new Pictures(Pictures)));
        }
    }

    [Fact]
    public void ThePanelHidesTwoControlsAndDrawsItsPictureFirst()
    {
        var rig = new Rig();
        rig.Panel.Draw(rig.Canvas);

        Assert.Equal(["33F7 1", "33F8 1"], rig.States);
        Assert.Equal(["draw picture 2 233,4 frame 0"], rig.Pictures);
    }

    [Fact]
    public void AMemberWithNoCharacterGetsNothingMoreAndTheTextColourIsLeftAlone()
    {
        var rig = new Rig();
        PartsWorld.Word(rig.World.Characters, 16, 0);
        rig.Panel.Draw(rig.Canvas);

        Assert.Equal(["33F7 1", "33F8 1"], rig.States);
        Assert.Equal(["draw picture 2 233,4 frame 0"], rig.Pictures);
        Assert.Empty(rig.Canvas.Log);
        Assert.Equal(0x11, rig.Canvas.TextColor);
    }

    [Fact]
    public void TheTextColourBecomesTheOneOfThePanel()
    {
        var rig = new Rig();
        rig.Panel.Draw(rig.Canvas);

        Assert.Equal(InventoryStatsPanel.PanelTextColor, rig.Canvas.TextColor);
    }

    [Fact]
    public void TheLabelsThenTheSixScoresAreDrawnAtTheirRows()
    {
        var rig = new Rig(2);
        for (var i = 0; i < 6; i++)
        {
            rig.World.Combat[2 * 58 + 34 + i] = (byte)(10 + i);
        }
        rig.World.Combat[2 * 58 + 36] = 0xFE;                                        // a signed byte: -2
        rig.Panel.Draw(rig.Canvas);

        string[] labels = ["STR:", "DEX:", "CON:", "INT:", "WIS:", "CHR:"];
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal($"format 236,{53 + 7 * i} %C%C%C%s [0,255,254,47,20,18,{labels[i]}]", rig.Canvas.Log[i]);
        }
        string[] scores = ["10", "11", "-2", "13", "14", "15"];
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal($"format 260,{53 + 7 * i} %C%C%C%d [0,255,254,47,20,18,{scores[i]}]", rig.Canvas.Log[6 + i]);
        }
    }

    [Fact]
    public void ThePsionicLabelThePointsAndTheArmourClassFollowTheScores()
    {
        var rig = new Rig(2);
        PartsWorld.Word(rig.World.Combat, 2 * 58 + 2, 5);                           // current psionic points
        PartsWorld.Word(rig.World.Characters, 2 * 71 + 12, 9);                      // maximum psionic points
        rig.World.Characters[2 * 71 + 39] = 7;                                       // base armour class
        rig.Panel.Draw(rig.Canvas);

        Assert.Equal("format 236,99 %C%C%CPSI: [0,255,254,47,20,18]", rig.Canvas.Log[12]);
        // "5/9" is 24 pixels wide: centred on 0x119 it starts at 281 - 12
        Assert.Equal("format 269,99 %C%C%C%s [0,255,254,47,20,18,5/9]", rig.Canvas.Log[13]);
        Assert.Equal(7, rig.World.World.Rules.ArmorClass(2, 2, false));
        Assert.Equal("format 236,113 %C%C%C%s [0,255,254,47,20,18,AC:  7]", rig.Canvas.Log[14]);
    }

    [Fact]
    public void TheAttackLinesComeLastAtTheirPlace()
    {
        var rig = new Rig();
        PartsWorld.Word(rig.World.Combat, 10, 9999);                                 // nothing in the hand
        rig.World.Characters[43] = 1;
        rig.World.Characters[46] = 1;
        rig.World.Characters[49] = 4;
        rig.Panel.Draw(rig.Canvas);

        Assert.Equal(16, rig.Canvas.Log.Count);
        Assert.StartsWith("text 236,120 47/18 '<1D4", rig.Canvas.Log[15]);
    }
}
