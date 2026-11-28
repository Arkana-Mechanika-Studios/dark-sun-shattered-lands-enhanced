using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Core;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using DarkSun.Presentation;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Sdl;

/// <summary>
/// DarkSun --script gpl|mas ID [ENTRY] [--save SAVE] [--palette N] [--snapshot OUT.png]: runs a script in the text window with the original's controls (closing the window quits)
/// until it ends or reaches something not ported yet; with --save it starts from that saved game's script variables and objects. --snapshot runs it hidden, answering by itself
/// (dismiss, first item), and writes the last screen.
/// </summary>
// a diagnostic entry point of the host, not a function of the original
internal static class TextScriptCommand
{
    /// <summary>Runs the script the command line names.</summary>
    /// <param name="folder">the game folder</param>
    /// <param name="args">the command line, which starts with --script, the script's kind and its id</param>
    public static int Run(string folder, string[] args)
    {
        string? Option(string name) => CommandLine.Option(args, name);
        GffArchive Open(string name) => GameFiles.Open(folder, name);
        var shared = Open("GPLDATA.GFF");
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var type = args[1].Equals("mas", StringComparison.OrdinalIgnoreCase) ? ScriptMachine.Mas : ScriptMachine.Gpl;
        var entry = args.Length > 3 && int.TryParse(args[3], culture, out var e) ? e : 0;
        // UNCERTAIN: the screen palette while the text window shows (the region's; region palette 1 by default)
        var palette = Palette.Read(shared.ReadChunk(Palette.PaletteType, int.Parse(Option("--palette") ?? "1", culture))!);
        var art = TextWindowArt.Load(Open("RESOURCE.GFF"), shared);
        var bank = Option("--save") is { } save ? SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))).Banks[0] : null;
        var output = Option("--snapshot");
        return SdlRuntime.Run(() =>
        {
                using var session = new GuiSession(folder, visible: output is null);
                using var host = new TextWindowHost(art, palette, session, visible: output is null);
                var names = new WorldRegisters();
                var services = new LoggedScriptWorld(Console.WriteLine);
                var regionFile = bank is null ? null : GameFiles.RegionFileName(SavedWorld.RegionNumber(bank));
                var world = bank is null ? null : SavedWorld.Read(bank, shared,
                    GameFiles.TryOpen(folder, regionFile!), names, services);
                var machine = new ScriptMachine(new ScriptLibrary(shared), new ScriptHost(names,
                    world?.Objects ?? (IScriptObjects)new UnportedScriptObjects(), host.Window, world ?? (IScriptWorld)services,
                    new BorlandRandom().Next), bank is null ? null : SavedScriptVariables.Read(bank));
                try
                {
                    machine.Run(int.Parse(args[2], culture), entry, type);
                    Console.WriteLine("End of script.");
                }
                catch (Exception x) when (x is ScriptUnsupportedException or ScriptFatalException)
                {
                    Console.WriteLine($"Stopped: {x.Message}");
                }
                catch (OperationCanceledException)
                {
                    return 0;
                }
                if (host.Window.Buffer.Count > 0)
                {
                    Console.WriteLine($"Printed but never shown: {System.Text.Encoding.Latin1.GetString([.. host.Window.Buffer])}");
                }
                if (output is not null)
                {
                    PngWriter.WriteScreen(output, host.Capture());
                    Console.WriteLine($"{output}: the last screen");
                    return 0;
                }
                if (host.Window.TextVisible)
                {
                    try
                    {
                        host.WaitForDismiss(host.Window);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
                return 0;
        });
    }
}
