using System.Text.Json;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the 35 cases of <c>oracle/contracts/allocation/geometry.json</c> and accounts for the 11 of <c>facade.json</c>: the rectangle set,
/// translate, overlap and intersect against <see cref="GuiRectangles"/> and the list bounds against <see cref="GuiRegionBounds"/> and the decimal parser against LegacyNumber.ParseLong (27 replayed); the two far-pointer helpers (8) and the heap facade (11) are host-replaced in replaced.csv and reported NOT REPLAYABLE. The cases use synthetic numeric rectangles, so they need no player files.
/// A void function's AX is not contractual and is not compared; its buffer after the call is.
/// </summary>
public sealed class LegacyGeometryReplayTests(ITestOutputHelper output)
{
    private static GuiRectangle Rect(JsonElement words) => new(words[0].GetInt32(), words[1].GetInt32(), words[2].GetInt32(), words[3].GetInt32());

    [Fact]
    public void TheRectangleCasesReplay()
    {
        var packet = OriginalCasePacket.Load(output, "allocation", "geometry.json");
        foreach (var c in packet.CasesAt(0x34B23))
        {
            var r = Rect(c.GetProperty("inputs").GetProperty("rectangle"));
            packet.Compared(OriginalCasePacket.Id(c), Same(Rect(c.GetProperty("after").GetProperty("rectangle")), GuiRectangles.Set(r.Left, r.Top, r.Right, r.Bottom)));
        }
        foreach (var c in packet.CasesAt(0x34A4C))
        {
            var inputs = c.GetProperty("inputs");
            packet.Compared(OriginalCasePacket.Id(c), Same(Rect(c.GetProperty("after").GetProperty("rectangle")),
                GuiRectangles.Offset(Rect(inputs.GetProperty("rectangle")), inputs.GetProperty("dx").GetInt32(), inputs.GetProperty("dy").GetInt32())));
        }
        foreach (var c in packet.CasesAt(0x34A69))
        {
            var (a, b) = (Rect(c.GetProperty("inputs").GetProperty("a")), Rect(c.GetProperty("inputs").GetProperty("b")));
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("return", c.GetProperty("return_value").GetInt64(), GuiRectangles.Overlap(a, b) ? 1 : 0),
                Same(Rect(c.GetProperty("after").GetProperty("a")), a), Same(Rect(c.GetProperty("after").GetProperty("b")), b));
        }
        foreach (var c in packet.CasesAt(0x34AA4))
        {
            var inputs = c.GetProperty("inputs");
            var result = Rect(inputs.GetProperty("output_initial"));
            var intersects = GuiRectangles.Intersect(Rect(inputs.GetProperty("a")), Rect(inputs.GetProperty("b")), ref result);
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("return", c.GetProperty("return_value").GetInt64(), intersects ? 1 : 0),
                Same(Rect(c.GetProperty("after").GetProperty("rectangle")), result));
        }
        foreach (var c in packet.CasesAt(0x34B46))
        {
            var region = new GuiRegion();
            foreach (var rectangle in c.GetProperty("inputs").GetProperty("rectangles").EnumerateArray())
            {
                region.Add(Rect(rectangle));
            }
            region.Bounds = Rect(c.GetProperty("before").GetProperty("bounds"));
            var after = c.GetProperty("after");
            var actual = GuiRegionBounds.Recompute(region);
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("return", c.GetProperty("return_value").GetInt64(), actual),
                Same(Rect(after.GetProperty("bounds")), region.Bounds), OriginalCasePacket.Check("count", after.GetProperty("count").GetInt64(), region.Count));
        }
        foreach (var c in packet.CasesAt(0x771D))
        {
            // Borland atol (sub_1231D): the C# is LegacyNumber.ParseLong, which the script's typed-number opcodes use; the long returns as its 32 bits
            var result = LegacyNumber.ParseLong(System.Text.Encoding.Latin1.GetBytes(c.GetProperty("inputs").GetProperty("text").GetString()!));
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("return", c.GetProperty("return_value").GetInt64(), result));
        }
        var reasons = new Dictionary<int, string>
        {
            [0x366BA] = "sub_412BA far_normalize is host-replaced (replaced.csv): flat .NET arrays have no segment:offset pointers",
            [0x366D8] = "sub_412D8 far_not_null is host-replaced (replaced.csv): .NET null checks and allocation exceptions replace it",
        };
        foreach (var (offset, reason) in reasons)
        {
            foreach (var c in packet.CasesAt(offset))
            {
                packet.NotReplayable(OriginalCasePacket.Id(c), reason);
            }
        }
        Assert.Equal(35, packet.Cases.Count());
        Assert.Equal(16 + 2 + 9, packet.Replayed);
        packet.Finish();
    }

    [Fact]
    public void TheHeapFacadeCasesAreReportedNotReplayable()
    {
        // oracle/contracts/allocation/facade.json (11 cases, 3 functions): all three are the DOS far-heap wrappers that managed allocation replaces (replaced.csv)
        var packet = OriginalCasePacket.Load(output, "allocation", "facade.json");
        var reasons = new Dictionary<int, string>
        {
            [0x34EB2] = "sub_3FAB2 zero_allocate_product is host-replaced (replaced.csv): managed allocation replaces the far-heap calloc and its guard byte",
            [0x34FA4] = "sub_3FBA4 allocate is host-replaced (replaced.csv): managed allocation replaces the far-heap malloc and its guard byte",
            [0x34F3C] = "sub_3FB3C release is host-replaced (replaced.csv): the garbage collector replaces the free and its guard check",
        };
        foreach (var (offset, reason) in reasons)
        {
            foreach (var c in packet.CasesAt(offset))
            {
                packet.NotReplayable(OriginalCasePacket.Id(c), reason);
            }
        }
        Assert.Equal(11, packet.Cases.Count());
        Assert.Equal(11, reasons.Sum(r => packet.CasesAt(r.Key).Count()));
        packet.Finish();
    }

    private static string Same(GuiRectangle original, GuiRectangle actual) => original == actual ? "" : $"original {original}, C# {actual}";
}
