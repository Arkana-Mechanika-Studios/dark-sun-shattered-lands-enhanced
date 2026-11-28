using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using Xunit.Abstractions;
using static DarkSun.Replay.Tests.OriginalCasePacket;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the real-font rows of <c>oracle/contracts/unverified/verification-followup.json</c> (answer 6: the glyph width, the maximum glyph width and the two
/// text widths, over the player's FONT/100 as the original had it loaded: the colour map the preceding ability drawing remapped with 0 to 255, 254 to 52 and
/// 20 to 17) against <see cref="Font"/>. The text widths of bytes 0x80 and 0xFF index below the glyph table and read the colour map as offsets; byte 0xFF's
/// width word lies at font + 65332, outside the 8,299-byte record: the font's explicit <see cref="FontNeighbourhood"/> is seeded with exactly the word the
/// capture observed there (a number, not game bytes), and every offset inside the record is read from the record and compared with the capture's intermediate
/// offsets. Without the player's RESOURCE.GFF the cases are reported NOT REPLAYABLE and the test fails, it does not pass silently.
/// </summary>
// orig: gfx_glyph_width sub_1F19E exe 0x1459E; sub_38529 exe 0x2D929; sub_3855D exe 0x2D95D; sub_3848A exe 0x2D88A; tests: FontTailReplayTests
public sealed class FontTailReplayTests(ITestOutputHelper output)
{
    private const int MaximumOffset = 0x2D88A;
    private const int GlyphOffset = 0x1459E;

    private static IEnumerable<JsonElement> FontCases(OriginalCasePacket packet) =>
        packet.Cases.Where(c => Id(c).StartsWith("real-font-", StringComparison.Ordinal));

    /// <summary>The loaded FONT/100 with the colour map the capture had (the ability drawing's three remaps) and the neighbourhood words the capture read.</summary>
    private static Font ActiveFont(byte[] resources, IEnumerable<JsonElement> cases)
    {
        var archive = GffArchive.Parse(resources);
        var font = Font.Read(archive.ReadChunk(Font.FontType, Font.UiFontId)!).Remap(0, 255).Remap(254, 52).Remap(20, 17);
        var recordLength = font.Resource().Length;
        var words = new List<(int Offset, ushort Width)>();
        foreach (var c in cases)
        {
            var inputs = c.GetProperty("inputs");
            foreach (var lookup in Lookups(inputs).Where(l => l.GetProperty("glyph_offset").GetInt32() >= recordLength))
            {
                words.Add((lookup.GetProperty("glyph_offset").GetInt32(), (ushort)lookup.GetProperty("width").GetInt32()));
            }
        }
        var neighbourhood = FontNeighbourhood.Unknown;
        foreach (var (offset, width) in words.DistinctBy(w => w.Offset))
        {
            neighbourhood = neighbourhood.WithWords(offset, [width]);
        }
        return font with { Neighbourhood = neighbourhood };
    }

    private static IEnumerable<JsonElement> Lookups(JsonElement inputs)
    {
        if (inputs.TryGetProperty("signed_lookups", out var signed))
        {
            return signed.EnumerateArray();
        }
        return inputs.TryGetProperty("lookup", out var lookup) ? [lookup] : [];
    }

    [Fact]
    public void TheRealFontRowsReplay()
    {
        var packet = Load(output, "unverified", "verification-followup.json");
        var cases = FontCases(packet).ToArray();
        Assert.Equal(13, cases.Length);
        if (packet.Game is null || !File.Exists(Path.Combine(packet.Game, "RESOURCE.GFF")))
        {
            foreach (var c in cases)
            {
                packet.NotReplayable(Id(c), "needs the player's RESOURCE.GFF (the active font FONT/100)");
            }
            packet.Finish();
            // without the game nothing is checked (DSUN_REQUIRE_REPLAY=1 makes the missing input fail, as the loader replays do)
            Assert.False(Environment.GetEnvironmentVariable("DSUN_REQUIRE_REPLAY") == "1",
                "NOT REPLAYABLE: the player's RESOURCE.GFF is not at hand, none of the 13 real-font cases ran");
            return;
        }
        var font = ActiveFont(File.ReadAllBytes(Path.Combine(packet.Game, "RESOURCE.GFF")), cases);
        var resource = font.Resource();
        Assert.Equal(8299, resource.Length);
        foreach (var c in cases)
        {
            var offset = c.GetProperty("file_offset").GetInt32();
            var inputs = c.GetProperty("inputs");
            var problems = new List<string>();
            switch (offset)
            {
                case MaximumOffset:
                {
                    var error = (int)c.GetProperty("before").GetProperty("error_code").GetInt64();
                    var count = (short)inputs.GetProperty("supplied_count").GetInt64();
                    var result = font.MaxGlyphWidth(count, ref error);
                    problems.Add(Check("return", Returned(c), result));
                    problems.Add(Check("error code", c.GetProperty("after").GetProperty("error_code").GetInt64(), error));
                    break;
                }
                case GlyphOffset:
                {
                    var lookup = inputs.GetProperty("lookup");
                    var character = (byte)inputs.GetProperty("character").GetInt32();
                    problems.Add(Check("table word", lookup.GetProperty("glyph_offset").GetInt64(), font.Neighbourhood.WordAt(resource, lookup.GetProperty("table_offset").GetInt32())));
                    problems.Add(Check("return", Returned(c), (ushort)font.Width(character)));
                    break;
                }
                default:
                {
                    var bytes = inputs.GetProperty("bytes").EnumerateArray().Select(b => (byte)b.GetInt32()).ToArray();
                    foreach (var lookup in inputs.GetProperty("signed_lookups").EnumerateArray())
                    {
                        problems.Add(Check("table word at " + lookup.GetProperty("table_offset").GetInt32(), lookup.GetProperty("glyph_offset").GetInt64(),
                            font.Neighbourhood.WordAt(resource, lookup.GetProperty("table_offset").GetInt32())));
                    }
                    problems.Add(Check("return", Returned(c), font.TextWidth([.. bytes, (byte)0])));
                    break;
                }
            }
            packet.Compared(Id(c), [.. problems]);
        }
        Assert.Equal(13, packet.Replayed);
        packet.Finish();
    }
}
