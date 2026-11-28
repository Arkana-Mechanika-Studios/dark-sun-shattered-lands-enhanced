using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The spell picker's list (overlay 196, sub_8CDC9, matched C): the spells of a level the member does not hold, each with an icon button. The original has no
/// captured case for it.
/// </summary>
public sealed class SpellPickerTests
{
    private const int Member = 1;
    private const int Left = 100;
    private const int Top = 50;
    private const int PowerBlockAt = 282512;
    private const int Records = 0x19C;

    private sealed class Rig
    {
        public GameWorld World { get; } = PartyScreenRulesTests.PartyWorld();

        public RecordingPartyPresentation Draws { get; } = new();

        public PartsCanvas Window { get; } = new() { Left = Left, Top = Top };

        public List<string> Log { get; } = [];

        // spells 0..24 are of level 1, spells 25..29 of level 2; every spell is of kind 1; the picker's level is 2
        public Rig(int buttons = SpellPicker.Buttons)
        {
            var image = new byte[300_000];
            for (var spell = 0; spell < 30; spell++)
            {
                var at = PowerBlockAt + Records + 7 * spell;
                image[at] = (byte)(spell < 25 ? 1 : 2);
                image[at + 1] = 1;
                BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(at + 5), (ushort)(0x100 + spell));
            }
            World.CombatAi.Tables = AiTables.FromExecutable(image);
            World.SpellLists.LoadTables(image);
            World.PartyPresentation = Draws;
            World.Inventory.State.SelectedActor = Member;
            World.HudText.LevelOrPicks = 2;
            World.ScreenWindow.Frames = new NamedBitmap("frames", 20, 20, Log);
            // the picker's list buttons, 20 by 20 pixels in a row of 30
            Window.Controls = new GuiControls(Enumerable.Range(0, buttons)
                .Select(i => new GuiControlRecord("APFM", SpellPicker.FirstControl + i, 10 + 30 * i, 5, 20, 20, UserData: 1)));
            World.PowerPicker.Window = Window;
        }

        public void Hold(params int[] spells)
        {
            foreach (var spell in spells)
            {
                World.CombatAi.Book.PartyBytes[Member * 0x8A + spell] = 0x11;
            }
        }

        public GuiControlRecord Button(int index) => Window.Controls.Find("APFM", SpellPicker.FirstControl + index)!;

        public NamedBitmap Icon(int spell)
        {
            var icon = new NamedBitmap($"spell{spell}", 16, 16, Log);
            Draws.Icons[SpellPicker.FirstSpellIcon + spell] = icon;
            return icon;
        }
    }

    private static string Frame(int index) => $"draw frames {Left + 10 + 30 * index} {Top + 5} 0 shown";

    private static string Icon(int index, int spell) => $"draw spell{spell} {Left + 11 + 30 * index} {Top + 6} 0 quiet";

    private static string Load(int spell) => $"load icon {SpellPicker.FirstSpellIcon + spell:X}";

    [Fact]
    public void TheListHoldsTheSpellsOfTheLevelTheMemberDoesNotHold()
    {
        var rig = new Rig();
        rig.Hold(26);
        rig.Icon(25);
        rig.Icon(27);

        Assert.Equal(0, rig.World.SpellPicker.BuildList());

        Assert.Equal([25, 27, 28, 29], rig.World.SpellPicker.Spells[..4]);
        Assert.Equal([Load(25), Icon(0, 25), Frame(0), Load(27), Icon(1, 27), Frame(1), Load(28), Frame(1), Load(29), Frame(1)], rig.Draws.Calls);
    }

    [Fact]
    public void EveryListedButtonTakesTheCallbackAndTheRestLoseIt()
    {
        var rig = new Rig();
        rig.Hold(26);

        rig.World.SpellPicker.BuildList();

        Assert.Equal([SpellPicker.ButtonCallback, SpellPicker.ButtonCallback, SpellPicker.ButtonCallback, SpellPicker.ButtonCallback],
            Enumerable.Range(0, 4).Select(i => rig.Button(i).UserData));
        Assert.Equal((ushort)0x66, rig.Button(0).Status);
        Assert.All(Enumerable.Range(4, SpellPicker.Buttons - 4), i => Assert.Equal(0u, rig.Button(i).UserData));
    }

    [Fact]
    public void AnEmptyListClearsEveryButtonAndDrawsNothing()
    {
        var rig = new Rig();
        rig.World.HudText.LevelOrPicks = 3;

        rig.World.SpellPicker.BuildList();

        Assert.All(Enumerable.Range(0, SpellPicker.Buttons), i => Assert.Equal(0u, rig.Button(i).UserData));
        Assert.Empty(rig.Draws.Calls);
    }

    [Fact]
    public void AnIconThatCannotBeReadLeavesTheFrameAtTheLastRectangle()
    {
        var rig = new Rig();
        rig.Hold(26);
        rig.Icon(25);

        rig.World.SpellPicker.BuildList();

        // spells 27 to 29 have no icon: their frames are drawn where the last icon's rectangle was
        Assert.Equal([Load(25), Icon(0, 25), Frame(0), Load(27), Frame(0), Load(28), Frame(0), Load(29), Frame(0)], rig.Draws.Calls);
    }

    [Fact]
    public void TheFirstButtonWithoutAnIconIsDrawnAtTheZeroRectangle()
    {
        var rig = new Rig();
        rig.Hold(26, 27, 28, 29);

        rig.World.SpellPicker.BuildList();

        Assert.Equal([Load(25), $"draw frames {Left} {Top} 0 shown"], rig.Draws.Calls);
    }

    [Fact]
    public void WithoutTheFrameSetOnlyTheIconsAreDrawn()
    {
        var rig = new Rig();
        rig.World.ScreenWindow.Frames = null;
        rig.Hold(25, 26, 27, 28);
        rig.Icon(29);

        rig.World.SpellPicker.BuildList();

        Assert.Equal([Load(29), Icon(0, 29)], rig.Draws.Calls);
    }

    [Fact]
    public void ALevelOf255ListsTheSpellsOfEveryLevel()
    {
        var rig = new Rig();
        rig.World.HudText.LevelOrPicks = unchecked((sbyte)0xFF);
        rig.Hold(0, 1, 2, 3, 4);

        rig.World.SpellPicker.BuildList();

        // 30 spells, 5 held: 25 are listed; the window has 21 buttons, and the controls it lacks are ignored
        Assert.Equal(5, rig.World.SpellPicker.Spells[0]);
        Assert.Equal(29, rig.World.SpellPicker.Spells[24]);
        Assert.All(Enumerable.Range(0, SpellPicker.Buttons), i => Assert.Equal(SpellPicker.ButtonCallback, rig.Button(i).UserData));
    }

    [Fact]
    public void WithoutThePickersWindowTheListCannotBeBuilt()
    {
        var rig = new Rig();
        rig.World.PowerPicker.Window = null;

        Assert.Throws<InvalidOperationException>(() => rig.World.SpellPicker.BuildList());
    }
}
