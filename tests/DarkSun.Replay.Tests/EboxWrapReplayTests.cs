using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Core.Text;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays <c>oracle/contracts/ebox-wrap-186.json</c> against <see cref="GuiEbox.Layout"/> (ebox_layout sub_3C1E2 exe 0x315E2): the original laid out the 101-character
/// text of script 186 entry 1 in the 228-pixel box with the resident font; its line starts and heights are compared with the port's. The text is rebuilt from the player's
/// scripts and the font read from the player's resources, so the test needs the game folder (NOT REPLAYABLE without it).
/// </summary>
public sealed class EboxWrapReplayTests(ITestOutputHelper output)
{
    [Fact]
    public void TheOriginalsLinesOfScript186AreReproduced()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "ebox-wrap-186.json")));
        var contract = document.RootElement;
        if (GameDirectory.Locate() is not { } folder
            || !File.Exists(Path.Combine(folder, "GPLDATA.GFF")) || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        var scripts = TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"));
        var resources = TestInputs.ReadGameFile(Path.Combine(folder, "RESOURCE.GFF"));
        if (!Hash(scripts).Equals(contract.GetProperty("script_archive_sha256").GetString(), StringComparison.OrdinalIgnoreCase)
            || !Hash(resources).Equals(contract.GetProperty("font_archive_sha256").GetString(), StringComparison.OrdinalIgnoreCase))
        {
            output.WriteLine("NOT REPLAYABLE: the installed archives are not the ones the capture was made with");
            return;
        }
        var chunk = contract.GetProperty("script").GetProperty("chunk").GetInt32();
        var code = new ScriptCode(GffArchive.Parse(scripts).ReadChunk(ScriptLibrary.GplType, chunk)!);
        var text = new byte[contract.GetProperty("text_length").GetInt32()];
        foreach (var part in contract.GetProperty("text").GetProperty("slices").EnumerateArray())
        {
            var buffer = new byte[ScriptText.MaxLength + 1];
            code.Ip = part.GetProperty("ip").GetInt32() + 1;
            ScriptText.Unpack(code, buffer);
            Array.Copy(buffer, part.GetProperty("start").GetInt32(), text, part.GetProperty("at").GetInt32(), part.GetProperty("count").GetInt32());
        }
        Assert.Equal(contract.GetProperty("text_sha256").GetString(), Hash(text), ignoreCase: true);

        var fontId = contract.GetProperty("font").GetProperty("id").GetInt32();
        var font = new UiFont(GffArchive.Parse(resources).ReadChunk(GffTag.Parse("FONT"), fontId)!);
        WordList.Create(out var starts, 64);
        GuiLists.CreatePairList(out var pairs, 64);
        var box = new GuiEbox(starts!, pairs!) { Left = 0, Right = contract.GetProperty("width").GetInt32() + 1, Text = new GapBuffer(new byte[300]) };
        box.Text.Command((int)GapOperation.Reset);

        Assert.Equal(0, box.SetText(font, text));

        var lines = contract.GetProperty("original_lines").EnumerateArray().ToList();
        Assert.Equal(lines.Count, box.LineStarts.Count);
        for (var k = 0; k < lines.Count; k++)
        {
            Assert.Equal(lines[k].GetProperty("start").GetInt32(), box.LineStarts[k]);
            var (start, end) = (lines[k].GetProperty("start").GetInt32(), lines[k].GetProperty("end").GetInt32());
            Assert.Equal(lines[k].GetProperty("width").GetInt32(), text[start..end].Sum(c => font.GlyphWidth((sbyte)c)));
            Assert.Equal(lines[k].GetProperty("sha256").GetString(), Hash(text[start..end]), ignoreCase: true);
        }
        Assert.Equal(contract.GetProperty("heights").EnumerateArray().Select(h => h.GetInt32()), Enumerable.Range(0, box.LineHeights.Count).Select(k => (int)box.LineHeights[k].X));
        output.WriteLine($"replayed {lines.Count} lines of the original's layout of script 186 at width {contract.GetProperty("width").GetInt32()}");
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
