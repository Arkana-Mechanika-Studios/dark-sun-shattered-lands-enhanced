using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Host.Headless;

/// <summary>
/// Looks at the installed scripts: "script list gpl|mas ID" prints one chunk's instructions (offset, opcode, local
/// targets, global calls, texts); "script stats" counts each opcode over every chunk, most used first;
/// "script run gpl ID [ENTRY]" runs a chunk with its text printed to the console, until it ends or reaches
/// something the command does not run. Name slots start at 0 and object access stops the run. "script survey" runs every
/// entry a CallGlobal names, silently, and counts what each run ended on (--list also names each entry's outcome); with --save SAVE each run starts from that
/// saved game's script variables instead of zeros.
/// </summary>
internal static class ScriptCommand
{
    public static int Run(string[] args)
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            Console.Error.WriteLine("Game folder not found: set DSUN_GAME or the \"game\" key of dsun.local.json.");
            return 2;
        }
        var archive = GameFiles.Open(folder, "GPLDATA.GFF");
        var decoder = new ScriptDecoder(new ScriptLibrary(archive).FieldTypes());
        var at = Array.IndexOf(args, "--save");
        var bank = at >= 0 && at + 1 < args.Length ? SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(args[at + 1]))).Banks[0] : null;
        if (at >= 0)
        {
            args = [.. args[..at], .. args[Math.Min(args.Length, at + 2)..]];
        }
        switch (args)
        {
            case ["survey"]:
                Survey(archive, decoder, bank, false);
                return 0;
            case ["survey", "--list"]:
                Survey(archive, decoder, bank, true);
                return 0;
            case ["stats"]:
                Stats(archive, decoder);
                return 0;
            case ["list", var kind, var id, ..] when TypeOf(kind) is { } type && int.TryParse(id, out var chunk):
                if (!archive.TryFind(type, chunk, out var found))
                {
                    Console.Error.WriteLine($"No {kind} chunk {chunk}.");
                    return 1;
                }
                var bytes = archive.Read(found).ToArray();
                List(decoder.Decode(new ScriptCode(bytes)), bytes, args.Contains("--bytes"));
                return 0;
            case ["run", var kind, var id, .. var rest] when TypeOf(kind) is not null && int.TryParse(id, out var chunk)
                && (rest.Length == 0 || (rest.Length == 1 && int.TryParse(rest[0], out _))):
                return RunChunk(archive, bank, chunk, kind.Equals("mas", StringComparison.OrdinalIgnoreCase)
                    ? ScriptMachine.Mas : ScriptMachine.Gpl, rest.Length == 1 ? int.Parse(rest[0], System.Globalization.CultureInfo.InvariantCulture) : 0);
            default:
                Console.Error.WriteLine("usage: dsun-headless script list gpl|mas ID [--bytes]");
                Console.Error.WriteLine("       dsun-headless script run gpl|mas ID [ENTRY] [--save SAVE]");
                Console.Error.WriteLine("       dsun-headless script stats | script survey [--list] [--save SAVE]");
                return 2;
        }
    }

    private static GffTag? TypeOf(string kind) => kind.ToUpperInvariant() switch
    {
        "GPL" => ScriptLibrary.GplType,
        "MAS" => ScriptLibrary.MasType,
        _ => null,
    };

    private static void List(IReadOnlyList<ScriptInstruction> instructions, byte[] code, bool bytes)
    {
        foreach (var i in instructions)
        {
            var line = $"{i.Offset,6}  {i.Opcode:X2} {ScriptOpcodes.Name(i.Opcode),-18}";
            if (i.Targets.Count > 0)
            {
                line += " -> " + string.Join(", ", i.Targets);
            }
            if (i.GlobalCall is var (chunk, entry))
            {
                line += $" -> GPL {chunk}:{entry}";
            }
            foreach (var text in i.Texts)
            {
                line += $" \"{text}\"";
            }
            if (bytes)
            {
                line += "  [" + Convert.ToHexString(code, i.Offset, Math.Min(i.Length, code.Length - i.Offset)) + "]";
            }
            Console.WriteLine(line);
        }
    }

    private static void Stats(GffArchive archive, ScriptDecoder decoder)
    {
        var counts = new int[256];
        var chunks = 0;
        foreach (var chunk in archive.Chunks(ScriptLibrary.GplType).Concat(archive.Chunks(ScriptLibrary.MasType)))
        {
            chunks++;
            foreach (var i in decoder.Decode(new ScriptCode(archive.Read(chunk))))
            {
                counts[i.Opcode]++;
            }
        }
        Console.WriteLine($"{chunks} chunks, {counts.Sum()} top-level instructions (opcodes run inside expressions not counted)");
        foreach (var opcode in Enumerable.Range(0, 256).Where(o => counts[o] > 0).OrderByDescending(o => counts[o]))
        {
            Console.WriteLine($"{counts[opcode],7}  {opcode:X2} {ScriptOpcodes.Name((byte)opcode)}");
        }
    }

    private const int SurveyLimit = 1_000_000;

    private static void Survey(GffArchive archive, ScriptDecoder decoder, SaveBank? saved, bool list)
    {
        var entries = archive.Chunks(ScriptLibrary.GplType).Concat(archive.Chunks(ScriptLibrary.MasType))
            .SelectMany(c => decoder.Decode(new ScriptCode(archive.Read(c))))
            .Select(i => i.GlobalCall).OfType<(int Chunk, int Entry)>().Distinct().Order().ToList();
        var outcomes = new Dictionary<string, int>();
        foreach (var (chunk, entry) in entries)
        {
            var machine = NewMachine(archive, TextWriter.Null, saved);
            // the console input always picks the first item, so a menu that loops back to itself would run forever
            machine.InstructionLimit = SurveyLimit;
            Console.Error.Write($"\r{chunk}:{entry}    ");
            string outcome;
            try
            {
                machine.Run(chunk, entry, ScriptMachine.Gpl);
                outcome = "ran to its end";
            }
            catch (ScriptUnsupportedException e)
            {
                outcome = e.Message.StartsWith("Script opcode", StringComparison.Ordinal)
                    ? $"opcode {machine.LastOpcode:X2} {ScriptOpcodes.Name(machine.LastOpcode)}"
                    : e.Message.StartsWith("Request", StringComparison.Ordinal) ? "Request (world)" : e.Message;
            }
            catch (ScriptFatalException e)
            {
                outcome = "fatal: " + e.Message;
            }
            catch (ScriptLimitException)
            {
                outcome = $"loops (over {SurveyLimit} instructions, the first menu item always chosen)";
            }
            outcomes[outcome] = outcomes.GetValueOrDefault(outcome) + 1;
            if (list)
            {
                Console.WriteLine($"{chunk}:{entry}  {outcome}");
            }
        }
        Console.WriteLine($"{entries.Count} entries named by CallGlobal; each run from {(saved is null ? "zero variables and no objects" : "the save's variables and objects")}, name slots 0");
        foreach (var (outcome, count) in outcomes.OrderByDescending(p => p.Value))
        {
            Console.WriteLine($"{count,6}  {outcome}");
        }
    }

    /// <summary>The save's region archive, when the game folder has it.</summary>
    private static GffArchive? Region(SaveBank saved)
    {
        return GameFiles.TryOpenRegion(GameDirectory.Locate() ?? "", SavedWorld.RegionNumber(saved));
    }

    /// <summary>The game's creature resources (SEGOBJEX.GFF), when the game folder has them.</summary>
    private static GameResources? Objects()
    {
        return GameFiles.TryOpen(GameDirectory.Locate() ?? "", "SEGOBJEX.GFF") is { } objects ? new GameResources(objects) : null;
    }

    /// <summary>A machine starting from a saved game's variables and objects, or from zeros and no objects.</summary>
    private static ScriptMachine NewMachine(GffArchive archive, TextWriter output, SaveBank? saved)
    {
        var names = new WorldRegisters();
        var services = new LoggedScriptWorld(m => output.WriteLine($"[{m}]"));
        var resources = Objects();
        var world = saved is null ? null : resources is null ? SavedWorld.Read(saved, archive, Region(saved), names, services)
            : SavedWorld.Restore(saved, archive, Region(saved), names, services, resources);
        return new(new ScriptLibrary(archive), new ScriptHost(names, world?.Objects ?? (IScriptObjects)new UnportedScriptObjects(),
            new TextWindow(new ConsoleInput(output)), world ?? (IScriptWorld)services, new BorlandRandom().Next),
            saved is null ? null : SavedScriptVariables.Read(saved));
    }

    private static int RunChunk(GffArchive archive, SaveBank? saved, int chunk, int type, int entry)
    {
        var machine = NewMachine(archive, Console.Out, saved);
        try
        {
            machine.Run(chunk, entry, type);
            Console.WriteLine();
            Console.WriteLine($"[ended: in-script {machine.InScript}]");
            return 0;
        }
        catch (Exception e) when (e is ScriptUnsupportedException or ScriptFatalException)
        {
            Console.WriteLine();
            Console.WriteLine($"[stopped at IP {machine.Ip} after opcode {machine.LastOpcode:X2} {ScriptOpcodes.Name(machine.LastOpcode)}: {e.Message}]");
            return 1;
        }
    }

    /// <summary>The text window's waits on the console: shows what the window shows, then dismisses or picks item 1.</summary>
    private sealed class ConsoleInput(TextWriter output) : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window) => output.WriteLine(Latin1(window.Shown));

        // nobody types at the console: an unattended run answers with an empty line
        public byte[] ReadLine(TextWindow window) => [];

        public int ChooseItem(TextWindow window)
        {
            if (window.Shown.Length > 0)
            {
                output.WriteLine(Latin1(window.Shown));
            }
            output.WriteLine($"[{Latin1(window.Title)}: {string.Join(" / ", window.Items.Select(Latin1))} -> 1]");
            return 1;
        }

        private static string Latin1(IEnumerable<byte> text) => System.Text.Encoding.Latin1.GetString([.. text]);
    }
}
