using System.Text;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the 59 original calls (63 less the four withdrawn ability rows, below) of <c>oracle/contracts/unverified/sheet-io.json</c> (12 functions: the word list constructor and the eleven party-sheet drawing
/// entries, the two class-line entries each with its far-to-near thunk) against the C# ports. The character and combat records are built from the case's numeric
/// profile (race, gender, alignment, class ids and levels, hit and psionic points, armour class, abilities). Each drawing runs against a recording canvas
/// whose text colour (52) and shade colour (17) are the ones the original window had; the canvas calls are compared one by one: the position, the format
/// string (length and SHA-256 of its bytes, read from the player's executable), and every argument, a number by value and a text by length and SHA-256. The
/// hashes are computed from the player's files at test time; no game text is stored. The thunks are the original's far-to-near forwarders; the C# has one entry
/// for each pair, and both are replayed through it. The cases need the player's DSUN.EXE and RESOURCE.GFF (the interface font centres the points);
/// without them they are reported NOT REPLAYABLE. The four ability-row calls (ability-rows-0..3) are WITHDRAWN by <c>unverified/ability-erratum.json</c>: sub_6EBB8 takes no
/// arguments and draws from the globals DS:119C/11A0/11A4, which these calls did not bind, so they never verified the ability profile. They are listed as NOT REPLAYABLE
/// (withdrawn), not counted as replayed or equal; their replacement is <see cref="VerificationFollowupReplayTests"/> (verification-followup.json ability-global-0..3).
/// </summary>
public sealed class SheetIoReplayTests(ITestOutputHelper output)
{
    private sealed record Call(int X, int Y, string Format, object[] Arguments);

    private sealed class RecordingCanvas(Font font) : IWindowCanvas
    {
        public List<Call> Calls { get; } = [];

        public int Left => 0;

        public int Top => 0;

        public GuiControls Controls { get; } = new([]);

        public GuiColors Colors { get; } = new();

        public int TextColor => 52;

        public int ShadeColor => 17;

        public (int X, int Y) PointerPosition() => (0, 0);

        public void SetMode(int mode) => throw new NotSupportedException();

        public void FillRectangle(int left, int top, int right, int bottom, int color) => throw new NotSupportedException();

        public void FormatText(int x, int y, string format, params object[] arguments) => Calls.Add(new Call(x, y, format, arguments));

        public int TextWidth(string text) => font.TextWidth([.. Encoding.Latin1.GetBytes(text), (byte)0]);

        public void Present(int left, int top, int right, int bottom) => throw new NotSupportedException();

        public void Redraw() => throw new NotSupportedException();

        public void SetControlText(int control, string text) => throw new NotSupportedException();

        public void SetTextBox(int control, string text) => throw new NotSupportedException();

        public void Refresh() => throw new NotSupportedException();
    }

    private static string Id(JsonElement c) => OriginalCasePacket.Id(c);

    private static string Sha(string text) => OriginalCasePacket.Hash(Encoding.Latin1.GetBytes(text));

    private static void Put(byte[] record, int at, int width, long value)
    {
        for (var i = 0; i < width; i++)
        {
            record[at + i] = (byte)(value >> (8 * i));
        }
    }

    /// <summary>The 71-byte character record of the profile: race +24, gender +25, alignment +26, class ids +33..+35, levels +36..+38, maximum points +8 and +12.</summary>
    private static byte[] Character(JsonElement profile)
    {
        var record = new byte[71];
        Put(record, 8, 2, profile.GetProperty("base_hit_points").GetInt64());
        Put(record, 12, 2, profile.GetProperty("base_psionic_points").GetInt64());
        Put(record, 24, 1, profile.GetProperty("race").GetInt64());
        Put(record, 25, 1, profile.GetProperty("gender").GetInt64());
        Put(record, 26, 1, profile.GetProperty("alignment").GetInt64());
        for (var i = 0; i < 3; i++)
        {
            Put(record, 33 + i, 1, profile.GetProperty("class_ids")[i].GetInt64());
            Put(record, 36 + i, 1, profile.GetProperty("class_levels")[i].GetInt64());
        }
        return record;
    }

    /// <summary>The 58-byte combat record of the profile: hit points +0, psionic points +2, armour class +26, the abilities +34..+39.</summary>
    private static byte[] Combat(JsonElement profile)
    {
        var record = new byte[58];
        Put(record, 0, 2, profile.GetProperty("hit_points").GetInt64());
        Put(record, 2, 2, profile.GetProperty("psionic_points").GetInt64());
        Put(record, 26, 1, profile.GetProperty("armour_class").GetInt64());
        for (var i = 0; i < 6; i++)
        {
            Put(record, 34 + i, 1, profile.GetProperty("abilities")[i].GetInt64());
        }
        return record;
    }

    private static string CompareCall(JsonElement expected, Call actual)
    {
        var problems = new List<string>();
        void Add(string problem)
        {
            if (problem.Length > 0)
            {
                problems.Add(problem);
            }
        }
        Add(OriginalCasePacket.Check("x", expected.GetProperty("x").GetInt64(), actual.X));
        Add(OriginalCasePacket.Check("y", expected.GetProperty("y").GetInt64(), actual.Y));
        var format = expected.GetProperty("format");
        Add(OriginalCasePacket.Check("format length", format.GetProperty("length").GetInt64(), actual.Format.Length));
        Add(OriginalCasePacket.Check("format sha256", format.GetProperty("sha256").GetString()!, Sha(actual.Format)));
        var arguments = expected.GetProperty("arguments").EnumerateArray().ToArray();
        Add(OriginalCasePacket.Check("argument count", arguments.Length, actual.Arguments.Length));
        for (var i = 0; i < Math.Min(arguments.Length, actual.Arguments.Length); i++)
        {
            var (argument, value) = (arguments[i], actual.Arguments[i]);
            if (argument.GetProperty("type").GetString() == "text")
            {
                if (value is not string text)
                {
                    problems.Add($"argument {i}: original text, C# {value.GetType().Name}");
                    continue;
                }
                Add(OriginalCasePacket.Check($"argument {i} length", argument.GetProperty("length").GetInt64(), text.Length));
                Add(OriginalCasePacket.Check($"argument {i} sha256", argument.GetProperty("sha256").GetString()!, Sha(text)));
            }
            else
            {
                // a 16-bit word on the original's stack: a signed value
                Add(OriginalCasePacket.Check($"argument {i}", argument.GetProperty("value").GetInt64(), value is string ? long.MinValue : (short)Convert.ToInt64(value)));
            }
        }
        return string.Join("; ", problems);
    }

    /// <summary>The input profiles the erratum withdraws (sheet-io.json's four ability rows).</summary>
    private static HashSet<string> WithdrawnProfiles()
    {
        var path = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "unverified", "ability-erratum.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal("sheet-io.json", document.RootElement.GetProperty("packet").GetString());
        return [.. document.RootElement.GetProperty("withdrawn_input_profiles").EnumerateArray().Select(e => e.GetString()!)];
    }

    [Fact]
    public void ThePartySheetDrawingsReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "sheet-io.json");
        Font? font = null;
        if (packet.Exe is not null && packet.Game is not null && File.Exists(Path.Combine(packet.Game, "RESOURCE.GFF")))
        {
            font = Font.Read(GffArchive.Parse(File.ReadAllBytes(Path.Combine(packet.Game, "RESOURCE.GFF"))).ReadChunk(Font.FontType, Font.UiFontId)!);
        }
        var withdrawn = WithdrawnProfiles();
        foreach (var c in packet.Cases.Where(c => c.GetProperty("file_offset").GetInt32() != 0x3139F))
        {
            if (withdrawn.Contains(Id(c)))
            {
                packet.NotReplayable(Id(c), "WITHDRAWN by ability-erratum.json (the call ignored its claimed combat inputs); replaced by VerificationFollowupReplayTests ability-global-*");
                continue;
            }
            if (font is null || packet.Exe is null)
            {
                packet.NotReplayable(Id(c), "needs the player's DSUN.EXE and RESOURCE.GFF");
                continue;
            }
            var data = PartsData.FromExecutable(packet.Exe);
            var inputs = c.GetProperty("inputs");
            var (character, combat) = (Character(inputs.GetProperty("character")), Combat(inputs.GetProperty("combat")));
            var (x, y) = ((int)inputs.GetProperty("x").GetInt64(), (int)inputs.GetProperty("y").GetInt64());
            var canvas = new RecordingCanvas(font);
            var classes = new SheetClasses(data) { Coloured = inputs.TryGetProperty("coloured_marker", out _) };
            switch (c.GetProperty("file_offset").GetInt32())
            {
                case 0x643F5 or 0x64C37:
                    classes.Names(canvas, character, x, y);
                    break;
                case 0x64417 or 0x64C51:
                    classes.Levels(canvas, character, x, y);
                    break;
                case 0x64B57:
                    new SheetNames(data).GenderAndRace(canvas, character, x, y);
                    break;
                case 0x64BF8:
                    new SheetNames(data).Alignment(canvas, character, x, y);
                    break;
                case 0x64C6B:
                    // the transparent colour word DS:1A58 is 0xFF while a sheet is open (the arguments of every recorded call carry it)
                    new SheetNumbers(data).HitPoints(canvas, character, combat, x, y, 0xFF);
                    break;
                case 0x64CED:
                    new SheetNumbers(data).PsionicPoints(canvas, character, combat, x, y, 0xFF);
                    break;
                case 0x64D70:
                    new SheetNumbers(data).ArmourClass(canvas, (sbyte)combat[26], x, y);
                    break;
                case 0x6511F:
                    new SheetNames(data).AbilityLabels(canvas, x, y);
                    break;
                default:
                    throw new InvalidDataException(Id(c));
            }
            var expected = c.GetProperty("canvas_calls").EnumerateArray().ToArray();
            var problems = new List<string> { OriginalCasePacket.Check("canvas call count", expected.Length, canvas.Calls.Count) };
            for (var i = 0; i < Math.Min(expected.Length, canvas.Calls.Count); i++)
            {
                var problem = CompareCall(expected[i], canvas.Calls[i]);
                problems.Add(problem.Length == 0 ? "" : $"call {i}: {problem}");
            }
            packet.Compared(Id(c), [.. problems]);
        }
        packet.Finish();
    }

    [Fact]
    public void TheWordListConstructorReplays()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "sheet-io.json");
        foreach (var c in packet.CasesAt(0x3139F))
        {
            var result = WordList.Create(out var list, (int)c.GetProperty("inputs").GetProperty("requested_capacity").GetInt64());
            var after = c.GetProperty("after");
            var header = OriginalCasePacket.Numbers(after.GetProperty("header"));
            packet.Compared(Id(c), OriginalCasePacket.Check("return", OriginalCasePacket.Returned(c), result),
                list is null ? "the list was not allocated" : OriginalCasePacket.Check("header (capacity, count, first value)", header, [list.Capacity, list.Count, list[0]]));
        }
        packet.Finish();
    }
}
