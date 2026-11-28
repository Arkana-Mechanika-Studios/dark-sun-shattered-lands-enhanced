using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>The look window of a creature (sub_69B2C, symbolic assembly). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class CreatureLookTests
{
    private const int DataSegment = ExecutableRig.DataSegment;
    private const int Member = 1;

    private sealed class Services : IEffectServices
    {
        public int Clock => 0;

        public sbyte ClockDivisor => 1;

        public void ScheduleExpiry(int due, short owner, byte serial)
        {
        }

        public void CancelExpiry(short owner, byte serial)
        {
        }

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind)
        {
        }

        public void Recalculate(short actor)
        {
        }

        public void RewriteTimedOwners(short oldHandle, short newHandle)
        {
        }
    }

    private sealed class Bars(List<string> log) : IPieceBitmapResources, IBarSurfaces
    {
        public IPieceBitmap? Read(int resourceId, bool firstFrameOnly) => new PartsBitmap($"bmp{resourceId}", 164, 12, log);

        public int ObjectBitmap(int objectId) => -1;

        public int CreateSubSurface(int parent, int left, int top, int right, int bottom)
        {
            log.Add($"sub {parent} {left},{top},{right},{bottom}");
            return 7;
        }

        public void DrawBitmap(int surface, int x, int y, IPieceBitmap bitmap, int frame) => bitmap.Draw(x, y, frame);

        public void ReleaseSurface(int surface)
        {
        }
    }

    private sealed class Rig
    {
        public Rig()
        {
            Parts = new PartsWorld();
            Effects = new EffectTable();
            World = new GameWorld(Parts.Store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
                new LoggedScriptWorld(_ => { })) { Effects = new ActorEffects(Effects, new Services()) };
            var exe = new byte[DataSegment + 0x3600];
            void Text(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
            Text(0x87E, "Lv %d");
            Text(0x885, "HD %d");
            Text(0x3000, "Dead");
            Text(0x3010, "Asleep");
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x11DC + 4 * 3), 0x3000);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x11DC + 4 * 2), 0x3010);
            World.InterfaceData = PartsData.FromExecutable(exe);
            World.EffectScreen.KindFlags = new EffectKindFlags(new byte[EffectKindFlags.Size]);
            World.EffectScreen.Kinds = [new("kind one", 1), new("kind two", 1), new("Poisoned", 1), new("kind four", 1)];
            Look = new CreatureLook(World, new SliderBar(new Bars(Canvas.Log), new Bars(Canvas.Log)));
            Name("Rikus");
            Combat(CombatRecords.HitPoints, 12);
            Character(8, 20);
            Combat(CombatRecords.Status, 1);
            Character(CombatRecords.ClassLevels, 5);
        }

        public PartsWorld Parts { get; }

        public EffectTable Effects { get; }

        public GameWorld World { get; }

        public CreatureLook Look { get; }

        public PartsCanvas Canvas { get; } = new() { Left = 100, Top = 50 };

        public void Name(string name) => Encoding.Latin1.GetBytes(name).CopyTo(Parts.Combat, Member * 58 + 0x28);

        public void Combat(int at, int value)
        {
            if (at == CombatRecords.Status)
            {
                Parts.Combat[Member * 58 + at] = (byte)value;
            }
            else
            {
                PartsWorld.Word(Parts.Combat, Member * 58 + at, value);
            }
        }

        public void Character(int at, int value)
        {
            if (at == CombatRecords.ClassLevels || at == CombatRecords.Race)
            {
                Parts.Characters[Member * 71 + at] = (byte)value;
            }
            else
            {
                PartsWorld.Word(Parts.Characters, Member * 71 + at, value);
            }
        }

        public void Condition(byte kind)
        {
            Effects.Open(Effects.Count);
            Effects.Write(Effects.Count - 1, Member, 0, 0, kind, 1, 0, 0);
        }

        public List<string> Texts() => Canvas.Log.Where(entry => entry.StartsWith("text", StringComparison.Ordinal)).ToList();
    }

    private static string Text(int y, string text) => $"text {CreatureLook.Left},{y} {CreatureLook.Foreground}/{CreatureLook.Shade} '{text}'";

    [Fact]
    public void TheBarIsDrawnFirstAtItsPlaceFromTheHitPointsAndTheBaseHitPoints()
    {
        var rig = new Rig();

        rig.Look.Draw(rig.Canvas, Member);

        // 12 of 20: 12 * 164 / 20 / 2 = 49; the fill's right edge is 100 + 5 + 1 + 49 = 155
        Assert.Contains("draw bmp20106 105,55 frame 0", rig.Canvas.Log);
        Assert.Contains("sub 1 106,56,155,65", rig.Canvas.Log);
        Assert.True(rig.Canvas.Log.IndexOf("draw bmp20106 105,55 frame 0") < rig.Canvas.Log.IndexOf(Text(0x10, "Rikus")));
    }

    [Fact]
    public void TheNameAndTheClassLineFollowAndTheFormatDependsOnTheRace()
    {
        var rig = new Rig();

        rig.Look.Draw(rig.Canvas, Member);

        Assert.Equal(Text(0x10, "Rikus"), rig.Texts()[0]);
        Assert.Equal(Text(0x17, "Lv 5"), rig.Texts()[1]);

        var other = new Rig();
        other.Character(CombatRecords.Race, 2);
        other.Look.Draw(other.Canvas, Member);
        Assert.Equal(Text(0x17, "HD 5"), other.Texts()[1]);
    }

    [Fact]
    public void TheClassLevelIsASignedByte()
    {
        var rig = new Rig();
        rig.Character(CombatRecords.ClassLevels, 0xFE);

        rig.Look.Draw(rig.Canvas, Member);

        Assert.Equal(Text(0x17, "Lv -2"), rig.Texts()[1]);
    }

    [Fact]
    public void ACreatureWithConditionsListsThemOnePerRowMostImportantFirst()
    {
        var rig = new Rig();
        rig.Condition(1);
        rig.Condition(3);
        var order = new[] { 1, 3 }.OrderByDescending(ConditionRank.Of).ToArray();
        string[] names = ["kind one", "kind two", "Poisoned", "kind four"];

        rig.Look.Draw(rig.Canvas, Member);

        Assert.Equal([Text(0x10, "Rikus"), Text(0x17, "Lv 5"), Text(0x1E, names[order[0] - 1]), Text(0x25, names[order[1] - 1])], rig.Texts());
    }

    [Fact]
    public void ACreatureWithoutConditionsDrawsNothingMore()
    {
        var rig = new Rig();

        rig.Look.Draw(rig.Canvas, Member);

        Assert.Equal(2, rig.Texts().Count);
    }

    [Fact]
    public void ACreatureWhoseStatusIsNotOneShowsTheNameOfItsStatusInEveryRowLeft()
    {
        var rig = new Rig();
        rig.Combat(CombatRecords.Status, 3);

        rig.Look.Draw(rig.Canvas, Member);

        Assert.Equal([Text(0x10, "Rikus"), Text(0x17, "Lv 5"), Text(0x1E, "Dead"), Text(0x25, "Dead"), Text(0x2C, "Dead"), Text(0x33, "Dead")], rig.Texts());
    }

    [Fact]
    public void AnotherStatusUsesItsOwnEntryOfTheTable()
    {
        var rig = new Rig();
        rig.Combat(CombatRecords.Status, 2);

        rig.Look.Draw(rig.Canvas, Member);

        Assert.Equal(Text(0x1E, "Asleep"), rig.Texts()[2]);
    }

    [Fact]
    public void AConditionKindTheTableHasNoNameForIsDrawnAsTheEmptyText()
    {
        var rig = new Rig();
        rig.Condition(9);

        rig.Look.Draw(rig.Canvas, Member);

        Assert.Equal(Text(0x1E, string.Empty), rig.Texts()[2]);
    }

    [Fact]
    public void WithoutAnEffectListTheConditionRowsAreEmpty()
    {
        var rig = new Rig();
        var world = new GameWorld(rig.Parts.Store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0),
            new LoggedScriptWorld(_ => { }));
        world.InterfaceData = rig.World.InterfaceData;
        world.EffectScreen.KindFlags = rig.World.EffectScreen.KindFlags;
        var canvas = new PartsCanvas();

        new CreatureLook(world, new SliderBar(new Bars(canvas.Log), new Bars(canvas.Log))).Draw(canvas, Member);

        Assert.Equal(2, canvas.Log.Count(entry => entry.StartsWith("text", StringComparison.Ordinal)));
    }
}
