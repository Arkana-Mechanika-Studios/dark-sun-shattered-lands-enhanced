using DarkSun.Content.Graphics;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the Presentation functions: the font colour translation sub_1F417 exe 0x14817 and the formatter's control handlers %H sub_1F9F8
/// exe 0x14DF8, %V sub_1FA07 exe 0x14E07, %u sub_1FA27 exe 0x14E27, %D sub_1FA6E exe 0x14E6E and %U sub_1FA8E exe 0x14E8E. The handlers are entered by the formatter with BP
/// pointing at the argument words (so the "arguments" of the call are the words at SS:BP, and BP advances by what they consume); the C# runs the same single control through
/// <see cref="TextEngine.FormatText"/> in the text mode that continues the context's output pointer (mode 2, the one the original's sink f612 implements). The text context is the
/// record at linear 0x556C7: surface +0, x +2, y +4, font +6, output pointer +20.
/// </summary>
public sealed class PresentationBatches1314ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private delegate string? Handler(PresentationEntryCase c, Projection p);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0x14817] = TranslateColor,
        [0x14DF8] = (c, p) => Cursor(c, p, x: true),
        [0x14E07] = (c, p) => Cursor(c, p, x: false),
        [0x14E27] = (c, p) => Number(c, p, "%u", wide: false),
        [0x14E6E] = (c, p) => Number(c, p, "%D", wide: true),
        [0x14E8E] = (c, p) => Number(c, p, "%U", wide: true),
    };

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "Presentation" && f.Batch == "cr17-entry-batch14" && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesBatch14sSixPresentationFunctions()
    {
        var functions = Index.Functions.Where(f => f.Subsystem == "Presentation" && f.Batch == "cr17-entry-batch14").ToList();
        Assert.Equal([0x14817, 0x14DF8, 0x14E07, 0x14E27, 0x14E6E, 0x14E8E], functions.Select(f => f.FileOffset));
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void ABatch14PresentationCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var projection = new Projection();
        var difference = Handlers[state.FileOffset](new PresentationEntryCase(state), projection) ?? projection.Compare(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    private static string? Returned(string what, long expected, long actual) =>
        expected == actual ? null : $"{what}: the C# returns {actual:X}, the original {expected:X}";

    // the text context record lies at a fixed place in the code segment's data (linear 0x556C7 in this image): its font field (+6) is the cell 0x556CD that the text width
    // function calls cs:1052, and the cells the handlers write (x at 0x556C9, y at 0x556CB, the output pointer at 0x556DB) are its +2, +4 and +20
    private const int ContextAt = 0x556C7;

    private static int Context(PresentationEntryCase c) => ContextAt;

    private static TextEngine Engine()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        return new TextEngine(surfaces, new SurfaceCanvases(surfaces));
    }

    // orig: sub_1F417 exe 0x14817 (TextEngine.TranslateColor): (colour word) far; the byte at the active font's colour map (font +8) indexed by the low byte, the high byte passing through
    private static string? TranslateColor(PresentationEntryCase c, Projection p)
    {
        var context = Context(c);
        var fontAt = c.Cells.Pointer(context + 6, "the font pointer in the text context");
        var map = c.Entry.Read(fontAt + 8, Font.ColorMapSize, "the font colour map");
        var engine = Engine();
        engine.Context = new TextContext { Font = new Font(0, 0, 0, map, []) };
        var colour = (ushort)c.Cells.Argument(0, far: true);
        return Returned("the translated colour", c.ReturnedWord, engine.TranslateColor(colour));
    }

    /// <summary>The linear address of the words the handler reads (SS:BP), and how far it moved BP.</summary>
    private static (int Linear, int Advance) ArgumentCursor(PresentationEntryCase c)
    {
        var (entry, exit) = (Registers(c.State.Payload.GetProperty("entry")), Registers(c.State.Payload.GetProperty("exit")));
        var ss = c.State.Payload.GetProperty("stack_frame").GetProperty("ss").GetInt32();
        return (ss * 16 + (int)(entry[6] & 0xFFFF), (int)((exit[6] & 0xFFFF) - (entry[6] & 0xFFFF)));
    }

    /// <summary>The general registers as the bundles list them: index 6 is BP (the argument cursor), index 7 SP.</summary>
    private static uint[] Registers(System.Text.Json.JsonElement side) => [.. side.GetProperty("cpu").GetProperty("general_u32").EnumerateArray().Select(v => v.GetUInt32())];

    // orig: sub_1F9F8 exe 0x14DF8 (%H) and sub_1FA07 exe 0x14E07 (%V): the word at SS:BP becomes the text context's x (+2) or y (+4); BP moves on by 2
    private static string? Cursor(PresentationEntryCase c, Projection p, bool x)
    {
        var context = Context(c);
        var (at, advance) = ArgumentCursor(c);
        var word = (short)c.Entry.Integer(at, 2, true, "the argument word");
        var engine = Engine();
        engine.Context = new TextContext { X = (short)c.Entry.Integer(context + 2, 2, true, "x"), Y = (short)c.Entry.Integer(context + 4, 2, true, "y") };
        var arguments = new FormatArguments(word, (ushort)0x5A5A);
        engine.FormatText(2, [(byte)'%', (byte)(x ? 'H' : 'V')], arguments);
        p.Word("the text context x", context + 2, engine.Context.X);
        p.Word("the text context y", context + 4, engine.Context.Y);
        // the next word the C# would read is the sentinel exactly when it consumed the one argument
        return Returned("the argument bytes consumed", advance, arguments.Word() == 0x5A5A ? 2 : 0);
    }

    // orig: sub_1FA27 exe 0x14E27 (%u, one word as an unsigned long), sub_1FA6E exe 0x14E6E (%D, two words, signed) and sub_1FA8E exe 0x14E8E (%U, two words, unsigned): the
    // number is converted in radix 10 into the buffer CS:11BC (linear 0x12ABC in this image), and each digit goes to the sink through the far pointer cs:1154, which in the text
    // modes appends it at the context's output pointer (+20) and terminates the text. The C# converts with .NET and appends; the digit buffer has no C# cell and is compared by value
    private static string? Number(PresentationEntryCase c, Projection p, string control, bool wide)
    {
        var context = Context(c);
        var (at, advance) = ArgumentCursor(c);
        var pointer = c.Entry.Integer(context + 20, 4, false, "the output pointer");
        var outAt = Far.Linear(pointer);
        var buffer = c.Entry.Read(outAt, 32, "the text buffer at the output pointer");
        var engine = Engine();
        engine.Context = new TextContext { Output = new TextPointer(buffer, 0) };
        object value = control switch
        {
            "%u" => (ushort)c.Entry.Integer(at, 2, false, "the argument word"),
            "%D" => (int)c.Entry.Integer(at, 4, true, "the argument long"),
            _ => (uint)c.Entry.Integer(at, 4, false, "the argument long"),
        };
        var arguments = new FormatArguments(value, (ushort)0x5A5A);
        engine.FormatText(2, [(byte)'%', (byte)control[1]], arguments);
        var written = engine.Context.Output.Offset;
        var digits = buffer.AsSpan(0, written).ToArray();
        p.Cell("the text buffer at the output pointer", outAt, buffer[..(written + 1)]);
        p.Word("the output pointer offset", context + 20, (int)(pointer & 0xFFFF) + written);
        p.Cell("the digit buffer CS:11BC", 0x12ABC, [.. digits, 0]);
        return Returned("the argument bytes consumed", advance, arguments.Word() == 0x5A5A ? (wide ? 4 : 2) : 0);
    }
}
