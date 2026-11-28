using System.Buffers.Binary;
using System.Text;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The party member's name plate (sub_2962B, matched C) and the interface panels drawn together (sub_29908, matched C). No original case captured them; the expectations are
/// worked out from the code over a party of four and a window whose text is eight pixels a character plus one.
/// </summary>
public sealed class NamePlateTests
{
    private const int DataSegment = 297312;

    internal sealed class Window : IWindowCanvas
    {
        public List<string> Log { get; } = [];

        public int Left => 0;

        public int Top => 0;

        public GuiControls Controls { get; } = new([]);

        public GuiColors Colors { get; } = new();

        public int TextColor => 0x11;

        public int ShadeColor => 0x12;

        public (int X, int Y) PointerPosition() => (0, 0);

        public void SetMode(int mode)
        {
        }

        public void FillRectangle(int left, int top, int right, int bottom, int color)
        {
        }

        public void FormatText(int x, int y, string format, params object[] arguments) => Log.Add($"{x},{y} {arguments[^1]} {arguments[3]}/{arguments[5]}");

        public int TextWidth(string text) => text.Length * 8 + 1;

        public void Present(int left, int top, int right, int bottom)
        {
        }

        public void Redraw()
        {
        }

        public void SetControlText(int control, string text)
        {
        }

        public void SetTextBox(int control, string text)
        {
        }

        public void Refresh()
        {
        }
    }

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

    // a frame of 2 x 1 pixels of the colours 4 and 5
    private static byte[] Bitmap()
    {
        byte[] frame = [2, 0, 1, 0, 0, 0x00, 0x80, 2, 3, 0x02, 4, 5, 0xFF];
        var bytes = new byte[10 + 4 + frame.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(6), 14);
        frame.CopyTo(bytes, 14);
        return bytes;
    }

