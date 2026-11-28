using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Scripting;

namespace DarkSun.Content.Tests;

public sealed class ScriptLibraryTests
{
    [Fact]
    public void EveryInstalledScriptChunkLoadsByNumberAndType()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var library = new ScriptLibrary(archive);
        foreach (var (tag, type) in new[] { (ScriptLibrary.GplType, ScriptMachine.Gpl), (ScriptLibrary.MasType, ScriptMachine.Mas) })
        {
            var chunks = archive.Chunks(tag).ToList();
            Assert.NotEmpty(chunks);
            foreach (var chunk in chunks)
            {
                Assert.Equal(archive.Read(chunk).ToArray(), library.Load(chunk.Id, type));
            }
        }
        Assert.Null(library.Load(-1, ScriptMachine.Gpl));
        Assert.Null(library.Load(1, 3));
    }

    [Fact]
    public void InstalledPackedStringsEndAtTheirEndCharacter()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var buffer = new byte[ScriptMemory.StringBufferSize];
        var (found, ended) = (0, 0);
        foreach (var chunk in archive.Chunks(ScriptLibrary.GplType).Concat(archive.Chunks(ScriptLibrary.MasType)))
        {
            var code = new ScriptCode(archive.Read(chunk));
            for (var at = 0; at + 1 < code.Length; at++)
            {
                if (code.At(at) != 0x92 || code.At(at + 1) != 5)
                {
                    continue;
                }
                found++;
                code.Ip = at + 2;
                try
                {
                    ended += ScriptText.Unpack(code, buffer) ? 1 : 0;
                }
                catch (ScriptFatalException)
                {
                }
            }
        }
        // a raw byte scan: a few matches are other operands' bytes, not strings
        Assert.True(found > 10_000, $"{found} packed strings");
        Assert.True(ended > found * 0.995, $"{ended} of {found} packed strings end at their end character");
    }

    [Fact]
    public void EveryInstalledScriptDecodesToItsEndWithTargetsOnInstructions()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var library = new ScriptLibrary(archive);
        var decoder = new ScriptDecoder(library.FieldTypes());
        var gpl = archive.Chunks(ScriptLibrary.GplType).ToDictionary(c => c.Id, c => decoder.Decode(new ScriptCode(archive.Read(c))));
        var mas = archive.Chunks(ScriptLibrary.MasType).Select(c => decoder.Decode(new ScriptCode(archive.Read(c)))).ToList();
        var problems = new List<string>();
        foreach (var (id, instructions) in gpl.Select(p => ($"GPL {p.Key}", p.Value)).Concat(mas.Select((m, i) => ($"MAS #{i}", m))))
        {
            var starts = instructions.Select(i => i.Offset).Append(instructions.Count == 0 ? 0 : instructions[^1].Offset + instructions[^1].Length).ToHashSet();
            foreach (var instruction in instructions)
            {
                problems.AddRange(instruction.Targets.Where(t => !starts.Contains(t)).Select(t => $"{id} @{instruction.Offset}: target {t}"));
                if (instruction.GlobalCall is var (chunk, entry)
                    && !(gpl.TryGetValue(chunk, out var callee) && callee.Any(i => i.Offset == entry)))
                {
                    problems.Add($"{id} @{instruction.Offset}: CallGlobal {chunk}:{entry}");
                }
            }
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Take(20)) + $" ({problems.Count} problems)");
        var all = gpl.Values.Concat(mas).SelectMany(i => i).ToList();
        Assert.True(all.Count > 10_000);
        Assert.True(all.Sum(i => i.Targets.Count) > 10_000);               // the checks above saw real targets
        Assert.True(all.Count(i => i.GlobalCall is not null) > 500);
        Assert.Equal(all.Count(i => i.Opcode == 0x3E), all.Count(i => i.Opcode == 0x67));   // If / EndIf pair up
    }
}
