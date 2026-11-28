using System.Text.Json;
using DarkSun.Core.Cinematics;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the 55 original cases of <c>oracle/contracts/cinematics/control.json</c> (10 functions, the maintainers' notes (not published)): the script word lookup (exe 0x92A50), the nearest
/// divisor (0x92987), the signed clamp (0x907E3), the operand predicates (0x95278, 0x952A8), the colour-cycle start guards (0x952FB), the keyboard release and palette pump guards
/// (0x92959, 0x92970), the playback reset (0x927F2) and the palette load guard (0x9523C). The movie table and header are the diagnostic's synthetic numeric buffers; they are built
/// as the C# MovieState (the table is the script, DS:9D48 its length, DS:9D4C the script position, the first chunk entry the header) and every projected cell is compared after the call.
/// The original keeps its flags in signed words and tests them for exactly 1; MovieState keeps the words (InputClaimWord, ColorCycleWord), so the start states 2 and -1 replay too.
/// </summary>
public sealed class CinematicsControlReplayTests(ITestOutputHelper output)
{
    internal sealed class Host : IMovieHost
    {
        public List<string> Calls { get; } = [];
        private void Call(string name) => Calls.Add(name);

        public bool InstallInputQueue() { Call(nameof(InstallInputQueue)); return true; }
        public int NextInputEvent() { Call(nameof(NextInputEvent)); return 0; }
        public ushort RegisterTimer() { Call(nameof(RegisterTimer)); return 0; }
        public void SetTimerFrequency(ushort handle, int hertz) => Call(nameof(SetTimerFrequency));
        public void StartTimer(ushort handle) => Call(nameof(StartTimer));
        public bool ReadStream(uint resource, uint start, Span<byte> destination) { Call(nameof(ReadStream)); return false; }
        public byte[]? ReadPalette(int id) { Call(nameof(ReadPalette)); return null; }
        public void WritePalette(byte[] colours, int first, int count) => Call(nameof(WritePalette));
        public void DrawBitmap(int surface, int x, int y, int flags, byte[] bitmap, int frame) => Call(nameof(DrawBitmap));
        public void PumpColorCycle() => Call(nameof(PumpColorCycle));
        public void FlipPages() => Call(nameof(FlipPages));
        public void RemoveInputQueue() => Call(nameof(RemoveInputQueue));
        public void StopTimer(ushort handle) => Call(nameof(StopTimer));
        public void ReleaseTimer(ushort handle) => Call(nameof(ReleaseTimer));
        public byte[]? ReadScript(uint resource) { Call(nameof(ReadScript)); return null; }
        public byte[]? ReadStill(int id) { Call(nameof(ReadStill)); return null; }
        public (byte Red, byte Green, byte Blue) ReadPaletteEntry(int index) { Call(nameof(ReadPaletteEntry)); return default; }
        public void WritePaletteEntry(int index, byte red, byte green, byte blue) => Call(nameof(WritePaletteEntry));
        public void StartColorCycle(int slot, int first, int count, int rate) => Call(nameof(StartColorCycle));
        public void EnableColorCycle(int slot) => Call(nameof(EnableColorCycle));
        public void DisableColorCycle(int slot) => Call(nameof(DisableColorCycle));
        public void StopColorCycles() => Call(nameof(StopColorCycles));
        public void FadeSequence(int milliseconds, int mode) => Call(nameof(FadeSequence));
        public void AwaitTimer() => Call(nameof(AwaitTimer));
        public void FillSurface(int surface, int colour) => Call(nameof(FillSurface));
    }

    private static Dictionary<string, long> Cells(JsonElement e) =>
        e.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number).ToDictionary(p => p.Name, p => p.Value.GetInt64());

    // the play flag and the end-of-chunk flag are words in the original and bools here: an unchanged nonzero word (31, 43) is a set flag
    private sealed class Rig
    {
        public MovieState State { get; } = new();
        public Host Host { get; } = new();
        public Movie Movie { get; }

        public Rig(JsonElement before)
        {
            var cells = Cells(before);
            State.Script = [.. before.GetProperty("table").EnumerateArray().Select(e => (ushort)e.GetInt64())];
            State.ScriptLength = (uint)cells["limit"];
            State.ScriptPointer = (ushort)cells["cursor"];
            var header = OriginalCasePacket.Numbers(before.GetProperty("header_words"));
            State.Chunks = new ChunkTable();
            State.Chunks.Set(0, (ushort)header[0], (ushort)header[1]);
            State.InputClaimWord = (short)cells["keyboard"];
            State.ColorCycleWord = (short)cells["palette_active"];
            State.Ticks = (ushort)cells["movie_tick"];
            State.FrameNumber = (short)cells["auxiliary"];
            State.CurrentChunk = (short)cells["counter"];
            State.FirstFrame = (short)cells["step"];
            State.LastFrame = (short)cells["last_frame"];
            State.StreamOffset = (uint)cells["frame_position"];
            State.LoadedChunk = (short)cells["wait"];
            State.PlayFlag = cells["enabled"] != 0;
            State.EndOfChunk = cells["palette_auxiliary"] != 0;
            Movie = new Movie(State, Host);
        }

        public List<string> Compare(JsonElement after)
        {
            var cells = Cells(after);
            var problems = new List<string>
            {
                OriginalCasePacket.Check("table", OriginalCasePacket.Numbers(after.GetProperty("table")), State.Script!.Select(w => (long)w)),
                OriginalCasePacket.Check("limit", cells["limit"], State.ScriptLength),
                OriginalCasePacket.Check("cursor", cells["cursor"], State.ScriptPointer),
                OriginalCasePacket.Check("keyboard", cells["keyboard"], State.InputClaimWord),
                OriginalCasePacket.Check("palette_active", cells["palette_active"], State.ColorCycleWord),
                OriginalCasePacket.Check("movie_tick", cells["movie_tick"], State.Ticks),
                OriginalCasePacket.Check("auxiliary", cells["auxiliary"], State.FrameNumber),
                OriginalCasePacket.Check("counter", cells["counter"], State.CurrentChunk),
                OriginalCasePacket.Check("step", cells["step"], State.FirstFrame),
                OriginalCasePacket.Check("last_frame", cells["last_frame"], State.LastFrame),
                OriginalCasePacket.Check("frame_position", cells["frame_position"], State.StreamOffset),
                OriginalCasePacket.Check("wait", cells["wait"], State.LoadedChunk),
                OriginalCasePacket.Check("enabled", cells["enabled"] != 0 ? 1 : 0, State.PlayFlag ? 1 : 0),
                OriginalCasePacket.Check("palette_auxiliary", cells["palette_auxiliary"] != 0 ? 1 : 0, State.EndOfChunk ? 1 : 0),
                OriginalCasePacket.Check("header_words", OriginalCasePacket.Numbers(after.GetProperty("header_words")), [State.Chunks!.Size(0), State.Chunks.Frames(0)]),
            };
            return problems;
        }
    }

    private static string ReturnCheck(JsonElement c, long actual) =>
        c.GetProperty("return_contract").GetBoolean() ? OriginalCasePacket.Check("return", c.GetProperty("return_value").GetInt64(), actual) : "";

    private static IEnumerable<string> NoHostCalls(Rig rig) => rig.Host.Calls.Count == 0 ? [] : [$"host calls [{string.Join(",", rig.Host.Calls)}]"];

    private static long Input(JsonElement c, string name) => c.GetProperty("inputs").GetProperty(name).GetInt64();

    [Fact]
    public void TheTableAndDivisorAndClampBoundariesReplay()
    {
        var packet = OriginalCasePacket.Load(output, "cinematics", "control.json");
        foreach (var c in packet.CasesAt(0x92A50))
        {
            var rig = new Rig(c.GetProperty("before"));
            var word = rig.Movie.ReadScriptWord((uint)Input(c, "index"));
            packet.Compared(OriginalCasePacket.Id(c), [.. rig.Compare(c.GetProperty("after")), ReturnCheck(c, word), .. NoHostCalls(rig)]);
        }
        foreach (var c in packet.CasesAt(0x92987))
        {
            var result = Movie.NearestDivisor((short)Input(c, "wanted"), (short)Input(c, "total"));
            packet.Compared(OriginalCasePacket.Id(c), ReturnCheck(c, (ushort)result));
        }
        foreach (var c in packet.CasesAt(0x907E3))
        {
            var value = (short)Input(c, "value");
            Transition.Clamp(ref value, (int)Input(c, "limit"));
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("clamp", c.GetProperty("after").GetProperty("clamp").GetInt64(), value));
        }
        packet.Finish();
    }

    [Fact]
    public void TheOperandPredicatesAndCycleGuardsReplay()
    {
        var packet = OriginalCasePacket.Load(output, "cinematics", "control.json");
        foreach (var c in packet.CasesAt(0x95278))
        {
            var rig = new Rig(c.GetProperty("before"));
            var result = rig.Movie.RequireOperand();
            packet.Compared(OriginalCasePacket.Id(c), [.. rig.Compare(c.GetProperty("after")), ReturnCheck(c, result), .. NoHostCalls(rig)]);
        }
        foreach (var c in packet.CasesAt(0x952A8))
        {
            var rig = new Rig(c.GetProperty("before"));
            var result = rig.Movie.RequireEitherOperand();
            packet.Compared(OriginalCasePacket.Id(c), [.. rig.Compare(c.GetProperty("after")), ReturnCheck(c, result), .. NoHostCalls(rig)]);
        }
        foreach (var c in packet.CasesAt(0x952FB))
        {
            var rig = new Rig(c.GetProperty("before"));
            var result = rig.Movie.StartColorCycleOperation();
            packet.Compared(OriginalCasePacket.Id(c), [.. rig.Compare(c.GetProperty("after")), ReturnCheck(c, result), .. NoHostCalls(rig)]);
        }
        foreach (var c in packet.CasesAt(0x9523C))
        {
            var rig = new Rig(c.GetProperty("before"));
            var result = rig.Movie.LoadPaletteOperation();
            packet.Compared(OriginalCasePacket.Id(c), [.. rig.Compare(c.GetProperty("after")), ReturnCheck(c, result), .. NoHostCalls(rig)]);
        }
        packet.Finish();
    }

    [Fact]
    public void TheKeyboardAndPaletteGuardsAndTheResetReplay()
    {
        var packet = OriginalCasePacket.Load(output, "cinematics", "control.json");
        foreach (var c in packet.CasesAt(0x92959))
        {
            var rig = new Rig(c.GetProperty("before"));
            rig.Movie.ReleaseInput();
            packet.Compared(OriginalCasePacket.Id(c), [.. rig.Compare(c.GetProperty("after")), .. NoHostCalls(rig)]);
        }
        foreach (var c in packet.CasesAt(0x92970))
        {
            var rig = new Rig(c.GetProperty("before"));
            rig.Movie.PumpColorCycle();
            packet.Compared(OriginalCasePacket.Id(c), [.. rig.Compare(c.GetProperty("after")), .. NoHostCalls(rig)]);
        }
        foreach (var c in packet.CasesAt(0x927F2))
        {
            var rig = new Rig(c.GetProperty("before"));
            var result = rig.Movie.Rewind();
            packet.Compared(OriginalCasePacket.Id(c), [.. rig.Compare(c.GetProperty("after")), ReturnCheck(c, result), .. NoHostCalls(rig)]);
        }
        packet.Finish();
    }
}
