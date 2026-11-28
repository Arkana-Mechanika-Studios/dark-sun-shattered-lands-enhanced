using DarkSun.Content.Graphics;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The Presentation function of the recorded function entries: the word-wrapped text sub_1FB9B exe 0x14F9B (TextEngine.DrawWrappedText) with its first line number 2 to 5, so that
/// each captured call measures the one line of the text and skips it without drawing. The call is loaded from typed cells: the text context the pointer cs:1052 names (the
/// original copies its 26 bytes to CS:1056 on entry), the surface tables CS:0004.. at the context's surface, and the glyph widths the line's characters read from the FONT resource.
/// It is compared on the cells the original leaves: the context copy, the last line's width, room and bounds, and the skip counter.
/// </summary>
public sealed class PresentationBatch18ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    // CS:1052 (the text context pointer), the copy of the context CS:1056, the line cells CS:1158..115F and the skip, deferred and pending words CS:1164..1169; the surface tables
    // start at CS:0004 with 256 words each (base, aux, left, top, right, bottom, flags); the code segment of the graphics routines is linear 0x11900
    private const int ContextPointer = 0x12952;
    private const int ContextCopy = 0x12956;
    private const int LineCells = 0x12A58;
    private const int SkipCells = 0x12A64;
    private const int ActiveCells = 0x12704;
    private const int Tables = 0x11904;

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "Presentation" && f.Batch == "cr17-entry-batch18" && f.FileOffset == 0x14F9B)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheWrappedTextWithFourStates()
    {
        var functions = Index.Functions.Where(f => f.Batch == "cr17-entry-batch18" && f.Subsystem == "Presentation").ToList();
        Assert.Equal([0x14F9B], functions.Select(f => f.FileOffset));
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void AWrappedTextCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var (projection, difference) = Run(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    private static (Projection Projection, string? Difference) Run(EntryState state)
    {
        var projection = new Projection();
        var difference = Wrap(new PresentationEntryCase(state), projection) ?? projection.Compare(state);
        return (projection, difference);
    }

    [Fact]
    public void AWrongLineWidthOrSkipCounterIsReportedAsADifference()
    {
        var (state, missing) = Index.Open("sub_1FB9B", "b18-f014f9b-state00");
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        var bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[LineCells]++;
        Assert.Contains("differs", Run(state.With(exit: state.Exit.WithBytes(bytes))).Difference);
        bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[SkipCells]++;
        Assert.Contains("differs", Run(state.With(exit: state.Exit.WithBytes(bytes))).Difference);
    }

    private sealed class CountingGlyphs : IGlyphSink
    {
        public List<ushort> Drawn { get; } = [];

        public void Draw(ushort character) => Drawn.Add(character);
    }

    // orig: sub_1FB9B exe 0x14F9B (TextEngine.DrawWrappedText): (first line); the context is copied to CS:1056, the active surface's cells are filled from the tables, and each line is
    // measured from the source text; a line before the first one asked for is skipped (the counter CS:1164 counts down), and the call ends when the text does
    private static string? Wrap(PresentationEntryCase c, Projection p)
    {
        var frame = c.State.Payload.GetProperty("stack_frame");
        var startLine = (ushort)c.Entry.Integer(frame.GetProperty("ss").GetInt32() * 16 + frame.GetProperty("entry_sp").GetInt32() + 4, 2, false, "the first line argument");
        var at = Far.Linear(c.Entry.Integer(ContextPointer, 4, false, "the text context pointer cs:1052"));
        var record = c.Entry.Read(at, 26, "the text context");
        var (handle, x, y) = (BitConverter.ToUInt16(record, 0), BitConverter.ToInt16(record, 2), BitConverter.ToInt16(record, 4));
        var fontAt = Far.Linear(BitConverter.ToUInt32(record, 6));
        var (sourceOffset, outputOffset) = (BitConverter.ToUInt16(record, 16), BitConverter.ToUInt16(record, 20));
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        short Table(int index) => (short)c.Entry.Integer(Tables + 0x200 * index + 2 * handle, 2, true, "a surface table word");
        surfaces.SetLeft(handle, Table(2));
        surfaces.SetTop(handle, Table(3));
        surfaces.SetRight(handle, Table(4));
        surfaces.SetBottom(handle, Table(5));
        // the FONT resource: the glyph width of a character is the word at the offset the word at 0x108 + 2 * character holds; only the characters the original measured are observed
        int Width(int character) => c.Entry.Covers(fontAt + 0x108 + 2 * character, 2) && c.Entry.Covers(fontAt + (int)c.Entry.Integer(fontAt + 0x108 + 2 * character, 2, false, "a glyph offset"), 2)
            ? (int)c.Entry.Integer(fontAt + (int)c.Entry.Integer(fontAt + 0x108 + 2 * character, 2, false, "a glyph offset"), 2, true, "a glyph width") : -0x4000;
        var glyphs = Enumerable.Range(0, 256).Select(ch => new Glyph(Width(ch), [])).ToArray();
        var height = c.Entry.Covers(fontAt + 2, 2) ? (int)c.Entry.Integer(fontAt + 2, 2, false, "the font height") : 0;
        var font = new Font(height, 0, 0, new byte[Font.ColorMapSize], glyphs);
        var text = c.Text(Far.Linear(BitConverter.ToUInt32(record, 16)), "the source text");
        var sink = new CountingGlyphs();
        var engine = new TextEngine(surfaces, new SurfaceCanvases(surfaces))
        {
            Glyphs = sink,
            Context = new TextContext
            {
                Surface = handle, X = x, Y = y, Font = font, Alignment = BitConverter.ToUInt16(record, 24),
                Source = new TextPointer([.. text, 0], 0), Output = new TextPointer(null, outputOffset),
            },
        };
        engine.DrawWrappedText(startLine);
        if (sink.Drawn.Count != 0)
        {
            return $"the C# drew {sink.Drawn.Count} characters; the original skipped the line";
        }
        var (width, room, start, end, skip) = engine.WrapCells;
        var context = engine.Context!;
        var copy = (byte[])record.Clone();
        BitConverter.GetBytes((short)context.X).CopyTo(copy, 2);
        BitConverter.GetBytes((short)context.Y).CopyTo(copy, 4);
        BitConverter.GetBytes((ushort)(sourceOffset + context.Source.Offset)).CopyTo(copy, 16);
        BitConverter.GetBytes((ushort)context.Output.Offset).CopyTo(copy, 20);
        p.Cell("the context copy CS:1056", ContextCopy, copy);
        p.Cell("the line cells CS:1158..115F", LineCells, [.. BitConverter.GetBytes(width), .. BitConverter.GetBytes(room), .. BitConverter.GetBytes((ushort)start), .. BitConverter.GetBytes((ushort)end)]);
        p.Cell("the skip, deferred and pending words CS:1164..1169", SkipCells, [.. BitConverter.GetBytes(skip), .. BitConverter.GetBytes(engine.ScrollDeferred), .. BitConverter.GetBytes(engine.ScrollPending)]);
        // the active surface's cells CS:0E04..0E27 are the table words of the selected surface (GraphicsSurfaces.Select reads them from its own record)
        p.Homeless("the active surface cells CS:0E04..0E27", ActiveCells, 36);
        return null;
    }
}
