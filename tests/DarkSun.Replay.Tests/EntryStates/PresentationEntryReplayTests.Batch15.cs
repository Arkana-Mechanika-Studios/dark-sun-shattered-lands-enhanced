using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The Presentation function of the recorded function entries: the %s handler of the text formatter, sub_1F9DB exe 0x14DDB. The four captured calls run with the formatter's
/// text-buffer sink (the sink pointer DS:1154 is the append of the text modes): the far pointer at the argument cursor (BP) is a text, whose bytes up to the zero go to the sink
/// one at a time. The C# runs it through <see cref="TextEngine.FormatText"/> with the format "%s", which calls the handler and nothing else, in text mode 2 (continue at the
/// output cursor DS:A07B) and compares the buffer bytes and the cursor.
/// </summary>
public sealed class PresentationBatch15ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "Presentation" && f.Batch == "cr17-entry-batch15" && f.FileOffset == 0x14DDB)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheStringHandlerWithFourStates()
    {
        var functions = Index.Functions.Where(f => f.Batch == "cr17-entry-batch15" && f.Subsystem == "Presentation").ToList();
        Assert.Equal([0x14DDB], functions.Select(f => f.FileOffset));
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void ATextFormatStringCallReplaysToTheOriginalsExitState(string function, string id)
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
        var difference = FormatString(new PresentationEntryCase(state), projection) ?? projection.Compare(state);
        return (projection, difference);
    }

    [Fact]
    public void AWrongBufferByteOrCursorIsReportedAsADifference()
    {
        var (state, missing) = Index.Open("sub_1F9DB", "b15-f014ddb-state00");
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        var bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[WorldRam.Ds(0x9E1A)]++;
        Assert.Contains("the text buffer differs", Run(state.With(exit: state.Exit.WithBytes(bytes))).Difference);
        bytes = (byte[])state.Exit.Bytes.Clone();
        bytes[WorldRam.Ds(0xA07B)]++;
        Assert.Contains("the output cursor differs", Run(state.With(exit: state.Exit.WithBytes(bytes))).Difference);
    }

    // orig: sub_1F9DB exe 0x14DDB (the %s handler, TextEngine.FormatString): `les di, [bp]; add bp, 4` takes the next far pointer of the argument cursor and every byte up to the
    // zero goes to the sink DS:1154 (the text-mode append here, which writes the byte and a zero after it and advances the output pointer DS:A07B)
    private static string? FormatString(PresentationEntryCase c, Projection p)
    {
        var frame = c.State.Payload.GetProperty("stack_frame");
        var cursor = c.Cells.Entry.Integer(frame.GetProperty("ss").GetInt32() * 16 + (int)(c.State.Payload.GetProperty("entry").GetProperty("cpu").GetProperty("general_u32")[6].GetInt64() & 0xFFFF), 4, false, "the argument cursor's far pointer");
        var text = c.Text(Far.Linear(cursor), "the %s text");
        var outputAt = c.Cells.Pointer(PresentationEntryCase.Ds(0xA07B), "the output pointer DS:A07B");
        var offsetBefore = (int)(c.Cells.Entry.Integer(PresentationEntryCase.Ds(0xA07B), 2, false, "the output offset DS:A07B"));
        var buffer = new byte[64];
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        var engine = new TextEngine(surfaces, new SurfaceCanvases(surfaces))
        {
            Context = new TextContext { Output = new TextPointer(buffer, 0) },
        };
        engine.FormatText(2, [(byte)'%', (byte)'s'], new FormatArguments(text));
        p.Cell("the text buffer", outputAt, buffer[..(text.Length > 0 ? text.Length + 1 : 0)]);
        p.Word("the output cursor", PresentationEntryCase.Ds(0xA07B), offsetBefore + engine.Context!.Output.Offset);
        return null;
    }
}
