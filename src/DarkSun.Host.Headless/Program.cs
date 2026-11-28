using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Host.Headless;
using DarkSun.Persistence;

// dsun-headless verify [game folder]: reads every GFF archive of the player's game, resolves and reads
// every chunk, and writes each archive back byte for byte. The game folder is only read.
// dsun-headless image ARCHIVE TYPE ID FRAME PALETTE-ARCHIVE PALETTE-ID OUT.png: one decoded frame as a PNG
// (transparent where no span covers it), for looking at what the decoders produce.
// dsun-headless lockstep REQUEST.json RESPONSE.json: the C# side of the lockstep oracle.
// the game's interface text comes from the installed game: connect it before any command reads a message
GameText.Install();
if (args.Length == 3 && args[0] == "lockstep")
{
    return LockstepCommand.Run(args[1], args[2]);
}
// dsun-headless differential REQUEST.json RESPONSE.json: the C# side of the generated-input differential oracle.
if (args.Length == 3 && args[0] == "differential")
{
    return DifferentialCommand.Run(args[1], args[2]);
}
// dsun-headless region RGNxx.GFF OUT.png: a whole region (tiles, walls, objects) as one PNG.
if (args.Length == 3 && args[0] == "region")
{
    return RegionCommand.Run(args[1], args[2]);
}
// dsun-headless save check SAVE...: whether each save writes back to the same bytes (blocks, and through the game state).
if (args.Length > 2 && args[0] == "save" && args[1] == "check")
{
    return SaveCommand.Run(args[2..]);
}
// dsun-headless script list gpl|mas ID / script stats: the installed scripts, decoded.
if (args.Length > 0 && args[0] == "script")
{
    return ScriptCommand.Run(args[1..]);
}
// dsun-headless crashrun --kind scripts|fights ...: every script entry and every fight run headless, one JSON line each (CrashRun.cs).
if (args.Length > 0 && args[0] == "crashrun")
{
    return CrashRun.Run(args[1..]);
}
if (args.Length == 8 && args[0] == "image")
{
    return ImageCommand.Run(args[1..]);
}
if (args.Length == 0 || args[0] != "verify")
{
    Console.Error.WriteLine("usage: dsun-headless verify [game folder]");
    Console.Error.WriteLine("       dsun-headless image ARCHIVE TYPE ID FRAME PALETTE-ARCHIVE PALETTE-ID OUT.png");
    Console.Error.WriteLine("       dsun-headless region RGNxx.GFF OUT.png");
    Console.Error.WriteLine("       dsun-headless differential REQUEST.json RESPONSE.json");
    Console.Error.WriteLine("       dsun-headless lockstep REQUEST.json RESPONSE.json");
    Console.Error.WriteLine("       dsun-headless script list gpl|mas ID | script stats");
    Console.Error.WriteLine("       dsun-headless save check SAVE...");
    return 2;
}
var folder = args.Length > 1 ? args[1] : GameDirectory.Locate();
if (folder is null)
{
    Console.Error.WriteLine("Game folder not found: set DSUN_GAME or the \"game\" key of dsun.local.json.");
    return 2;
}
var failures = 0;
foreach (var path in Directory.EnumerateFiles(folder, "*.GFF").Order(StringComparer.OrdinalIgnoreCase))
{
    var name = Path.GetFileName(path);
    try
    {
        var bytes = File.ReadAllBytes(path);
        var archive = GffArchive.Parse(bytes);
        var chunks = 0;
        var payload = 0L;
        foreach (var type in archive.Types)
        {
            foreach (var chunk in archive.Chunks(type.Tag))
            {
                payload += archive.Read(chunk).Length;
                chunks++;
            }
        }
        var same = archive.ToBytes().AsSpan().SequenceEqual(bytes);
        var save = SaveGame.Read(archive);
        Console.WriteLine($"{name,-14} {archive.Types.Count,3} types {chunks,6} chunks {payload,9} bytes  "
            + $"{(same ? "round trip exact" : "ROUND TRIP DIFFERS")}"
            + (save.Banks.Count > 0 ? $"  {save.Banks.Count} save banks" : ""));
        failures += same ? 0 : 1;
    }
    catch (InvalidDataException e)
    {
        Console.WriteLine($"{name,-14} ERROR {e.Message}");
        failures++;
    }
}
return failures == 0 ? 0 : 1;
