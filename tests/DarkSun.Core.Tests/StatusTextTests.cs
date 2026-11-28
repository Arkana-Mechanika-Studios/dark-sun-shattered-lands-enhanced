using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Content;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>The status line under a portrait (sub_7AA7B, matched C). No original case captured it; the expectations are worked out from the code.</summary>
public sealed class StatusTextTests
{
    private const int DataSegment = ExecutableRig.DataSegment;
    private const int Member = 2;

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
            Text(0x3000, "Healthy");
            Text(0x3010, "Asleep");
            Text(0x3020, "Dead");
            Text(0x3030, new string('x', 90));
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x11DC + 4), 0x3000);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x11DC + 4 * 2), 0x3010);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x11DC + 4 * 3), 0x3020);
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x11DC + 4 * 4), 0x3030);
            World.InterfaceData = PartsData.FromExecutable(exe);
            World.EffectScreen.KindFlags = new EffectKindFlags(new byte[EffectKindFlags.Size]);
            World.EffectScreen.Kinds = [new("kind one", 1), new("kind two", 1), new("Poisoned", 1)];
            World.HudText.Window = Canvas;
            Parts.Combat[Member * 58 + CombatRecords.Status] = 1;
        }

        public PartsWorld Parts { get; }

        public EffectTable Effects { get; }

        public GameWorld World { get; }

        public PartsCanvas Canvas { get; } = new();

        public void Status(int value) => Parts.Combat[Member * 58 + CombatRecords.Status] = (byte)value;

        public void Condition(byte kind)
        {
            Effects.Open(Effects.Count);
            Effects.Write(Effects.Count - 1, Member, 0, 0, kind, 1, 0, 0);
        }
    }

    [Fact]
    public void AStatusOtherThanOneDrawsTheNameOfThatEntryOfTheTable()
    {
        var rig = new Rig();
        rig.Status(2);

        Assert.Equal("Asleep", rig.World.StatusText.Text(Member));
    }

    [Fact]
    public void StatusOneWithoutAConditionDrawsTheFirstEntryOfTheTable()
    {
        var rig = new Rig();

        Assert.Equal("Healthy", rig.World.StatusText.Text(Member));
    }

    [Fact]
    public void StatusOneWithAConditionDrawsTheNameOfTheFirstKind()
    {
        var rig = new Rig();
        rig.Condition(3);

        Assert.Equal("Poisoned", rig.World.StatusText.Text(Member));
    }

    [Fact]
    public void WithTheGamesTablesLoadedTheConditionOfAMemberShowsTheGamesNameForItsKind()
    {
        var folder = GameDirectory.Locate();
        var path = folder is null ? null : Path.Combine(folder, "DSUN.EXE");
        if (path is null || !File.Exists(path))
        {
            return;
        }
        var exe = File.ReadAllBytes(path);
        var rig = new Rig();
        // the loader of every host: the status line reads the names out of the executable, not out of a table the host fills
        rig.World.LoadExecutableTables(exe);
        rig.Condition(35);

        var text = rig.World.StatusText.Text(Member);

        Assert.Equal("POISONED", new string([.. text.Where(char.IsLetter)]).ToUpperInvariant());
        Assert.Equal(text, rig.World.EffectScreen.KindEntry(35).Name);
    }

    [Fact]
    public void AConditionKindTheTableHasNoNameForIsTheEmptyText()
    {
        var rig = new Rig();
        rig.Condition(9);

        Assert.Equal(string.Empty, rig.World.StatusText.Text(Member));
    }

    [Fact]
    public void TheTextIsHeldWithinEightyCharacters()
    {
        var rig = new Rig();
        rig.Status(4);

        Assert.Equal(79, rig.World.StatusText.Text(Member).Length);
    }

    [Fact]
    public void TheTextIsCentredInTheFieldAndDrawnInTheInterfaceColours()
    {
        var rig = new Rig();
        rig.Status(3);
        rig.Canvas.TextColor = 0x21;
        rig.Canvas.ShadeColor = 0x22;

        rig.World.StatusText.Draw(Member, 10, 77);

        // "Dead" is 32 pixels wide: (50 - 32) / 2 = 9
        Assert.Equal(["text 19,77 33/34 'Dead'"], rig.Canvas.Log);
    }

    [Fact]
    public void ATextWiderThanTheFieldStartsLeftOfItButNotBeforeTheFirstColumn()
    {
        var rig = new Rig();
        rig.Status(2);
        rig.World.StatusText.Draw(Member, 1, 5);
        rig.Status(4);
        rig.World.StatusText.Draw(Member, 20, 6);
        rig.World.StatusText.Draw(Member, 0, 7);

        // "Asleep" is 48 pixels: 1 + 1; the 79 characters are 632 pixels: 20 + (50 - 632) / 2 = -271, then 1
        Assert.Equal(["text 2,5 17/18 'Asleep'", $"text 1,6 17/18 '{new string('x', 79)}'", $"text 1,7 17/18 '{new string('x', 79)}'"], rig.Canvas.Log);
    }

    [Fact]
    public void WithoutAMainWindowTheLineCannotBeDrawn()
    {
        var rig = new Rig();
        rig.World.HudText.Window = null;

        Assert.Throws<InvalidOperationException>(() => rig.World.StatusText.Draw(Member, 0, 0));
    }
}
