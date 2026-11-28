using System.Text;
using DarkSun.Core.Characters;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The draw hook of the character statistics screen (sub_910B0, symbolic assembly) over <see cref="PartsWorld"/>, the sheet's own pieces and a window that logs what is drawn. The
/// expectations are worked out from the assembly; the original has no captured case for it.
/// </summary>
public sealed class StatisticsDrawTests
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
        void Text(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
        Text(0x335A, "%C%C%C%d");
        Text(0x3363, "%C%C%CHP:");
        Text(0x336D, "%C%C%CPSI:");
        Text(0x3378, "NOBODY");
        return exe;
    }

    private sealed class Rig
    {
        public Rig()
        {
            World = new PartsWorld();
            World.World.InterfaceData = PartsData.FromExecutable(Executable());
            var records = new List<GuiControlRecord>();
            foreach (var id in Enumerable.Range(0x2C24, 4).Concat(Enumerable.Range(0x2C2D, 4)).Concat(Enumerable.Range(0x2C31, 4)))
            {
                records.Add(new GuiControlRecord("BUTN", id, 0, 0, 5, 5));
            }
            Canvas = new PartsCanvas { Log = Log, Controls = new GuiControls(records) { StateChanged = (id, state) => Log.Add($"state {id:X} {state}") } };
            World.World.HudText.Window = Canvas;
            var pieces = new PieceBitmaps(new Pictures(Log));
            var lines = new StatisticsLines(World.World, pieces) { Window = Canvas };
            var experience = new ExperienceLine(CreationTables.FromExecutable(new byte[0x38F0 * 16 + 0x5400 + 0x1000]));
            Draw = new StatisticsDraw(World.World, new StatisticsDrawParts(new PartyPanel(World.World, new PortraitBox(pieces)), lines, new SheetClasses(World.World.InterfaceData),
                new DamageLine(World.World), experience, (source, slot) => Log.Add($"scratch {source} {slot}"), () => Scratch, () => 1, (id, mode, x, y) => Log.Add($"backdrop {id:X} {mode} {x},{y}")));
            World.Name(0, "Rikus");
            World.Name(1, "Tithian");
            Scratch[0] = 100;
        }

        public PartsWorld World { get; }

        public List<string> Log { get; } = [];

        public PartsCanvas Canvas { get; }

        public StatisticsDraw Draw { get; }

        public byte[] Scratch { get; } = new byte[71];

        public IEnumerable<string> Sheet() => Log.SkipWhile(entry => entry != "state 2C24 4");
    }

    [Fact]
    public void ThePanelIsDrawnFirstThenTheSelectedPortraitAndTheModeButtonArePressed()
    {
        var rig = new Rig();
        rig.World.World.Inventory.State.SelectedActor = 1;

        Assert.Equal(0, rig.Draw.Draw(rig.Canvas));

        // the last thing of the panel's loop is a text of the fourth member; the two states follow it directly
        var at = rig.Log.IndexOf("state 2C25 4");
        Assert.True(at > 0);
        Assert.Equal("state 2C2E 4", rig.Log[at + 1]);
        Assert.Contains("draw picture 32 65,61 frame 0", rig.Log.Take(at));
        Assert.Contains("draw picture 32 116,121 frame 0", rig.Log.Take(at));
    }

    [Fact]
    public void TheAbilityLabelsAndTheScoresAreDrawnInRowsFromTheSheetsColumns()
    {
        var rig = new Rig();
        for (var i = 0; i < 6; i++)
        {
            rig.World.Combat[0 * 58 + 34 + i] = (byte)(10 + i);
        }
        rig.World.Combat[0 * 58 + 36] = 0xFE;                                        // a signed byte: -2

        rig.Draw.Draw(rig.Canvas);

        // the panel leaves the colour 0x2F
        var sheet = rig.Sheet().ToArray();
        Assert.Equal("format 149,40 %C%C%C%s [0,255,254,47,20,18,STR:]", sheet[2]);
        Assert.Equal("format 149,75 %C%C%C%s [0,255,254,47,20,18,CHR:]", sheet[7]);
        Assert.Equal("format 173,40 %C%C%C%d [0,255,254,47,20,18,10]", sheet[8]);
        Assert.Equal("format 173,54 %C%C%C%d [0,255,254,47,20,18,-2]", sheet[10]);
        Assert.Equal("format 173,75 %C%C%C%d [0,255,254,47,20,18,15]", sheet[13]);
    }

    [Fact]
    public void TheScratchRecordsAreLoadedFromTheSelectedMemberBeforeTheExperienceLineReadsThem()
    {
        var rig = new Rig();
        rig.World.World.Inventory.State.SelectedActor = 1;
        rig.World.Name(1, "Tithian");

        rig.Draw.Draw(rig.Canvas);

        var load = rig.Log.IndexOf("scratch 1 1");
        Assert.True(load >= 0);
        // the experience line: the label and the scratch record's experience (100) at (0x95, 0x78), with no next level
        Assert.Equal("text 149,120 47/18 'EXP:100 '", rig.Log[load + 1]);
    }

    [Fact]
    public void TheHitAndPsionicPointsAreLabelledAndCentredOnTheSameColumn()
    {
        var rig = new Rig();
        PartsWorld.Word(rig.World.Combat, 0, 12);
        PartsWorld.Word(rig.World.Characters, 8, 30);

        rig.Draw.Draw(rig.Canvas);

        var sheet = rig.Sheet().ToArray();
        var hp = Array.IndexOf(sheet, "format 149,127 %C%C%CHP: [0,255,254,47,20,18]");
        Assert.True(hp > 0);
        // the points are centred on 0xBD = 189: "12/30" is 40 pixels wide
        Assert.Equal("format 169,127 %C%C%C%s [0,255,254,47,20,18,12/30]", sheet[hp + 1]);
        Assert.Equal("format 149,134 %C%C%CPSI: [0,255,254,47,20,18]", sheet[hp + 2]);
        Assert.StartsWith("format 177,134 ", sheet[hp + 3], StringComparison.Ordinal);
    }

    [Fact]
    public void TheArmourClassFollowsAtTheSheetsColumnAndTheDamageLineAtItsOwn()
    {
        var rig = new Rig();

        rig.Draw.Draw(rig.Canvas);

        var sheet = rig.Sheet().ToArray();
        var armour = Array.FindIndex(sheet, entry => entry.StartsWith("format 149,141 ", StringComparison.Ordinal));
        Assert.True(armour > 0);
        Assert.StartsWith("format 199,141 ", sheet[armour + 1], StringComparison.Ordinal);
    }

    [Fact]
    public void TheNameFollowsTheSheetAndTheBackdropAndTheFlushEndTheDraw()
    {
        var rig = new Rig();

        rig.Draw.Draw(rig.Canvas);

        Assert.Equal(["textbox FA3 'Rikus'", "mode 4", "control 2C36 'RIKUS'", "mode 4", "backdrop 4E6F 1 320,11", "refresh"], rig.Log.TakeLast(6));
    }

    [Fact]
    public void AMemberWithoutACharacterGetsNoSheetAndTheInactiveTextAndTheHoverTablesAreCleared()
    {
        var rig = new Rig();
        PartsWorld.Word(rig.World.Characters, 0, 0);
        PartsWorld.Word(rig.World.Characters, 16, 0);
        rig.World.World.Screens.StatisticsItems[1] = 7;
        rig.World.World.StatisticsHover.Texts[1] = 3;

        rig.Draw.Draw(rig.Canvas);

        Assert.DoesNotContain(rig.Log, entry => entry.StartsWith("scratch", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Log, entry => entry.Contains("STR:", StringComparison.Ordinal));
        Assert.Contains("textbox FA3 'NOBODY'", rig.Log);
        Assert.Contains("control 2C36 'NOBODY'", rig.Log);
        Assert.Equal(-1, rig.World.World.Screens.StatisticsItems[1]);
        Assert.Equal(-1, rig.World.World.StatisticsHover.Texts[1]);
    }
}
