using System.Security.Cryptography;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core;
using DarkSun.Core.Scripting;

namespace DarkSun.Content.Tests;

/// <summary>The Fixed mode's corrections of the game's own scripts (ScriptFixes) and the library that hands them out.</summary>
public sealed class ScriptFixesTests
{
    private sealed class OneChunk(byte[] bytes) : IScriptLibrary
    {
        public byte[]? Load(int chunk, int type) => chunk == 7 && type == ScriptMachine.Gpl ? bytes : null;
    }

    private static readonly byte[] Chunk = [0x19, 0x1B, 0x00, 0x56, 0x00, 0x64, 0x91, 0x00, 0x15, 0x8F, 0x07, 0x31];

    private static ScriptFix FixOf(byte[] bytes) =>
        new("test-fix", ScriptMachine.Gpl, 7, Convert.ToHexStringLower(SHA256.HashData(bytes)), [new(2, [0x01, 0xBD])]);

    [Fact]
    public void ClassicHandsOutTheScriptsUnchanged()
    {
        var library = new FixedScriptLibrary(new OneChunk(Chunk), () => GameplayMode.Classic, fixes: [FixOf(Chunk)]);
        Assert.Same(Chunk, library.Load(7, ScriptMachine.Gpl));
    }

    [Fact]
    public void FixedWritesTheEditsIntoACopy()
    {
        var library = new FixedScriptLibrary(new OneChunk(Chunk), () => GameplayMode.Fixed, fixes: [FixOf(Chunk)]);
        var fixedChunk = library.Load(7, ScriptMachine.Gpl)!;
        Assert.Equal([0x19, 0x1B, 0x01, 0xBD, 0x00, 0x64, 0x91, 0x00, 0x15, 0x8F, 0x07, 0x31], fixedChunk);
        Assert.Equal(0x00, Chunk[2]);
        Assert.Null(library.Load(8, ScriptMachine.Gpl));
    }

    [Fact]
    public void TheModeIsReadAtEachLoad()
    {
        var mode = GameplayMode.Fixed;
        var library = new FixedScriptLibrary(new OneChunk(Chunk), () => mode, fixes: [FixOf(Chunk)]);
        Assert.NotSame(Chunk, library.Load(7, ScriptMachine.Gpl));
        mode = GameplayMode.Classic;
        Assert.Same(Chunk, library.Load(7, ScriptMachine.Gpl));
    }

    [Fact]
    public void AScriptThatIsNotTheOriginalsIsLeftAloneAndSaidOnce()
    {
        var changed = Chunk.ToArray();
        changed[^1] = 0x19;
        var said = new List<string>();
        var library = new FixedScriptLibrary(new OneChunk(changed), () => GameplayMode.Fixed, said.Add, [FixOf(Chunk)]);
        Assert.Same(changed, library.Load(7, ScriptMachine.Gpl));
        Assert.Same(changed, library.Load(7, ScriptMachine.Gpl));
        Assert.Single(said);
        Assert.Contains("test-fix", said[0]);
    }

    [Fact]
    public void EveryScriptFixIsARowOfTheFixedModeAndKeepsItsLength()
    {
        Assert.Equal(ScriptFixes.All.Count, ScriptFixes.All.Select(f => (f.Type, f.Chunk)).Distinct().Count());
        foreach (var fix in ScriptFixes.All)
        {
            Assert.NotNull(OriginalFixes.Find(fix.Id));
            Assert.Matches("^[0-9a-f]{64}$", fix.Sha256);
            Assert.NotEmpty(fix.Edits);
            Assert.All(fix.Edits, e => Assert.True(e.Offset >= 0 && e.Bytes.Length > 0));
        }
    }

    /// <summary>
    /// On the installed game: each fix's chunk is the one it was written for, and the corrected chunk decodes into the same instructions at the same
    /// offsets (only operand values change), so no jump, trigger or saved game that points into it moves.
    /// </summary>
    [Fact]
    public void OnTheInstalledGameEachFixMatchesItsChunkAndKeepsEveryInstruction()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var scripts = new ScriptLibrary(archive);
        var decoder = new ScriptDecoder(scripts.FieldTypes());
        var library = new FixedScriptLibrary(scripts, () => GameplayMode.Fixed);
        foreach (var fix in ScriptFixes.All)
        {
            var original = scripts.Load(fix.Chunk, fix.Type)!;
            Assert.True(ScriptFixes.Matches(fix, original), $"{fix.Id}: the installed chunk is not the one the fix was written for");
            var corrected = library.Load(fix.Chunk, fix.Type)!;
            Assert.NotEqual(original, corrected);
            var before = decoder.Decode(new ScriptCode(original)).Select(i => (i.Offset, i.Length, i.Opcode)).ToList();
            var after = decoder.Decode(new ScriptCode(corrected)).Select(i => (i.Offset, i.Length, i.Opcode)).ToList();
            Assert.Equal(before, after);
            Assert.Equal(original.Length, corrected.Length);
            Assert.All(fix.Edits, e => Assert.Contains(before, i => e.Offset > i.Offset && e.Offset + e.Bytes.Length <= i.Offset + i.Length));
        }
    }

    /// <summary>
    /// The Lava Rifts ranger (-21): the region script MAS 27 registers its sight script at GPL 100 entry 445; GPL 100's re-arm at 1668 names entry 86, where the
    /// hermit's (-81) handler starts (it clears the hermit's sight trigger), the same entry the hermit's own re-arm names. Fixed names 445.
    /// </summary>
    [Fact]
    public void TheRangersReArmNamesTheRangersOwnHandler()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var scripts = new ScriptLibrary(GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF"))));
        var region = scripts.Load(27, ScriptMachine.Mas)!;
        var gpl = scripts.Load(100, ScriptMachine.Gpl)!;
        // VisibleTrigger entry, chunk, name, radius: 1B, a 2-byte entry, a 2-byte chunk, 91 and the creature's name number
        byte[] Sight(int entry, int name) => [0x1B, (byte)(entry >> 8), (byte)entry, 0x00, 0x64, 0x91, 0x00, (byte)name];
        Assert.True(region.AsSpan().IndexOf(Sight(445, 0x15)) >= 0, "MAS 27 registers the ranger at GPL 100 entry 445");
        Assert.Equal(Sight(86, 0x15), gpl.AsSpan(1668, 8).ToArray());
        Assert.Equal(Sight(86, 0x51), gpl.AsSpan(1683, 8).ToArray());
        Assert.Equal([0x1D, 0x91, 0x00, 0x51], gpl.AsSpan(97, 4).ToArray());
        var fixedGpl = new FixedScriptLibrary(scripts, () => GameplayMode.Fixed).Load(100, ScriptMachine.Gpl)!;
        Assert.Equal(Sight(445, 0x15), fixedGpl.AsSpan(1668, 8).ToArray());
        Assert.Equal(Sight(86, 0x51), fixedGpl.AsSpan(1683, 8).ToArray());
        Assert.Equal(gpl, new FixedScriptLibrary(scripts, () => GameplayMode.Classic).Load(100, ScriptMachine.Gpl));
    }
}
