using DarkSun.Content.Graphics;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the Presentation functions: the formatter's %c handler sub_1F9CC exe 0x14DCC and %C handler sub_1FA16 exe 0x14E16. As in batches 14 and 15
/// the handlers are entered with BP at the argument words (SS:BP), and the C# runs the same single control through <see cref="TextEngine.FormatText"/> in text mode 2 (the mode that
/// continues the context's output pointer). The text context is the record at linear 0x556C7 (font +6, output pointer +20).
/// </summary>
public sealed class PresentationBatches1617ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private const int ContextAt = 0x556C7;

    private delegate string? Handler(PresentationEntryCase c, Projection p);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0x14DCC] = Character,
        [0x14E16] = Colour,
    };

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "Presentation" && f.Batch == "cr17-entry-batch16" && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesBatch16sTwoPresentationFunctionsWithFourStatesEach()
    {
        var functions = Index.Functions.Where(f => f.Subsystem == "Presentation" && f.Batch == "cr17-entry-batch16").ToList();
        Assert.Equal([0x14DCC, 0x14E16], functions.Select(f => f.FileOffset));
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void ABatch16FormatHandlerCallReplaysToTheOriginalsExitState(string function, string id)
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
        var difference = Handlers[state.FileOffset](new PresentationEntryCase(state), projection) ?? projection.Compare(state);
        return (projection, difference);
    }

    [Fact]
    public void AWrongOutputCursorOrColourMapEntryIsReportedAsADifference()
    {
        var (character, missing) = Index.Open("sub_1F9CC", "b16-f014dcc-state00");
        var (colour, _) = Index.Open("sub_1FA16", "b16-f014e16-state00");
        if (character is null || colour is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        var bytes = (byte[])character.Exit.Bytes.Clone();
        bytes[ContextAt + 20]++;
        Assert.Contains("differs", Run(character.With(exit: character.Exit.WithBytes(bytes))).Difference);
        var fontAt = Far.Linear(colour.Entry.Integer(ContextAt + 6, 4, false, "the font pointer"));
        var (_, from, _) = Arguments(new PresentationEntryCase(colour));
        bytes = (byte[])colour.Exit.Bytes.Clone();
        bytes[fontAt + 8 + from]++;
        Assert.Contains("differs", Run(colour.With(exit: colour.Exit.WithBytes(bytes))).Difference);
    }

    private static TextEngine Engine()
    {
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        return new TextEngine(surfaces, new SurfaceCanvases(surfaces));
    }

    private static string? Returned(string what, long expected, long actual) =>
        expected == actual ? null : $"{what}: the C# returns {actual:X}, the original {expected:X}";

    private static uint[] Registers(System.Text.Json.JsonElement side) => [.. side.GetProperty("cpu").GetProperty("general_u32").EnumerateArray().Select(v => v.GetUInt32())];

    /// <summary>The linear address of the words the handler reads (SS:BP) and how far it moved BP.</summary>
    private static (int Linear, int Advance) ArgumentCursor(PresentationEntryCase c)
    {
        var (entry, exit) = (Registers(c.State.Payload.GetProperty("entry")), Registers(c.State.Payload.GetProperty("exit")));
        var ss = c.State.Payload.GetProperty("stack_frame").GetProperty("ss").GetInt32();
        return (ss * 16 + (int)(entry[6] & 0xFFFF), (int)((exit[6] & 0xFFFF) - (entry[6] & 0xFFFF)));
    }

    private static (int Advance, int From, int To) Arguments(PresentationEntryCase c)
    {
        var (at, advance) = ArgumentCursor(c);
        return (advance, (int)c.Entry.Integer(at, 2, false, "the colour argument"), (int)c.Entry.Integer(at + 2, 2, false, "the new colour argument"));
    }

    // orig: sub_1F9CC exe 0x14DCC (%c, TextEngine.FormatCharacter): the word at SS:BP, whole, goes to the sink DS:1154 (the text-mode append: the low byte at the output pointer,
    // a zero after it, the pointer one on); BP moves on by 2
    private static string? Character(PresentationEntryCase c, Projection p)
    {
        var (at, advance) = ArgumentCursor(c);
        var word = (ushort)c.Entry.Integer(at, 2, false, "the argument word");
        var pointer = c.Entry.Integer(ContextAt + 20, 4, false, "the output pointer");
        var outAt = Far.Linear(pointer);
        var buffer = c.Entry.Read(outAt, 2, "the text buffer at the output pointer");
        var engine = Engine();
        engine.Context = new TextContext { Output = new TextPointer(buffer, 0) };
        var arguments = new FormatArguments(word, (ushort)0x5A5A);
        engine.FormatText(2, [(byte)'%', (byte)'c'], arguments);
        var written = engine.Context.Output.Offset;
        p.Cell("the text buffer at the output pointer", outAt, buffer[..(written + 1)]);
        p.Word("the output pointer offset", ContextAt + 20, (int)(pointer & 0xFFFF) + written);
        return Returned("the argument bytes consumed", advance, arguments.Word() == 0x5A5A ? 2 : 0);
    }

    // orig: sub_1FA16 exe 0x14E16 (%C, TextEngine.FormatColour -> Font.Remap, gfx_remap_font_color exe 0x14556): the two words at SS:BP (a colour and the colour it becomes) edit the
    // active font's colour map (font +8) and its remap count (font +6); BP moves on by 4
    private static string? Colour(PresentationEntryCase c, Projection p)
    {
        var (advance, from, to) = Arguments(c);
        // gfx_remap_font_color first copies the active text context (the far pointer cs:1052 = linear 0x12952) into its cache record cs:1056 (13 words, linear 0x12956) and works
        // through the cache's font pointer (+6); the C# has no cache, so the cache record is compared as the active context's bytes the C# leaves unchanged
        var activeAt = Far.Linear(c.Entry.Integer(0x12952, 4, false, "the active text context pointer cs:1052"));
        p.Cell("the text-context cache cs:1056", 0x12956, c.Entry.Read(activeAt, 26, "the active text context"));
        var fontAt = c.Cells.Pointer(activeAt + 6, "the font pointer in the text context");
        var map = c.Entry.Read(fontAt + 8, Font.ColorMapSize, "the font colour map");
        var count = (int)c.Entry.Integer(fontAt + 6, 2, false, "the font remap count");
        var engine = Engine();
        engine.Context = new TextContext { Font = new Font(0, 0, count, map, []) };
        var arguments = new FormatArguments((ushort)from, (ushort)to, (ushort)0x5A5A);
        engine.FormatText(2, [(byte)'%', (byte)'C'], arguments);
        var font = engine.Context.Font!;
        p.Cell("the font colour map", fontAt + 8, font.ColorMap);
        p.Word("the font remap count", fontAt + 6, font.RemapCount);
        return Returned("the argument bytes consumed", advance, arguments.Word() == 0x5A5A ? 4 : 0);
    }
}
