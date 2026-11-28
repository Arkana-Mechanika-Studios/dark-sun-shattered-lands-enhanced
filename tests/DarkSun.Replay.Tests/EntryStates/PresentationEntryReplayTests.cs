using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the Presentation functions: the display exchange sub_3F3B7 exe 0x347B7 (its inactive return), the text width sub_295F1 exe 0x1E9F1,
/// the display hold release sub_284FD exe 0x1D8FD and the formatted clipped text sub_3F0C4 exe 0x344C4. Each captured call is loaded into the C# from typed cells
/// (<see cref="PresentationEntryCase"/>), run through the ported method, and compared with the original's exit state (the returned value, every cell the C# holds, and the
/// original's call list against the surface calls the C# makes). The surfaces' pixels are VGA memory, which the bundles do not observe; no state compares pixels.
/// </summary>
public sealed class PresentationEntryReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private delegate string? Handler(PresentationEntryCase c, Projection p);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0x347B7] = Exchange,
        [0x1E9F1] = TextWidth,
        [0x1D8FD] = HoldRelease,
        [0x344C4] = FormatText,
    };

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "Presentation" && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheFourPresentationFunctionsOfBatchesElevenAndTwelve()
    {
        var functions = Index.Functions.Where(f => f.Subsystem == "Presentation" && f.Batch is "cr17-entry-batch11" or "cr17-entry-batch12").ToList();
        Assert.Equal([0x347B7, 0x1E9F1, 0x1D8FD, 0x344C4], functions.Select(f => f.FileOffset));
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void APresentationCallReplaysToTheOriginalsExitState(string function, string id)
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
    public void AWrongFontColourOrReturnedWidthIsReportedAsADifference()
    {
        var (colours, missing) = Index.Open("sub_3F0C4", "b120-f0344c4-state04");
        var (widths, _) = Index.Open("sub_295F1", "b12-f01e9f1-state00");
        if (colours is null || widths is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        // the original's exit has the colour entry the %C escape set (character 0xFE, the byte font + 8 + 0xFE) one off
        var font = new PresentationEntryCase(colours).FontResource().At;
        var bytes = (byte[])colours.Exit.Bytes.Clone();
        bytes[font + 8 + 0xFE]++;
        Assert.Contains("font colour map", Run(colours.With(exit: colours.Exit.WithBytes(bytes))).Difference);
        // and the width the original returned one off
        var text = new System.Text.RegularExpressions.Regex("\"eax\":([0-9]+)").Replace(widths.Payload.GetRawText(), m => "\"eax\":" + (long.Parse(m.Groups[1].Value) + 1), 1);
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        var wrong = new EntryState { Function = widths.Function, FileOffset = widths.FileOffset, Id = widths.Id, Entry = widths.Entry, Exit = widths.Exit, Payload = doc.RootElement.Clone() };
        Assert.Contains("the text width", Run(wrong).Difference);
    }

    [Fact]
    public void AnExchangeThatWouldRunIsNotTheInactiveReturn()
    {
        var (state, missing) = Index.Open("sub_3F3B7", "b11-f0347b7-state00");
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        // with the redraw word set, the pages apart and the exchange enabled the exchange does run: the flip is made, so the inactive-return replay would report it
        var bytes = (byte[])state.Entry.Bytes.Clone();
        bytes[WorldRam.Ds(0x38D2)] = 1;
        bytes[WorldRam.Ds(0x3CD0)] = 0;
        bytes[WorldRam.Ds(0x3CD2)] = 1;
        bytes[WorldRam.Ds(0x3CD4)] = 1;
        Assert.Contains("the exchange ran", Run(state.With(entry: state.Entry.WithBytes(bytes))).Difference);
    }

    private static string? Returned(string what, long expected, long actual) =>
        expected == actual ? null : $"{what}: the C# returns {actual:X}, the original {expected:X}";

    // orig: sub_3F3B7 exe 0x347B7 (DisplayExchange.Present): every captured call returns at the first test (the redraw word DS:38D2 is 0), reading only that word and the
    // compiler's stack-limit word DS:009C (which the C# does not model); no cell is written and the host's flip and the surface calls are not made
    private static string? Exchange(PresentationEntryCase c, Projection p)
    {
        var rig = new NoCallRig();
        var cursor = c.Cursor(rig);
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        var context = new DrawContext(surfaces);
        var flips = 0;
        var exchange = new DisplayExchange<string>(context, cursor, new GuiEboxHighlight(rig, cursor), new SurfacePageCopy(surfaces, new SurfaceCanvases(surfaces)), () => flips++)
        {
            Enabled = c.Signed(0x3CD4),
        };
        exchange.Present();
        p.Word("the redraw word DS:38D2", PresentationEntryCase.Ds(0x38D2), cursor.RedrawPending);
        return flips != 0 || rig.Calls.Count != 0 ? $"the exchange ran: {flips} flips, calls [{string.Join("; ", rig.Calls)}]" : null;
    }

    // orig: sub_295F1 exe 0x1E9F1 (InterfacePanels.TextWidth): (text far) the sum of the glyph widths of the text through the active font; the font is the far pointer cs:1052
    // (linear 0x556CD) to the FONT resource, whose offset table at +0x108 and glyph widths the original reads word by word
    private static string? TextWidth(PresentationEntryCase c, Projection p)
    {
        var fontPointer = c.Cells.Pointer(0x556CD, "the font pointer cs:1052");
        // the resource as it lies in its segment: the glyph lookup is unchecked (Font.Lookup reads the image words), so the typed reader's glyph list is not needed
        var font = new Font(0, 0, 0, [], []) { Image = c.Entry.Read(fontPointer, 0x10000 - (fontPointer & 0xF), "the font resource") };
        var text = c.Text(Far.Linear((long)c.Cells.Argument(0, far: true) | (long)c.Cells.Argument(1, far: true) << 16), "the text");
        return Returned("the text width", c.ReturnedWord, InterfacePanels.TextWidth(font, [.. text, 0]));
    }

    // orig: sub_284FD exe 0x1D8FD (DisplayHold.Release): (force) far; the hold counter DS:0BB8 is cleared for a nonzero force, decremented when positive, and at zero the redraw
    // and enable words DS:38D2 / DS:3CD4 are set and the exchange runs. Every captured call holds a positive count (3 or 2), so the exchange is not reached
    private static string? HoldRelease(PresentationEntryCase c, Projection p)
    {
        var rig = new NoCallRig();
        var cursor = c.Cursor(rig);
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        var context = new DrawContext(surfaces);
        var flips = 0;
        var exchange = new DisplayExchange<string>(context, cursor, new GuiEboxHighlight(rig, cursor), new SurfacePageCopy(surfaces, new SurfaceCanvases(surfaces)), () => flips++)
        {
            Enabled = c.Signed(0x3CD4),
        };
        var hold = new DisplayHold<string>(cursor, exchange) { Count = c.Signed(0xBB8) };
        hold.Release((short)c.Cells.Argument(0, far: true));
        p.Word("the display hold DS:0BB8", PresentationEntryCase.Ds(0xBB8), hold.Count);
        p.Word("the redraw word DS:38D2", PresentationEntryCase.Ds(0x38D2), cursor.RedrawPending);
        p.Word("the enable word DS:3CD4", PresentationEntryCase.Ds(0x3CD4), exchange.Enabled);
        return flips != 0 || rig.Calls.Count != 0 ? $"the exchange ran: {flips} flips, calls [{string.Join("; ", rig.Calls)}]" : null;
    }

    // orig: sub_3F0C4 exe 0x344C4 (ClippedText.Format): (x, y, format far, arguments...) the format is "%C%C%s": two colour sets (character, colour) and a text; the clip list DS:A2DE, the
    // origin DS:A370 / A372, the font pointer DS:A378 and the pending image DS:3CD2 are the context; it leaves the text cursor DS:A374 / A376, the glyph clip DS:A368 and the
    // font's colour map. The pixels it plots are VGA memory (not observed) and the dirty rectangle's calls must not be made (the original's call list has none)
    private static string? FormatText(PresentationEntryCase c, Projection p)
    {
        var (fontAt, fontBytes) = c.FontResource();
        var surfaces = new GraphicsSurfaces(0x100, 0x2000);
        foreach (ushort page in new ushort[] { 0, 1 })
        {
            surfaces.SetLeft(page, 0);
            surfaces.SetTop(page, 0);
            surfaces.SetRight(page, 319);
            surfaces.SetBottom(page, 199);
        }
        var canvases = new SurfaceCanvases(surfaces);
        canvases.Attach(0, new IndexedCanvas(320, 200));
        canvases.Attach(1, new IndexedCanvas(320, 200));
        var context = new DrawContext(surfaces);
        context.Initialise(new UiFont(fontBytes));
        context.SetPending(c.Signed(0x3CD2), 0, c.Signed(0xA2DC));
        context.SetOrigin(c.Signed(0xA372), c.Signed(0xA370));
        context.ClipRegion.Clear();
        GuiRegion.Copy(c.ClipRegion(), context.ClipRegion);
        var rig = new NoCallRig();
        var cursor = c.Cursor(rig);
        var text = new ClippedText<string>(context, new SurfacePainter(surfaces, canvases), new DisplayDirtyRegion<string>(cursor, rig));

        var (x, y) = ((short)c.Cells.Argument(0, far: true), (short)c.Cells.Argument(1, far: true));
        var format = c.Text(Far.Linear((long)c.Cells.Argument(2, far: true) | (long)c.Cells.Argument(3, far: true) << 16), "the format");
        var arguments = new List<object>();
        var word = 4;
        for (var at = 0; at < format.Length; at++)
        {
            if (format[at] != (byte)'%' || at + 1 >= format.Length)
            {
                continue;
            }
            switch (format[++at])
            {
                case (byte)'C':
                    arguments.Add((short)c.Cells.Argument(word++, far: true));
                    arguments.Add((short)c.Cells.Argument(word++, far: true));
                    break;
                case (byte)'c':
                    arguments.Add((short)c.Cells.Argument(word++, far: true));
                    break;
                case (byte)'s':
                    arguments.Add(c.Text(Far.Linear((long)c.Cells.Argument(word, far: true) | (long)c.Cells.Argument(word + 1, far: true) << 16), "a %s text"));
                    word += 2;
                    break;
                default:
                    return $"the format has the escape %{(char)format[at]}, which this replay does not feed";
            }
        }
        text.Format(x, y, format, [.. arguments]);

        p.Word("the text cursor row DS:A374", PresentationEntryCase.Ds(0xA374), context.TextY);
        p.Word("the text cursor column DS:A376", PresentationEntryCase.Ds(0xA376), context.TextX);
        p.Cell("the glyph clip DS:A368", PresentationEntryCase.Ds(0xA368), PresentationEntryCase.RectangleBytes(context.GlyphClip));
        p.Cell("the font colour map", fontAt + 8, fontBytes.AsSpan(8, 256).ToArray());
        return rig.Calls.Count != 0 ? $"the C# reported a dirty rectangle the original did not: [{string.Join("; ", rig.Calls)}]" : null;
    }
}
