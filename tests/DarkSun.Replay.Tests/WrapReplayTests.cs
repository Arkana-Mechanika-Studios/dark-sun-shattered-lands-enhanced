using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Presentation;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The original's captured line breaks of a narration text (oracle/contracts/ebox-wrap-*.json, schema
/// dsun.ebox-wrap.v1): the text, rebuilt from the player's scripts by its recipe, laid out by
/// <see cref="NarrationLayout"/> in the player's font, gives the original's lines, widths and heights.
/// </summary>
public sealed class WrapReplayTests
{
    [Fact]
    public void NarrationBreaksWhereTheOriginalBreaks()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts");
        var gpl = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var font = Font.Read(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "RESOURCE.GFF"))).ReadChunk(Font.FontType, Font.UiFontId)!);
        var values = new FixtureValues([], new ScriptLibrary(gpl));
        var cases = Directory.EnumerateFiles(root, "ebox-wrap-*.json").ToList();
        Assert.NotEmpty(cases);
        foreach (var path in cases)
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var c = json.RootElement;
            var text = values.Text(c.GetProperty("text"));
            var lines = NarrationLayout.Lay(font, text, c.GetProperty("width").GetInt32());
            var at = 0;
            var ours = lines.Select(l =>
            {
                var start = at;
                at += l.Text.Length;
                return (Start: start, End: at, Width: l.Text.Where(b => b is not ((byte)'\r' or (byte)'\n')).Sum(b => font.Width(b)));
            }).ToList();
            var theirs = c.GetProperty("original_lines").EnumerateArray()
                .Select(l => (Start: l.GetProperty("start").GetInt32(), End: l.GetProperty("end").GetInt32(), Width: l.GetProperty("width").GetInt32()))
                .ToList();
            Assert.Equal(theirs, ours);
            Assert.Equal(c.GetProperty("heights").EnumerateArray().Select(h => h.GetInt32()), lines.Select(l => l.Height));
        }
    }
}