    // a BMP chunk of two frames of 2 x 1 pixels: the first of the colours 4 and 5, the second of 6 and 7
    private static byte[] TwoFrames()
    {
        byte[] first = [2, 0, 1, 0, 0, 0x00, 0x80, 2, 3, 0x02, 4, 5, 0xFF];
        byte[] second = [2, 0, 1, 0, 0, 0x00, 0x80, 2, 3, 0x02, 6, 7, 0xFF];
        var bytes = new byte[10 + 4 + first.Length + second.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(6), 14);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(10), (uint)(14 + first.Length));
        first.CopyTo(bytes, 14);
        second.CopyTo(bytes, 14 + first.Length);
        return bytes;
    }

    internal sealed class Rig
    {
        public Rig(bool withPicture = true)
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
            for (var h = 1; h < 5; h++)
            {
                catalog[h * 3] = (byte)ObjectKind.Combatant;
                BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(h * 3 + 1), (short)(h - 1));
            }
            Combat = new byte[4 * 58];
            Characters = new byte[4 * 71];
            for (var pool = 0; pool < 4; pool++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(pool * 58 + 4), (short)pool);
            }
            var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), catalog, [null, Combat, null, Characters, null]);
            Effects = new EffectTable();
            World = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8), new LoggedScriptWorld(_ => { }))
            {
                Effects = new ActorEffects(Effects, new Services()),
            };
            var exe = new byte[DataSegment + 0x1000];
            Encoding.Latin1.GetBytes("???/???").CopyTo(exe, DataSegment + 0xD72);
            Encoding.Latin1.GetBytes("%d/%d").CopyTo(exe, DataSegment + 0xD7A);
            Encoding.Latin1.GetBytes("Okay").CopyTo(exe, DataSegment + 0xD80);
            Encoding.Latin1.GetBytes("Move : %d").CopyTo(exe, DataSegment + 0xD85);
            World.InterfaceData = PartsData.FromExecutable(exe);
            World.EffectScreen.KindFlags = new EffectKindFlags(new byte[EffectKindFlags.Size]);
            World.EffectScreen.Kinds = [new("kind one", 1), new("kind two", 1), new("Poisoned", 1), new("kind four", 1)];
            var surfaces = new GraphicsSurfaces(0x100, 0x1000);
            foreach (ushort page in new ushort[] { 0, 1 })
            {
                surfaces.SetLeft(page, 0);
                surfaces.SetTop(page, 0);
                surfaces.SetRight(page, 319);
                surfaces.SetBottom(page, 199);
            }
            Surfaces = surfaces;
            var canvases = new SurfaceCanvases(surfaces);
            Canvases = canvases;
            (Page0, Page1) = (new IndexedCanvas(320, 200), new IndexedCanvas(320, 200));
            canvases.Attach(0, Page0);
            canvases.Attach(1, Page1);
            var builder = new GffBuilder().Add(Font.FontType, Font.UiFontId, new byte[0x108]);
            builder.Add(Content.Graphics.Bitmap.BitmapType, InterfaceFrame.BitmapId, TwoFrames());
            if (withPicture)
            {
                builder.Add(Content.Graphics.Bitmap.BitmapType, NamePlate.BitmapId, Bitmap());
            }
            Art = GuiArt.Load(builder.Build(), new GffBuilder().Build());
            Panels = new InterfacePanels(surfaces, canvases) { PartyMode = 2 };
            Plate = new NamePlate(World.EffectScreen, surfaces, canvases, Art, Panels, () => Active) { Window = Canvas };
            Frame = new InterfaceFrame(canvases, Art);
            Draw = new InterfacePanelDraw(Frame, Plate, Panels);
            // the active member: handle 2 (pool 1), 12 of 20 hit points, 25 moves
            Name(1, "Rikus");
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(58), 12);
            BinaryPrimitives.WriteInt16LittleEndian(Characters.AsSpan(71 + 8), 20);
            World.CombatState.SetMoves(1, 25);
        }

        public byte[] Combat { get; }

        public byte[] Characters { get; }

        public EffectTable Effects { get; }

        public GameWorld World { get; }

        public GraphicsSurfaces Surfaces { get; }

        public SurfaceCanvases Canvases { get; }

        public IndexedCanvas Page0 { get; }

        public IndexedCanvas Page1 { get; }

        public GuiArt Art { get; }

        public InterfacePanels Panels { get; }

        public NamePlate Plate { get; }

        public InterfaceFrame Frame { get; }

        public InterfacePanelDraw Draw { get; }

        public Window Canvas { get; } = new();

        public int Active { get; set; } = 2;

        public void Name(int pool, string name) => Encoding.Latin1.GetBytes(name).CopyTo(Combat, pool * 58 + 40);
    }

    // the x of a line centred on a 2 pixel wide picture at 215: the text width is eight a character and one, the halving truncates toward zero
    private static int CentreX(string text) => (2 - (text.Length * 8 + 1)) / 2 + 0xD7;

    [Fact]
    public void ThePlateDrawsThePictureAndFourCentredLines()
    {
        var rig = new Rig();

        rig.Plate.Draw(0, 0);

        Assert.Equal(4, rig.Page0.Pixels[4 * 320 + 0xD7]);
        Assert.Equal(5, rig.Page0.Pixels[4 * 320 + 0xD8]);
        Assert.Equal(1, rig.Panels.PlateDrawn);
        Assert.Equal(
            [
                $"{CentreX("Rikus")},6 Rikus 17/18",
                $"{CentreX("12/20")},12 12/20 17/18",
                $"{CentreX("Okay")},18 Okay 17/18",
                $"{CentreX("Move : 2")},24 Move : 2 17/18",
            ],
            rig.Canvas.Log);
        Assert.Equal(-15, (2 - 33) / 2);                    // the truncation the centring relies on: not -16
    }

    [Fact]
    public void WithoutAWindowNothingIsDrawnAndWithoutThePictureNothingFollows()
    {
        var none = new Rig();
        none.Plate.Window = null;
        none.Plate.Draw(0, 0);
        Assert.Equal(0, none.Panels.PlateDrawn);
        Assert.False(none.Page0.Covered[4 * 320 + 0xD7]);

        var bare = new Rig(withPicture: false);
        bare.Plate.Draw(0, 0);
        Assert.Equal(0, bare.Panels.PlateDrawn);
        Assert.Empty(bare.Canvas.Log);
    }

    [Fact]
    public void AnActorThatIsNotACombatantGetsThePictureAndNoText()
    {
        var rig = new Rig { Active = 300 };

        rig.Plate.Draw(0, 0);

        Assert.Equal(1, rig.Panels.PlateDrawn);
        Assert.True(rig.Page0.Covered[4 * 320 + 0xD7]);
        Assert.Empty(rig.Canvas.Log);
    }

    [Fact]
    public void TheNoObjectHandleGetsThePictureAndNoText()
    {
        // the active actor DS:4979 holds 9999 between the end of a fight and the party's return (the combat machine stores it); sub_2D38F reads the catalog past its end (a zero kind): no
        // character, so the plate keeps its picture and writes nothing, and nothing throws
        var rig = new Rig { Active = ObjectStore.NoObject };

        rig.Plate.Draw(0, 1);
        rig.Draw.Draw(0, 1);

        Assert.Equal(1, rig.Panels.PlateDrawn);
        Assert.True(rig.Page0.Covered[4 * 320 + 0xD7]);
        Assert.Empty(rig.Canvas.Log);
        Assert.False(ActorFootprint.IsCombatant(rig.World.Objects, ObjectStore.NoObject));
        Assert.Null(ActorFootprint.SizeByte(rig.World.Objects, ObjectStore.NoObject));
    }

    [Fact]
    public void AHandleAboveFourHasUnknownHitPoints()
    {
        var rig = new Rig();
        rig.World.Objects.SetEntry(5, ObjectKind.Combatant, 1);

        rig.Active = 5;
        rig.Plate.Draw(0, 0);

        Assert.Equal($"{CentreX("???/???")},12 ???/??? 17/18", rig.Canvas.Log[1]);
    }

    [Fact]
    public void ASickMemberShowsTheFirstConditionAndAHealthyOneOkay()
    {
        var rig = new Rig();
        rig.Combat[58 + 28] = 1;
        rig.Effects.Open(rig.Effects.Count);
        rig.Effects.Write(rig.Effects.Count - 1, 2, 0, 0, 3, 1, 0, 0);          // the kind 3 on the actor 2

        rig.Plate.Draw(0, 0);
        Assert.Equal($"{CentreX("Poisoned")},18 Poisoned 17/18", rig.Canvas.Log[2]);

        rig.Canvas.Log.Clear();
        rig.Combat[58 + 28] = 0;                                                 // the status byte is not 1: no lookup
        rig.Plate.Draw(0, 0);
        Assert.Equal($"{CentreX("Okay")},18 Okay 17/18", rig.Canvas.Log[2]);
    }

    [Fact]
    public void AStatusOfOneWithNoConditionListedShowsOkay()
    {
        var rig = new Rig();
        rig.Combat[58 + 28] = 1;

        rig.Plate.Draw(0, 0);

        Assert.Equal($"{CentreX("Okay")},18 Okay 17/18", rig.Canvas.Log[2]);
    }

    [Fact]
    public void TheMovesAreDividedByTenAsASignedInt()
    {
        var rig = new Rig();
        rig.World.CombatState.SetMoves(1, -25);

        rig.Plate.Draw(0, 0);

        Assert.Equal($"{CentreX("Move : -2")},24 Move : -2 17/18", rig.Canvas.Log[3]);
    }

    [Fact]
    public void WithTheSecondArgumentOnePageGetsThePlateCopiedToTheOtherPage()
    {
        var rig = new Rig();

        rig.Plate.Draw(0, 1);

        Assert.Equal(4, rig.Page1.Pixels[4 * 320 + 0xD7]);
        Assert.Equal(5, rig.Page1.Pixels[4 * 320 + 0xD8]);
        // the sub-surfaces were released again
        Assert.False(rig.Surfaces.IsAllocated(2));
        Assert.False(rig.Surfaces.IsAllocated(3));

        var other = new Rig();
        other.Plate.Draw(0, 0);
        Assert.False(other.Page1.Covered[4 * 320 + 0xD7]);
    }

    [Fact]
    public void ThePanelsDrawTheFrameAndThePlateOnlyWithAPartyMode()
    {
        var rig = new Rig();
        rig.Panels.PartyMode = 1;
        rig.Draw.Draw(0, 0);
        Assert.Equal(0, rig.Panels.PlateDrawn);
        Assert.Empty(rig.Canvas.Log);

        rig.Panels.PartyMode = 0;
        rig.Draw.Draw(0, 0);
        Assert.Empty(rig.Canvas.Log);

        rig.Panels.PartyMode = 2;
        rig.Draw.Draw(0, 0);
        Assert.Equal(1, rig.Panels.PlateDrawn);
        Assert.Equal(4, rig.Canvas.Log.Count);
    }

    [Fact]
    public void ThePanelsDrawTheFrameWithTheFrameLastShownAndTheSecondArgument()
    {
        var rig = new Rig();
        rig.Panels.PartyMode = 0;
        rig.Frame.Draw(1, 1, 0);                              // the frame 1 is remembered (and drawn on the page 1)

        rig.Draw.Draw(0, 1);

        Assert.Equal((6, 7), (rig.Page0.Pixels[10 * 320 + 10], rig.Page0.Pixels[10 * 320 + 11]));
        Assert.Equal((6, 7), (rig.Page1.Pixels[10 * 320 + 10], rig.Page1.Pixels[10 * 320 + 11]));
        Assert.Equal(1, rig.Frame.Frame);
    }
}
