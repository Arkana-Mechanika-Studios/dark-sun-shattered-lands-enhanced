using System.Text;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the 118 original calls of <c>oracle/contracts/unverified/regions-font-menu.json</c> (12 functions: the clip region clear, copy, append, empty, contains,
/// touches, the copy wrapper and the bounds pass; the font maximum and the two text widths; the menu item lookup) against the C# ports. A region is the 69-word
/// record (count, bounds, sixteen rectangles) built from the case's recorded words and compared word for word afterwards. The font cases measure with the
/// player's UI font (FONT 100 of RESOURCE.GFF), the font the original has active; they are NOT REPLAYABLE without the game. The menu lookup's pointer results
/// are compared as the entry the pointer names (item 0, item 1) or, for the address after the last record, as the C# null (documented below). A count word the
/// region record cannot reach through the port's API (above sixteen) or a signed-negative font count the port has no input for is reported NOT REPLAYABLE.
/// </summary>
public sealed class RegionsFontMenuReplayTests(ITestOutputHelper output)
{
    private static string Id(JsonElement c) => OriginalCasePacket.Id(c);

    private static long Returned(JsonElement c) => OriginalCasePacket.Returned(c);

    private static string Check(string what, long original, long actual) => OriginalCasePacket.Check(what, original, actual);

    private static GuiRectangle Rect(JsonElement e) => new((short)e[0].GetInt64(), (short)e[1].GetInt64(), (short)e[2].GetInt64(), (short)e[3].GetInt64());

    /// <summary>The region of a recorded 69-word record: the count, the bounds, the rectangles in use (the unused slots of these cases are zero).</summary>
    private static GuiRegion Build(JsonElement record)
    {
        var words = OriginalCasePacket.Numbers(record);
        var region = new GuiRegion();
        region.Clear();
        for (var slot = 0; slot < words[0]; slot++)
        {
            Assert.Equal(0, region.Add(new GuiRectangle((short)words[5 + 4 * slot], (short)words[6 + 4 * slot], (short)words[7 + 4 * slot], (short)words[8 + 4 * slot])));
        }
        region.Bounds = new GuiRectangle((short)words[1], (short)words[2], (short)words[3], (short)words[4]);
        return region;
    }

    /// <summary>The 69 words of the C# region, as unsigned words the way the packet writes them.</summary>
    private static long[] Words(GuiRegion region)
    {
        var words = new long[69];
        words[0] = region.Count;
        (words[1], words[2], words[3], words[4]) = ((ushort)region.Bounds.Left, (ushort)region.Bounds.Top, (ushort)region.Bounds.Right, (ushort)region.Bounds.Bottom);
        for (var slot = 0; slot < GuiRegion.Capacity; slot++)
        {
            var r = region[slot];
            (words[5 + 4 * slot], words[6 + 4 * slot], words[7 + 4 * slot], words[8 + 4 * slot]) = ((ushort)r.Left, (ushort)r.Top, (ushort)r.Right, (ushort)r.Bottom);
        }
        return words;
    }

    private static string Region(string what, JsonElement expected, GuiRegion actual) => OriginalCasePacket.Check(what, OriginalCasePacket.Numbers(expected), Words(actual));

    [Fact]
    public void TheClipRegionFunctionsReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "regions-font-menu.json");
        foreach (var c in packet.CasesAt(0x32D5E))
        {
            var region = Build(c.GetProperty("before").GetProperty("first_region"));
            var result = region.Clear();
            packet.Compared(Id(c), Check("return", Returned(c), result), Region("first region", c.GetProperty("after").GetProperty("first_region"), region));
        }
        foreach (var c in packet.CasesAt(0x33910))
        {
            var region = Build(c.GetProperty("before").GetProperty("first_region"));
            packet.Compared(Id(c), Check("return", Returned(c), region.IsEmpty() ? 1 : 0), Region("first region", c.GetProperty("after").GetProperty("first_region"), region));
        }
        foreach (var c in packet.CasesAt(0x33953))
        {
            var inputs = c.GetProperty("inputs");
            var region = Build(c.GetProperty("before").GetProperty("first_region"));
            packet.Compared(Id(c), Check("return", Returned(c), region.Contains((int)inputs.GetProperty("x").GetInt64(), (int)inputs.GetProperty("y").GetInt64()) ? 1 : 0),
                Region("first region", c.GetProperty("after").GetProperty("first_region"), region));
        }
        foreach (var c in packet.CasesAt(0x3399D))
        {
            var region = Build(c.GetProperty("before").GetProperty("first_region"));
            packet.Compared(Id(c), Check("return", Returned(c), region.Touches(Rect(c.GetProperty("inputs").GetProperty("rectangle"))) ? 1 : 0),
                Region("first region", c.GetProperty("after").GetProperty("first_region"), region));
        }
        foreach (var c in packet.CasesAt(0x32E01))
        {
            var count = c.GetProperty("inputs").GetProperty("count").GetInt64();
            if (count > GuiRegion.Capacity)
            {
                packet.NotReplayable(Id(c), $"the count word {count} is above the sixteen rectangles the C# region can hold; the port's API cannot reach that state (its guard is the unsigned compare count >= 16)");
                continue;
            }
            var region = Build(c.GetProperty("before").GetProperty("first_region"));
            var result = region.Add(Rect(c.GetProperty("inputs").GetProperty("rectangle")));
            packet.Compared(Id(c), Check("return", Returned(c), result), Region("first region", c.GetProperty("after").GetProperty("first_region"), region));
        }
        foreach (var c in packet.CasesAt(0x34B46))
        {
            var region = Build(c.GetProperty("before").GetProperty("first_region"));
            var result = GuiRegionBounds.Recompute(region);
            packet.Compared(Id(c), Check("return", Returned(c), result), Region("first region", c.GetProperty("after").GetProperty("first_region"), region));
        }
        packet.Finish();
    }

    [Fact]
    public void TheRegionCopiesReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "regions-font-menu.json");
        foreach (var offset in new[] { 0x32DD1, 0x33B47 })
        {
            foreach (var c in packet.CasesAt(offset))
            {
                var inputs = c.GetProperty("inputs");
                var before = c.GetProperty("before");
                var source = inputs.GetProperty("source").GetString() == "null" ? null : Build(before.GetProperty("first_region"));
                // the destination holds the packet's fill pattern (0x5A5A in every word; the count word of 23130 is beyond the C# record, so sixteen filled slots stand for it)
                GuiRegion? destination = null;
                if (inputs.GetProperty("destination").GetString() != "null")
                {
                    destination = new GuiRegion();
                    destination.Clear();
                    for (var slot = 0; slot < GuiRegion.Capacity; slot++)
                    {
                        destination.Add(new GuiRectangle(0x5A5A, 0x5A5A, 0x5A5A, 0x5A5A));
                    }
                    destination.Bounds = new GuiRectangle(0x5A5A, 0x5A5A, 0x5A5A, 0x5A5A);
                }
                var untouched = destination is null ? null : Words(destination);
                string[] problems;
                if (offset == 0x32DD1)
                {
                    problems = [Check("return", Returned(c), GuiRegion.Copy(source, destination))];
                }
                else
                {
                    GuiRegion.CopyRegion(source, destination);
                    problems = [];
                }
                var after = c.GetProperty("after");
                var copied = source is not null && destination is not null;
                packet.Compared(Id(c), [.. problems,
                    Region("first region", after.GetProperty("first_region"), source ?? Build(before.GetProperty("first_region"))),
                    destination is null ? "" : copied ? Region("second region", after.GetProperty("second_region"), destination)
                        : OriginalCasePacket.Check("second region (not copied)", untouched!, Words(destination))]);
            }
        }
        packet.Finish();
    }

    private static Font? UiFontOf(OriginalCasePacket packet)
    {
        if (packet.Game is null || !File.Exists(Path.Combine(packet.Game, "RESOURCE.GFF")))
        {
            return null;
        }
        var archive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(packet.Game, "RESOURCE.GFF")));
        return Font.Read(archive.ReadChunk(Font.FontType, Font.UiFontId)!);
    }

    [Fact]
    public void TheFontMeasuresReplay()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "regions-font-menu.json");
        var font = UiFontOf(packet);
        foreach (var c in packet.CasesAt(0x2D88A))
        {
            var count = c.GetProperty("inputs").GetProperty("count").GetInt64();
            if (font is null)
            {
                packet.NotReplayable(Id(c), "needs the player's RESOURCE.GFF (the active font)");
            }
            else
            {
                // the original's entry takes the count word as supplied (signed: 32768 and above run no iteration and answer 0), not the font's glyph count
                var error = c.TryGetProperty("before", out var before) && before.TryGetProperty("error_code", out var e) ? (int)e.GetInt64() : 0;
                var result = font.MaxGlyphWidth((short)count, ref error);
                packet.Compared(Id(c), Check("return", Returned(c), result), Check("error code", c.GetProperty("after").GetProperty("error_code").GetInt64(), error));
            }
        }
        foreach (var offset in new[] { 0x2D929, 0x2D95D })
        {
            foreach (var c in packet.CasesAt(offset))
            {
                if (font is null)
                {
                    packet.NotReplayable(Id(c), "needs the player's RESOURCE.GFF (the active font)");
                    continue;
                }
                var text = Encoding.Latin1.GetBytes(c.GetProperty("inputs").GetProperty("text").GetString()!);
                var result = font.TextWidth([.. text, (byte)0]);
                packet.Compared(Id(c), Check("return", Returned(c), result));
            }
        }
        packet.Finish();
    }

    private static GuiMenu Menu(JsonElement inputs)
    {
        var menu = new GuiMenu();
        var names = inputs.GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToArray();
        for (var i = 0; i < inputs.GetProperty("count").GetInt64(); i++)
        {
            menu.Add(new GuiMenuItem(names[i], default));
        }
        return menu;
    }

    [Fact]
    public void TheMenuItemLookupReplays()
    {
        var packet = OriginalCasePacket.Load(output, "unverified", "regions-font-menu.json");
        foreach (var c in packet.CasesAt(0x2C8EA))
        {
            var inputs = c.GetProperty("inputs");
            var menu = Menu(inputs);
            var (index, mode) = ((int)inputs.GetProperty("index").GetInt64(), (int)inputs.GetProperty("mode").GetInt64());
            var item = menu.GetItem(index, mode, out var name);
            var expected = c.GetProperty("returned").GetProperty("value").GetString()!;
            var output_ = c.GetProperty("after").GetProperty("output").GetString()!;
            if (expected == "after-last-item" || (expected == "item-0" && inputs.GetProperty("count").GetInt64() == 0))
            {
                // DIVERGENCE (documented at GuiMenu.GetItem): an index equal to the count walks to the address after the last record and returns it; no entry exists there
                // and the C# answers null (a pointer to whatever follows has no managed equivalent; the callers test for null). The name copy (mode 0) reads that memory:
                // the original wrote "" (or, for the empty menu, the first authored record's name).
                packet.Documented(Id(c), "an index equal to the count returns the address after the last record in the original; null here", item is null ? "original returns the address after the last record, C# null" : "");
                continue;
            }
            int? wanted = expected switch { "null" => null, "item-0" => 0, "item-1" => 1, _ => throw new InvalidDataException(expected) };
            var found = item is null ? null : (int?)menu.Items.ToList().IndexOf(item);
            var copied = mode == 1 ? "sentinel" : name ?? "(none)";
            var originalOutput = mode == 1 || expected == "null" ? "sentinel" : output_;
            packet.Compared(Id(c), found == wanted ? "" : $"item original {wanted?.ToString() ?? "null"}, C# {found?.ToString() ?? "null"}",
                originalOutput == "sentinel" && (mode == 1 || item is null) ? "" : OriginalCasePacket.Check("name", originalOutput, copied));
        }
        packet.Finish();
    }
}
