using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.Frontend;
using DarkSun.Persistence;
using Xunit.Abstractions;
using DarkSun.Core.Text;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays oracle/contracts/frontend/save-load-and-queued-cancel.json: the save selector opens,
/// its 2057 confirmation runs cleanup, the local save and the disk writer, the load selector opens and its 2057 confirmation runs cleanup, the local load and
/// the disk reader, and a queued Escape key closes a third load selector. Each step is compared with the checkpoint after it: the selector's rows (load flag,
/// base and selected slot, the length and SHA-256 of every filename and caption) and the control states of the window; the local calls and the disk
/// service's order. The private SAVE01 is a copy in a temporary folder; its bytes are the C# writer's own.
/// </summary>
public sealed class FrontSaveReplayTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "front-save-replay-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class Recording : ISaveMenuScreen
    {
        public List<(int Control, int State)> States { get; } = [];

        public string Edit { get; private set; } = "";

        public void Opened(bool load)
        {
        }

        public void Closed()
        {
        }

        public void ControlState(int control, int state) => States.Add((control, state));

        public void SlotText(int slot, string caption)
        {
        }

        public void SetEditText(string text) => Edit = text;

        public string GetEditText() => Edit;

        public void FocusEdit()
        {
        }

        public void Refresh()
        {
        }
    }

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.Latin1.GetBytes(text)));

    private static void Compare(List<string> failures, string name, object original, object actual)
    {
        if (!Equals(original, actual))
        {
            failures.Add($"{name}: original {original}, C# {actual}");
        }
    }

    private static List<string> CompareMenu(SaveMenu menu, JsonObject state)
    {
        var failures = new List<string>();
        var projected = state["save_menu"]!.AsObject();
        Compare(failures, "load_flag", projected["load_flag"]!.GetValue<int>(), menu.LoadFlag ? 1 : 0);
        Compare(failures, "base_slot", projected["base_slot"]!.GetValue<int>(), menu.BaseSlot);
        Compare(failures, "selected_slot", projected["selected_slot"]!.GetValue<int>(), menu.SelectedSlot);
        foreach (var row in projected["records"]!.AsArray())
        {
            var index = row!["index"]!.GetValue<int>();
            foreach (var (field, text) in new[] { ("filename", menu.Filename(index)), ("caption", menu.Caption(index)) })
            {
                Compare(failures, $"records[{index}].{field}.length", row[field]!["length"]!.GetValue<int>(), text.Length);
                Compare(failures, $"records[{index}].{field}.sha256", row[field]!["sha256"]!.GetValue<string>(), Sha(text));
            }
        }
        return failures;
    }

    // the window's button_set_state rows of the calls from first to last sequence
    private static List<(int Control, int State)> ExpectedStates(Step6Case loaded, int first, int last) =>
        [.. loaded.Calls
            .Where(c => c!["sequence"]!.GetValue<int>() >= first && c["sequence"]!.GetValue<int>() <= last && c["name"]!.GetValue<string>() == "button_set_state")
            .Select(c => (c!["argument_words"]![2]!.GetValue<int>(), c["argument_words"]![4]!.GetValue<int>()))];

    [Fact]
    public void TheSaveAndLoadSelectorsRunTheirConfirmationsAndTheQueuedEscapeCancels()
    {
        var folder = GameDirectory.Locate();
        var save = CombatTurnsReplayTests.Save();
        if (folder is null || save is null)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var (loaded, reason) = Step6Case.Frontend("save-load-and-queued-cancel.json", folder, save);
        if (loaded is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var states = loaded.States;
        var gpl = GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")));
        var resources = new GameResources(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "SEGOBJEX.GFF"))));
        GffArchive? Region(int number) =>
            File.Exists(Path.Combine(folder, $"RGN{number:X2}.GFF")) ? GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, $"RGN{number:X2}.GFF"))) : null;
        var game = GameLoad.Restore(SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))), gpl, Region, resources);

        // the private SAVE01: the party save, in a folder of its own
        Directory.CreateDirectory(_folder);
        File.Copy(save, Path.Combine(_folder, "SAVE01.SAV"));
        var slots = new SaveSlots(_folder);
        var loads = 0;
        var disk = new SaveMenuDisk(slots, game.World, game.Banks, (_, _) =>
        {
            loads++;
            return true;
        }, "C:\\");
        var screen = new Recording();
        var menu = new SaveMenu(disk, screen);
        // the capture starts after a natural load of slot 0: its record holds the path
        menu.SetFilename(0, "C:\\SAVE01.SAV");
        var failures = new List<string>();
        var prep = loaded.Root["controlled_preparations"]!.AsArray().Select(p => p!.AsObject()).ToArray();

        void Check(string step, int checkpoint, JsonObject? preparation, int? first = null, int? last = null)
        {
            var differences = CompareMenu(menu, states[checkpoint]);
            var from = preparation?["first_call_sequence"]!.GetValue<int>() ?? first!.Value;
            var to = preparation?["last_call_sequence"]!.GetValue<int>() ?? last!.Value;
            var expected = ExpectedStates(loaded, from, to);
            if (!expected.SequenceEqual(screen.States))
            {
                differences.Add($"control states: original [{string.Join(' ', expected.Select(e => $"{e.Control}:{e.State}"))}], C# [{string.Join(' ', screen.States.Select(e => $"{e.Control}:{e.State}"))}]");
            }
            screen.States.Clear();
            output.WriteLine($"{step}: {(differences.Count == 0 ? "every modelled cell equals checkpoint " + checkpoint : string.Join("; ", differences))}");
            failures.AddRange(differences.Select(d => $"{step}: {d}"));
        }

        // 0: the save selector opens
        menu.OpenSave();
        Check("save selector opens", 2, prep[0]);
        // 1: the callback's 2057 confirmation: cleanup, menu_save, save_to_disk
        menu.Calls.Clear();
        menu.Callback(GuiMessage.Of(2, 2057));
        Check("save confirmation", 4, prep[1]);
        Compare(failures, "save local calls", "save_dialog_callback,save_dialog_cleanup,menu_save,save_to_disk", string.Join(',', menu.Calls));
        var saved = slots.Read("SAVE01.SAV");
        Compare(failures, "SAVE01 is a saved game with 60 blocks of bank 0", 60, saved?.Banks[0].Blocks.Count ?? 0);
        // 2: the load selector reopens over the written file
        menu.OpenLoad();
        Check("load selector reopens", 6, prep[2]);
        // 3: the load confirmation: cleanup, menu_load, load_from_disk
        menu.Calls.Clear();
        menu.Callback(GuiMessage.Of(2, 2057));
        Check("load confirmation", 8, prep[3]);
        Compare(failures, "load local calls", "save_dialog_callback,save_dialog_cleanup,menu_load,load_from_disk", string.Join(',', menu.Calls));
        Compare(failures, "the disk reader ran once", 1, loads);
        // 4: a third load selector opens; 5: the queued Escape is dispatched to the callback and closes it
        menu.OpenLoad();
        Check("third load selector opens", 10, null, 64, 91);
        menu.Calls.Clear();
        var escape = loaded.Calls.First(c => c!["name"]!.GetValue<string>() == "gui_dispatch_message")!["argument_words"]!.AsArray().Select(w => w!.GetValue<int>()).ToArray();
        menu.Callback(GuiMessage.Of(escape));
        Check("queued Escape", 16, null, 97, 104);
        Compare(failures, "cancel local calls", "save_dialog_callback,save_dialog_cleanup", string.Join(',', menu.Calls));
        Assert.False(menu.IsOpen);

        output.WriteLine("NOT REPLAYABLE: the private SAVE01 hash change (5c0cee48.. -> 81635d43..): the original's bank 0 holds its running clock and engine state; the C# file is the "
            + $"loaded party written again (size {new FileInfo(Path.Combine(_folder, "SAVE01.SAV")).Length}, the original's 51722), checked block by block in FrontSaveTests; "
            + ("the gui_poll_message of the " + OriginalText.Get(OriginalMessage.SavingGame) + " line and the window segments (presentation)"));
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
