using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.PartyScreens;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Tests;

/// <summary>
/// The quick-spell panel's redraw (overlay 154, sub_6088F), from the original's symbolic assembly: the frames and icons it asks the presentation for, and the
/// rule that dims a power that cannot be used now. The original has no captured case for it.
/// </summary>
public sealed class QuickSpellPanelTests
{
    private const int WindowLeft = 100;
    private const int WindowTop = 50;
    private const int Member = 1;

    // the executable's 3FB9 block: the power record of spell n has its counter group at +0x19C + 7 * n; the cost of psionic power n is the byte at +1 + 8 * n
    private const int PowerBlock = 282512;

    private sealed class Rig
    {
        public GameWorld World { get; } = PartyScreenRulesTests.PartyWorld();

        public RecordingPartyPresentation Draws { get; } = new();

        public QuickSpellPanel Panel => World.QuickSpells;

        public byte[] Exe { get; } = new byte[300_000];

        public Rig(bool controls = true, bool frames = true)
        {
            World.PartyPresentation = Draws;
            Panel.Member = Member;
            Panel.WindowLeft = WindowLeft;
            Panel.WindowTop = WindowTop;
            Panel.FramesLoaded = frames;
            if (controls)
            {
                // six slots in two rows of three, 20 by 20 pixels
                Panel.Controls = new GuiControls(Enumerable.Range(0, 6)
                    .Select(slot => new GuiControlRecord("APFM", QuickSpellPanel.FirstControl + slot, 10 + 30 * (slot % 3), 5 + 30 * (slot / 3), 20, 20)));
            }
            // the member is a character in play
            BinaryPrimitives.WriteInt16LittleEndian(World.CombatRecords.Character(Member)[16..], -4);
            World.CombatRecords.Combatant(Member)[CombatRecords.Status] = 1;
        }

        // the entry in a slot of the member's history (a spell or psionic index + 1)
        public void Put(int slot, int entry)
        {
            var at = SpellMemory.CounterAt + Member * 30 + 2 * slot;
            World.ItemUse.SetMemoryByte(at, (byte)entry);
            World.ItemUse.SetMemoryByte(at + 1, (byte)(entry >> 8));
        }

        // spell n counts in the counter group g
        public void Group(int spell, int group)
        {
            Exe[PowerBlock + 0x19C + 7 * spell] = (byte)group;
            World.CombatAi.Tables = AiTables.FromExecutable(Exe);
        }

        public void Counter(int kind, int group, int value) =>
            World.ItemUse.SetMemoryByte((kind == 1 ? 0x4B08 : 0x4B11) + Member * 30 + group, (byte)value);
    }

    private static string Frame(int slot, int frame) => $"frame {WindowLeft + 10 + 30 * (slot % 3)} {WindowTop + 5 + 30 * (slot / 3)} {frame}";

    private static string Icon(int slot, int icon) => $"icon {icon:X} {WindowLeft + 11 + 30 * (slot % 3)} {WindowTop + 6 + 30 * (slot / 3)}";

    [Fact]
    public void EmptySlotsDrawOnlyTheirFrame()
    {
        var rig = new Rig();
        Assert.Equal(0, rig.Panel.Redraw());
        Assert.Equal(Enumerable.Range(0, 6).Select(slot => Frame(slot, 2)), rig.Draws.Calls);
    }

    [Fact]
    public void WithoutTheFrameSetNothingIsDrawnForAnEmptySlotAndNoFrameDimsAnIcon()
    {
        var rig = new Rig(frames: false);
        rig.Put(0, 0x1000);                                                       // names no power: the unknown icon, "usable" still false
        rig.Panel.Redraw();
        Assert.Equal([Icon(0, 0x2B5F)], rig.Draws.Calls);
    }

    [Fact]
    public void AnArcaneSpellWithACounterLeftShowsItsIconAndIsNotDimmed()
    {
        var rig = new Rig();
        rig.Group(4, 3);
        rig.Counter(1, 3, 2);
        rig.Put(2, 5);                                                            // spell 4
        rig.Panel.Redraw();
        Assert.Contains(Icon(2, 0x5208 + 4), rig.Draws.Calls);
        Assert.DoesNotContain(Frame(2, 6), rig.Draws.Calls);
        // the order of one slot: its frame, its icon
        var calls = rig.Draws.Calls;
        Assert.Equal(calls.IndexOf(Frame(2, 2)) + 1, calls.IndexOf(Icon(2, 0x5208 + 4)));
    }

    [Fact]
    public void ASpellWithNoCounterLeftIsDimmedAfterItsIcon()
    {
        var rig = new Rig();
        rig.Group(4, 3);
        rig.Counter(1, 3, 0);
        rig.Counter(1, 2, 9);                                                     // another group's counter does not help
        rig.Put(0, 5);
        rig.Panel.Redraw();
        Assert.Equal([Frame(0, 2), Icon(0, 0x5208 + 4), Frame(0, 6)], rig.Draws.Calls.Take(3));
    }

