using System.Text;
using System.Text.Json;
using DarkSun.Core.Cinematics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the returned calls of <c>oracle/contracts/unverified/verification-followup.json</c> that concern the front end and the cinematics:
/// the ability rows (<c>ability-global-0..3</c>, exe 0x65168: no arguments, drawn from the globals DS:119C/11A0/11A4 and the position DS:0F62/0F64; they replace the four
/// withdrawn sheet-io.json rows, <c>unverified/ability-erratum.json</c>), the control rectangle getter (<c>afpm-stored-corners-disagree</c>, exe 0x304F1: the four stored words are
/// copied, not derived from the dimensions), and the keyboard-release and palette-pump wrappers with flag 1 (<c>keyboard-flag-one-real-call</c>, <c>palette-flag-one-real-call</c>,
/// exe 0x92959 and 0x92970: a signed 16-bit flag word tested for exactly 1). The font rows of the packet (maximum width, text width, glyph width) are replayed by the font part's own class.
/// The drivers behind the two wrappers (the keyboard driver, exe 0x356CD, and the colour-cycle pump, exe 0x287FC) are the host's; the packet records their native state change
/// (the driver's enabled flag, the cycle-record hash), which the C# cannot compare: it compares the wrapper flag and the host calls. The ability rows need the player's DSUN.EXE
/// (the format strings are read from it); without it they are reported NOT REPLAYABLE.
/// </summary>
public sealed class VerificationFollowupReplayTests(ITestOutputHelper output)
{
    private const string Packet = "verification-followup.json";

    private sealed class RecordingCanvas : IWindowCanvas
    {
        public List<(int X, int Y, string Format, object[] Arguments)> Calls { get; } = [];

        public int Left => 0;

        public int Top => 0;

        public GuiControls Controls { get; } = new([]);

        public GuiColors Colors { get; } = new();

        public int TextColor => 52;

        public int ShadeColor => 17;

        public (int X, int Y) PointerPosition() => (0, 0);

        public void SetMode(int mode) => throw new NotSupportedException();

        public void FillRectangle(int left, int top, int right, int bottom, int color) => throw new NotSupportedException();

        public void FormatText(int x, int y, string format, params object[] arguments) => Calls.Add((x, y, format, arguments));

        public int TextWidth(string text) => throw new NotSupportedException();

        public void Present(int left, int top, int right, int bottom) => throw new NotSupportedException();

        public void Redraw() => throw new NotSupportedException();

        public void SetControlText(int control, string text) => throw new NotSupportedException();

        public void SetTextBox(int control, string text) => throw new NotSupportedException();

        public void Refresh() => throw new NotSupportedException();
    }

    private static string Id(JsonElement c) => OriginalCasePacket.Id(c);

    private static string Sha(string text) => OriginalCasePacket.Hash(Encoding.Latin1.GetBytes(text));

