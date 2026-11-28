using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Audio;
using DarkSun.Core.Scripting;

namespace DarkSun.Host.Tests;

/// <summary>
/// What the player's game files hold, for a tool of the maintainers (not published) (written only when DSUN_COMPLETENESS_TOTALS names a folder, in a process of its own so the
/// chunk reads here are not mistaken for a replay's; otherwise the test returns at once):
/// per archive its header key (how <see cref="CompletenessRecorder"/>'s chunk reads name it), and the (id, length) of the chunks of the types the report counts
/// (GPL / MAS scripts, RMAP regions, WIND windows, ACF cinematics); the scripts that hold a Fight opcode; the populated sound-table entries with their kinds and the music rows that name a sequence.
/// </summary>
public sealed class CompletenessTotalsTests
{
    private static readonly string[] Counted = ["GPL ", "MAS ", "RMAP", "GMAP", "ETAB", "WIND", "ACF ", "EBOX", "BVOC", "GSEQ", "LSEQ", "PSEQ", "CSEQ", "ADV "];

    [Fact]
    public void WritesTheTotalsOfTheInstalledGame()
    {
        if (Environment.GetEnvironmentVariable("DSUN_COMPLETENESS_TOTALS") is not { Length: > 0 } output || GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var archives = new List<object>();
        string[] fightScripts = [];
        foreach (var path in Directory.EnumerateFiles(folder, "*.GFF").Order(StringComparer.OrdinalIgnoreCase))
        {
            var bytes = File.ReadAllBytes(path);
            var archive = GffArchive.Parse(bytes);
            var h = archive.Header;
            var types = new SortedDictionary<string, long[][]>();
            foreach (var tag in Counted)
            {
                var chunks = archive.Chunks(GffTag.Parse(tag)).ToList();
                if (chunks.Count > 0)
                {
                    types[tag] = [.. chunks.Select(c => new long[] { c.Id, c.Length })];
                }
            }
            archives.Add(new
            {
                name = Path.GetFileName(path),
                key = $"{h.DataStart:x}.{h.DirectoryOffset:x}.{h.DirectoryLength:x}.{h.Flags}.{h.Extra}",
                length = bytes.Length,
                types,
            });
            if (Path.GetFileName(path).Equals("GPLDATA.GFF", StringComparison.OrdinalIgnoreCase))
            {
                var decoder = new ScriptDecoder(new ScriptLibrary(archive).FieldTypes());
                var fights = new List<string>();
                foreach (var (type, tag) in new[] { (ScriptMachine.Gpl, ScriptLibrary.GplType), (ScriptMachine.Mas, ScriptLibrary.MasType) })
                {
                    foreach (var chunk in archive.Chunks(tag))
                    {
                        if (decoder.Decode(new ScriptCode(archive.Read(chunk))).Any(i => i.Opcode == 0x35))
                        {
                            fights.Add($"{type}:{chunk.Id}");
                        }
                    }
                }
                fightScripts = [.. fights];
            }
        }
        var sounds = new List<int[]>();
        var music = new List<int>();
        if (File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            var data = SoundTableLoader.FromExecutable(File.ReadAllBytes(Path.Combine(folder, "DSUN.EXE")));
            var table = data.Table;
            for (var id = 0; id < SoundTable.Capacity; id++)
            {
                if (table[id].Kind is >= SoundKind.Voice and <= SoundKind.Sequence && table[id].Descriptor.Bytes.ToArray().Any(b => b != 0))
                {
                    sounds.Add([id, table[id].Kind]);
                }
            }
            // the music rows DS:1674 (31 of three bytes): a row with a sequence resource is a track the Music opcode can name
            for (var slot = 0; slot < data.MusicRows.Length / 3; slot++)
            {
                if (data.SequenceResource(slot) != 0)
                {
                    music.Add(slot);
                }
            }
        }
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "totals.json"), JsonSerializer.Serialize(new { archives, fightScripts, sounds, music }));
    }
}