    [Fact]
    public void APriestSpellReadsTheSecondKindOfCounter()
    {
        var rig = new Rig();
        rig.Group(0x50, 4);
        rig.Counter(1, 4, 5);                                                     // the first kind's counter of the same group is not the one
        rig.Counter(2, 4, 0);
        rig.Put(0, 0x51);                                                         // spell 0x50
        rig.Panel.Redraw();
        Assert.Contains(Frame(0, 6), rig.Draws.Calls);
        Assert.Contains(Icon(0, 0x5208 + 0x50), rig.Draws.Calls);
        rig.Counter(2, 4, 1);
        rig.Draws.Calls.Clear();
        rig.Panel.Redraw();
        Assert.DoesNotContain(Frame(0, 6), rig.Draws.Calls);
    }

    [Fact]
    public void AMemberOutOfPlayCastsNothing()
    {
        var rig = new Rig();
        rig.Group(4, 3);
        rig.Counter(1, 3, 2);
        rig.Put(0, 5);
        rig.World.CombatRecords.Combatant(Member)[CombatRecords.Status] = 2;
        rig.Panel.Redraw();
        Assert.Contains(Frame(0, 6), rig.Draws.Calls);
    }

    [Fact]
    public void AMemberWhoHasActedIsDimmedInCombatOnly()
    {
        var rig = new Rig();
        rig.Group(4, 3);
        rig.Counter(1, 3, 2);
        rig.Put(0, 5);
        rig.World.CombatState.Acted[Member] = 1;
        rig.World.Registers.Mode = 0;
        rig.Panel.Redraw();
        Assert.DoesNotContain(Frame(0, 6), rig.Draws.Calls);                      // the world is not in combat

        rig.World.Registers.Mode = 1;
        rig.Draws.Calls.Clear();
        rig.Panel.Redraw();
        Assert.Contains(Frame(0, 6), rig.Draws.Calls);

        rig.World.CombatState.Acted[Member] = 0;
        rig.Draws.Calls.Clear();
        rig.Panel.Redraw();
        Assert.DoesNotContain(Frame(0, 6), rig.Draws.Calls);
    }

    [Fact]
    public void APsionicPowerIsAskedForWithTheIconOffsetAddedAndIsAlwaysDimmed()
    {
        var rig = new Rig();
        // the member knows power 3 and has the points: the right question would be yes
        rig.World.CombatState.PowerFlags[Member * 0x22 + 3] = 0x08;
        rig.Exe[PowerBlock + 1 + 8 * 3] = 5;
        rig.World.CombatAi.Tables = AiTables.FromExecutable(rig.Exe);
        BinaryPrimitives.WriteInt16LittleEndian(rig.World.CombatRecords.Combatant(Member)[CombatRecords.PsionicPoints..], 10);
        Assert.True(rig.World.Psionics.CanStart(Member, 3));

        rig.Put(1, 0x8A + 3 + 1);                                                 // psionic power 3
        rig.Panel.Redraw();
        Assert.Equal([Frame(1, 2), Icon(1, 0xBB8 + 3), Frame(1, 6)], rig.Draws.Calls.Skip(1).Take(3));
    }

    [Fact]
    public void AnEntryThatNamesNoPowerKeepsTheAnswerOfTheSlotBeforeIt()
    {
        var rig = new Rig();
        rig.Group(4, 3);
        rig.Counter(1, 3, 2);
        rig.Put(0, 5);                                                            // usable
        rig.Put(1, 0xAD);                                                         // entry 0xAD - 1 = 0xAC: no power
        rig.Put(2, 0x4000);
        rig.Panel.Redraw();
        Assert.DoesNotContain(Frame(1, 6), rig.Draws.Calls);
        Assert.DoesNotContain(Frame(2, 6), rig.Draws.Calls);
        Assert.Contains(Icon(1, 0x2B5F), rig.Draws.Calls);
        Assert.Contains(Icon(2, 0x2B5F), rig.Draws.Calls);

        rig.Counter(1, 3, 0);                                                     // the first slot is now dimmed, and so are the unknown ones after it
        rig.Draws.Calls.Clear();
        rig.Panel.Redraw();
        Assert.Contains(Frame(1, 6), rig.Draws.Calls);
        Assert.Contains(Frame(2, 6), rig.Draws.Calls);
    }

    [Fact]
    public void AnUnknownEntryBeforeAnyPowerStartsDimmed()
    {
        var rig = new Rig();
        rig.Put(0, 0x2000);
        rig.Panel.Redraw();
        Assert.Equal([Frame(0, 2), Icon(0, 0x2B5F), Frame(0, 6)], rig.Draws.Calls.Take(3));
    }

    [Fact]
    public void WithoutTheWindowTheSlotsAreDrawnAtTheWindowCorner()
    {
        var rig = new Rig(controls: false);
        rig.Panel.Redraw();
        Assert.Equal(Enumerable.Repeat($"frame {WindowLeft} {WindowTop} 2", 6), rig.Draws.Calls);
    }

    [Fact]
    public void TheWorldHoldsOnePanelAndReadsTheHistoryWords()
    {
        var rig = new Rig();
        Assert.Same(rig.World.QuickSpells, rig.World.QuickSpells);
        rig.Put(3, 0x1234);
        Assert.Equal(0x1234, rig.Panel.History(Member, 3));
        Assert.Equal(0, rig.Panel.History(Member, 4));
    }
}