    [Fact]
    public void TheAbilityRowsReplayFromTheTrueGlobals()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", Packet);
        foreach (var c in packet.CasesAt(414056))
        {
            if (packet.Exe is null)
            {
                packet.NotReplayable(Id(c), "needs the player's DSUN.EXE");
                continue;
            }
            // the combat record DS:11A0 points at: the six ability bytes at +34..+39 (the rest is not read)
            var combat = new byte[58];
            var abilities = OriginalCasePacket.Numbers(c.GetProperty("inputs").GetProperty("abilities"));
            for (var i = 0; i < 6; i++)
            {
                combat[34 + i] = (byte)abilities[i];
            }
            var position = OriginalCasePacket.Numbers(c.GetProperty("before").GetProperty("position"));
            var canvas = new RecordingCanvas();
            var restored = 0;
            new SheetNumbers(PartsData.FromExecutable(packet.Exe)).AbilityRows(canvas, combat, () => restored++, (int)position[0], (int)position[1]);
            var expected = c.GetProperty("calls").EnumerateArray().ToArray();
            var problems = new List<string>
            {
                OriginalCasePacket.Check("canvas call count", expected.Length, canvas.Calls.Count),
                OriginalCasePacket.Check("page restores", 1, restored),
                OriginalCasePacket.Check("combat bytes after", OriginalCasePacket.Numbers(c.GetProperty("after").GetProperty("combat_ability_bytes")), combat[34..40].Select(b => (long)b)),
            };
            for (var i = 0; i < Math.Min(expected.Length, canvas.Calls.Count); i++)
            {
                var (e, a) = (expected[i], canvas.Calls[i]);
                var call = new List<string>
                {
                    OriginalCasePacket.Check("x", e.GetProperty("x").GetInt64(), a.X),
                    OriginalCasePacket.Check("y", e.GetProperty("y").GetInt64(), a.Y),
                    OriginalCasePacket.Check("format length", e.GetProperty("format").GetProperty("length").GetInt64(), a.Format.Length),
                    OriginalCasePacket.Check("format sha256", e.GetProperty("format").GetProperty("sha256").GetString()!, Sha(a.Format)),
                };
                var words = OriginalCasePacket.Numbers(e.GetProperty("argument_words"));
                call.Add(OriginalCasePacket.Check("argument count", words.Length + 1, a.Arguments.Length));
                if (a.Arguments.Length == words.Length + 1)
                {
                    call.Add(OriginalCasePacket.Check("argument words", words, a.Arguments.Take(words.Length).Select(v => (long)(short)Convert.ToInt64(v))));
                    var text = (string)a.Arguments[^1];
                    call.Add(OriginalCasePacket.Check("text length", e.GetProperty("text").GetProperty("length").GetInt64(), text.Length));
                    call.Add(OriginalCasePacket.Check("text sha256", e.GetProperty("text").GetProperty("sha256").GetString()!, Sha(text)));
                }
                var joined = string.Join("; ", call.Where(p => p.Length > 0));
                problems.Add(joined.Length == 0 ? "" : $"call {i}: {joined}");
            }
            packet.Compared(Id(c), [.. problems]);
        }
        packet.Finish();
    }

    [Fact]
    public void TheControlRectangleCopiesTheStoredWords()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", Packet);
        foreach (var c in packet.CasesAt(197873))
        {
            var inputs = c.GetProperty("inputs");
            var stored = OriginalCasePacket.Numbers(inputs.GetProperty("stored_corners"));
            var (width, height) = ((int)inputs.GetProperty("width").GetInt64(), (int)inputs.GetProperty("height").GetInt64());
            var window = new GuiControls([new GuiControlRecord("APFM", 42, (int)stored[0], (int)stored[1], width, height,
                StoredRectangle: new GuiRectangle((int)stored[0], (int)stored[1], (int)stored[2], (int)stored[3]))]);
            var result = window.GetRectangle(42, out var rectangle);
            var after = c.GetProperty("after");
            var problems = new List<string>
            {
                OriginalCasePacket.Check("return", OriginalCasePacket.Returned(c), result),
                OriginalCasePacket.Check("output", OriginalCasePacket.Numbers(after.GetProperty("output")), [rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom]),
                OriginalCasePacket.Check("dimensions", OriginalCasePacket.Numbers(after.GetProperty("dimensions")), [window.All[0].Width, window.All[0].Height]),
                // the case is only a test when the corners derived from the dimensions are not the stored ones
                OriginalCasePacket.Check("derived corners differ from the stored ones", 1, OriginalCasePacket.Numbers(inputs.GetProperty("derived_corners")).SequenceEqual(stored) ? 0 : 1),
            };
            packet.Compared(Id(c), [.. problems]);
        }
        packet.Finish();
    }

    [Fact]
    public void TheFlagWrappersWithFlagOneReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", Packet);
        foreach (var c in packet.CasesAt(600409))
        {
            var (state, host) = (new MovieState { InputClaimWord = (short)c.GetProperty("before").GetProperty("flag").GetInt64() }, new CinematicsControlReplayTests.Host());
            new Movie(state, host).ReleaseInput();
            // the driver's own enabled flag (1 -> 0) is the host's: the wrapper's word is the C# state, and the release asks the host for nothing (SDL input has no delivery flag)
            packet.Compared(Id(c), OriginalCasePacket.Check("wrapper flag", c.GetProperty("after").GetProperty("flag").GetInt64(), state.InputClaimWord),
                host.Calls.Count == 0 ? "" : $"host calls [{string.Join(",", host.Calls)}]");
        }
        foreach (var c in packet.CasesAt(600432))
        {
            var (state, host) = (new MovieState { ColorCycleWord = (short)c.GetProperty("before").GetProperty("flag").GetInt64() }, new CinematicsControlReplayTests.Host());
            new Movie(state, host).PumpColorCycle();
            // the cycle records' hash change is the host pump's effect; the wrapper keeps its flag and calls the pump once
            packet.Compared(Id(c), OriginalCasePacket.Check("wrapper flag", c.GetProperty("after").GetProperty("flag").GetInt64(), state.ColorCycleWord),
                host.Calls.SequenceEqual([nameof(IMovieHost.PumpColorCycle)]) ? "" : $"host calls [{string.Join(",", host.Calls)}], expected one pump");
        }
        packet.Finish();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-1)]
    [InlineData(1)]
    public void OnlyTheWordOneReleasesAndPumps(int word)
    {
        // answer 10: the flag words are signed 16-bit and tested == 1; 2 and -1 take the guard (nothing happens), and the word is kept, not turned into a bool
        var (state, host) = (new MovieState { InputClaimWord = (short)word, ColorCycleWord = (short)word }, new CinematicsControlReplayTests.Host());
        var movie = new Movie(state, host);
        movie.ReleaseInput();
        movie.PumpColorCycle();
        Assert.Equal(word == 1 ? 0 : word, state.InputClaimWord);
        Assert.Equal(word, state.ColorCycleWord);
        Assert.Equal(word == 1 ? 1 : 0, host.Calls.Count(call => call == nameof(IMovieHost.PumpColorCycle)));
    }
}
