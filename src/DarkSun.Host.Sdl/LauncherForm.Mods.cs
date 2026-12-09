using System.Globalization;
using DarkSun.Content;

namespace DarkSun.Host.Sdl;

// The Mods page of the settings card: the folders of the mods folder, each turned on or off, the ones on in their order (a later one wins), the folder opened and read again.
internal sealed partial class LauncherForm
{
    /// <summary>The mod rows a page of the Mods tab shows.</summary>
    internal const int ModRows = 5;

    private const int ModButtonWidth = 60;
    private const int ModRowWidth = ContentWidth - 2 * (ModButtonWidth + 8);

    /// <summary>The y of the Mods page's buttons (open the folder, read it again, the pages of the list).</summary>
    internal const int ModButtonsY = 208 + ModRows * (RowHeight + 6);

    private IReadOnlyList<string> _availableMods = [];
    private int _modPage;

    /// <summary>The mods folder the game reads (the settings' <c>modsFolder</c>, else <c>mods</c> beside the program).</summary>
    public string ModsFolder => Settings.EffectiveModsFolder;

    /// <summary>The mods the list shows: those turned on, in their order (a name whose folder is gone too, so it can be turned off), then the others of the folder.</summary>
    public IReadOnlyList<string> ModList =>
        [.. Settings.Mods, .. _availableMods.Where(m => !Settings.Mods.Contains(m, StringComparer.OrdinalIgnoreCase))];

    /// <summary>Reads the mods folder again (the player added or removed a folder while the launcher was open).</summary>
    public void RescanMods()
    {
        _availableMods = GameMods.Available(ModsFolder);
        _modPage = Math.Clamp(_modPage, 0, Math.Max(0, (ModList.Count - 1) / ModRows));
        NeedsDraw = true;
    }

    /// <summary>Whether the mod is on.</summary>
    public bool ModOn(string name) => Settings.Mods.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Turns a mod on (last in the order) or off.</summary>
    public void ToggleMod(string name)
    {
        Settings.Mods = ModOn(name) ? [.. Settings.Mods.Where(m => !m.Equals(name, StringComparison.OrdinalIgnoreCase))] : [.. Settings.Mods, name];
        NeedsDraw = true;
    }

    /// <summary>Moves a mod that is on one place earlier (-1) or later (+1) in the order.</summary>
    public void MoveMod(string name, int step)
    {
        var list = Settings.Mods.ToList();
        var at = list.FindIndex(m => m.Equals(name, StringComparison.OrdinalIgnoreCase));
        var to = at + step;
        if (at < 0 || to < 0 || to >= list.Count)
        {
            return;
        }
        (list[at], list[to]) = (list[to], list[at]);
        Settings.Mods = list;
        NeedsDraw = true;
    }

    // the mod of a row of the page shown, or null
    private string? ModAt(int row) => ModList.ElementAtOrDefault(_modPage * ModRows + row);

    private bool CanMove(int row, int step) =>
        ModAt(row) is { } name && Settings.Mods.ToList().FindIndex(m => m.Equals(name, StringComparison.OrdinalIgnoreCase)) is var at && at >= 0 && at + step >= 0
        && at + step < Settings.Mods.Count;

    private string ModLabel(int row)
    {
        if (ModAt(row) is not { } name)
        {
            return "";
        }
        var order = Settings.Mods.ToList().FindIndex(m => m.Equals(name, StringComparison.OrdinalIgnoreCase));
        var missing = !_availableMods.Contains(name, StringComparer.OrdinalIgnoreCase) ? " (not found)" : "";
        return order >= 0 ? (order + 1).ToString(CultureInfo.InvariantCulture) + ". " + name + missing : name + missing;
    }

    private void BuildModsPage()
    {
        _availableMods = GameMods.Available(ModsFolder);
        for (var row = 0; row < ModRows; row++)
        {
            var r = row;
            var y = 208 + row * (RowHeight + 6);
            _items.Add(new Item($"mod-{row}", ContentX, y, ModRowWidth, RowHeight, LauncherKind.Row, LauncherTab.Mods, () => ModLabel(r),
                () => ModAt(r) is { } name ? ModOn(name) ? "on" : "off" : null, () => { if (ModAt(r) is { } name) { ToggleMod(name); } }, () => true, () => ModAt(r) is not null));
            _items.Add(new Item($"mod-{row}-up", ContentX + ModRowWidth + 8, y, ModButtonWidth, RowHeight, LauncherKind.Button, LauncherTab.Mods, () => "Up", () => null,
                () => { if (ModAt(r) is { } name) { MoveMod(name, -1); } }, () => CanMove(r, -1), () => ModAt(r) is not null));
            _items.Add(new Item($"mod-{row}-down", ContentX + ModRowWidth + 16 + ModButtonWidth, y, ModButtonWidth, RowHeight, LauncherKind.Button, LauncherTab.Mods, () => "Down", () => null,
                () => { if (ModAt(r) is { } name) { MoveMod(name, 1); } }, () => CanMove(r, 1), () => ModAt(r) is not null));
        }
        Add(LauncherTab.Mods, "mods-open", ContentX, ModButtonsY, 170, RowHeight, LauncherKind.Button, () => "Open folder", () => null, OpenModsFolder);
        Add(LauncherTab.Mods, "mods-rescan", ContentX + 178, ModButtonsY, 110, RowHeight, LauncherKind.Button, () => "Rescan", () => null, RescanMods);
        _items.Add(new Item("mods-previous", ContentX + 296, ModButtonsY, 112, RowHeight, LauncherKind.Button, LauncherTab.Mods, () => "Previous", () => null,
            () => { _modPage--; NeedsDraw = true; }, () => _modPage > 0, () => ModList.Count > ModRows));
        _items.Add(new Item("mods-next", ContentX + 416, ModButtonsY, 112, RowHeight, LauncherKind.Button, LauncherTab.Mods, () => "Next", () => null,
            () => { _modPage++; NeedsDraw = true; }, () => (_modPage + 1) * ModRows < ModList.Count, () => ModList.Count > ModRows));
    }

    // the folder is made when it is missing, so the player has a place to put the first mod
    private void OpenModsFolder()
    {
        try
        {
            Directory.CreateDirectory(ModsFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        _context.Open(ModsFolder);
    }

    private void DrawModsPage(LauncherCanvas canvas)
    {
        var small = LauncherArt.Face(LauncherArt.Text, 17);
        var caption = LauncherArt.Face(LauncherArt.Italic, 16);
        Section(canvas, "MODS", 176);
        if (ModList.Count == 0)
        {
            small.Draw(canvas, "No mods yet.", ContentX, 214, LauncherPalette.InkDim);
        }
        var y = ModButtonsY + RowHeight + 10;
        small.Draw(canvas, small.Fit(ModsFolder, ContentWidth, middle: true), ContentX, y, LauncherPalette.Ink);
        y += small.LineHeight + 4;
        const string notes = "Each mod is a folder of game files with the game's names. A GFF file replaces only the parts it holds; a later mod wins over an earlier one. Your game folder is never changed.";
        foreach (var line in caption.Wrap(notes, ContentWidth))
        {
            caption.Draw(canvas, line, ContentX, y, LauncherPalette.InkDim);
            y += caption.LineHeight;
        }
    }
}
