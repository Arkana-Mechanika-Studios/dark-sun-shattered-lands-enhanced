namespace DarkSun.Host.Sdl;

/// <summary>The launcher's colours: a sun-red to ochre desert at dusk, sandstone cards, ink brown text, an obsidian-red play plate.</summary>
internal static class LauncherPalette
{
    public const uint Sand = 0xFFF2DDA8;
    public const uint Ochre = 0xFFE0A24A;
    public const uint Ink = 0xFF2E1B0E;
    public const uint InkDim = 0xFF6D5535;
    public const uint Rust = 0xFF8A2410;
    public const uint RustHot = 0xFFB8391A;
    public const uint Good = 0xFF2F6A2A;
    public const uint Bad = 0xFFA32A1C;
    public const uint CardTop = 0xFFEBDAB0;
    public const uint CardBottom = 0xFFD8BE88;
    public const uint CardEdge = 0xFF6B4A28;
    public const uint PlateEdge = 0xFF8A6A3A;
    public const uint Plate = 0xFFD7BD84;
    public const uint PlateHover = 0xFFE4CD98;
    public const uint PlatePressed = 0xFFC3A468;
    public const uint Well = 0xFFF6EBCB;
    public const uint Obsidian = 0xFF2B1810;
}

// The drawing of the form: the painting (or the code-made dusk), the two cards, the plates and the text. Each plate and card looks for its art first (LauncherArt).
internal sealed partial class LauncherForm
{
    private enum State
    {
        Normal,
        Hover,
        Pressed,
        Disabled,
        Selected,
    }

    private uint[]? _background;

    /// <summary>Draws the form into a <see cref="Width"/> x <see cref="Height"/> picture of 0xAARRGGBB words.</summary>
    public void Draw(uint[] pixels)
    {
        NeedsDraw = false;
        var canvas = new LauncherCanvas(Width, Height, pixels);
        _background ??= MakeBackground();
        Array.Copy(_background, pixels, pixels.Length);
        DrawTitle(canvas);
        DrawLeftCard(canvas);
        DrawSettingsCard(canvas);
        foreach (var item in Items)
        {
            DrawItem(canvas, item);
        }
        var hint = LauncherArt.Face(LauncherArt.Italic, CaptionSize);
        const string keys = "Enter = Play     Esc = Quit     Alt+Enter = full screen";
        hint.Draw(canvas, keys, SettingsCard.X + (SettingsCard.Width - hint.Measure(keys)) / 2, 674, 0xFFD9C08A);
    }

    private static uint[] MakeBackground()
    {
        var canvas = new LauncherCanvas(Width, Height);
        if (LauncherArt.Picture("background") is { } painting)
        {
            // cover the window: the painting scaled to fill it, the overflow cut equally at both sides
            var window = (double)Width / Height;
            var shape = (double)painting.Width / painting.Height;
            var source = shape > window
                ? new LauncherRect((int)((painting.Width - painting.Height * window) / 2), 0, (int)(painting.Height * window), painting.Height)
                : new LauncherRect(0, (int)((painting.Height - painting.Width / window) / 2), painting.Width, (int)(painting.Width / window));
            canvas.Image(painting, new LauncherRect(0, 0, Width, Height), 1, source);
            return canvas.Pixels;
        }
        DrawDusk(canvas);
        return canvas.Pixels;
    }

    // the stand-in backdrop: a red sky, a low sun, three ridges of dunes and a dark band at the foot
    private static void DrawDusk(LauncherCanvas canvas)
    {
        canvas.Paint(new LauncherRect(0, 0, Width, Height), (_, y) =>
        {
            var t = y / (double)Height;
            return t < 0.52
                ? LauncherColours.Lerp(0xFF2E0A06, 0xFFA8321A, t / 0.52)
                : LauncherColours.Lerp(0xFFA8321A, 0xFFEDA94C, (t - 0.52) / 0.18);
        });
        // the sun and its glow
        const int sunX = 930;
        const int sunY = 330;
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                double dx = x - sunX, dy = y - sunY;
                var d = Math.Sqrt(dx * dx + dy * dy);
                if (d < 420)
                {
                    var glow = Math.Pow(1 - d / 420, 2.2);
                    canvas.Blend(x, y, 0xFFFFC76A, (int)(150 * glow));
                }
                if (d < 78)
                {
                    canvas.Blend(x, y, 0xFFFFE9A8, (int)(255 * Math.Clamp(78 - d, 0, 1)));
                }
            }
        }
        Ridge(canvas, 470, 26, 0.0061, 0.4, 0xFF7A2814);
        Ridge(canvas, 530, 34, 0.0044, 2.1, 0xFF4E1A0E);
        Ridge(canvas, 600, 30, 0.0052, 4.0, 0xFF2C110A);
        canvas.Paint(new LauncherRect(0, 640, Width, Height - 640), (_, y) => LauncherColours.Lerp(0xFF2C110A, 0xFF120806, y / (double)(Height - 640)));
    }

    private static void Ridge(LauncherCanvas canvas, int baseline, double amplitude, double frequency, double phase, uint colour)
    {
        for (var x = 0; x < Width; x++)
        {
            var top = baseline + amplitude * (Math.Sin(x * frequency + phase) + 0.5 * Math.Sin(x * frequency * 2.3 + phase * 1.7));
            var edge = (int)Math.Floor(top);
            canvas.Blend(x, edge, colour, (int)((1 - (top - edge)) * 255));
            canvas.Fill(new LauncherRect(x, edge + 1, 1, Height - edge - 1), colour);
        }
    }

    private static void DrawTitle(LauncherCanvas canvas)
    {
        LauncherArt.Face(LauncherArt.Display, 76).Draw(canvas, "Dark Sun", 56, 14, LauncherPalette.Sand, 3, 0xFF2A0A04);
        LauncherArt.Face(LauncherArt.Light, 27).Draw(canvas, "Shattered Lands · Enhanced", 60, 106, 0xFFF0C98A, 2, 0xFF2A0A04);
    }

    private void DrawLeftCard(LauncherCanvas canvas)
    {
        DrawCard(canvas, "card-left", LeftCard);
        var heading = LauncherArt.Face(LauncherArt.Heading, HeadingSize);
        var subheading = LauncherArt.Face(LauncherArt.Heading, SubheadingSize);
        var body = LauncherArt.Face(LauncherArt.Text, BodySize);
        var caption = LauncherArt.Face(LauncherArt.Italic, CaptionSize);
        foreach (var rule in _rules)
        {
            Rule(canvas, LeftCard.X + 32, rule, LeftCard.Width - 64);
        }
        foreach (var dot in _dots)
        {
            canvas.Round(dot, 3, LauncherPalette.RustHot);
        }
        // the first heading is the news title, the second "About this project"
        var firstHeading = true;
        foreach (var line in _lines)
        {
            switch (line.Style)
            {
                case Style.Heading when firstHeading:
                    firstHeading = false;
                    heading.Draw(canvas, line.Text, line.X, line.Y, LauncherPalette.Ink);
                    break;
                case Style.Heading:
                    subheading.Draw(canvas, line.Text, line.X, line.Y, LauncherPalette.Ink);
                    break;
                case Style.Body:
                    body.Draw(canvas, line.Text, line.X, line.Y, LauncherPalette.Ink);
                    break;
                default:
                    caption.Draw(canvas, line.Text, line.X, line.Y, LauncherPalette.InkDim);
                    break;
            }
        }
    }

    private void DrawSettingsCard(LauncherCanvas canvas)
    {
        DrawCard(canvas, "card-settings", SettingsCard);
        LauncherArt.Face(LauncherArt.Heading, 30).Draw(canvas, "Settings", ContentX, SettingsCard.Y + 20, LauncherPalette.Ink);
        Rule(canvas, ContentX, SettingsCard.Y + 72 + 40 + 10, ContentWidth);
        var small = LauncherArt.Face(LauncherArt.Text, 17);
        var caption = LauncherArt.Face(LauncherArt.Italic, 16);
        if (CurrentTab == LauncherTab.General)
        {
            Section(canvas, "GAME INSTALLATION", 176);
            var well = new LauncherRect(ContentX, 208, 300, RowHeight);
            DrawPlate(canvas, "plate-stone", well, State.Normal, 8, LauncherPalette.Well, LauncherPalette.PlateEdge);
            var folder = Folder ?? "(no folder chosen)";
            small.Draw(canvas, small.Fit(folder, well.Width - 24, middle: true), well.X + 12, well.Y + (well.Height - small.LineHeight) / 2, FolderValid ? LauncherPalette.Ink : LauncherPalette.InkDim);
            DrawStatus(canvas);
            Section(canvas, "DISPLAY", 302);
            Section(canvas, "GAMEPLAY", GameplayRowY - 28);
            var fixes = Core.OriginalFixes.All.Count;
            caption.Draw(canvas, caption.Fit($"Classic keeps the original's bugs; Fixed corrects {fixes} of them. A saved game keeps its own.", ContentWidth),
                ContentX, GameplayRowY + RowHeight + 8, LauncherPalette.InkDim);
        }
        else if (CurrentTab == LauncherTab.Sound)
        {
            Section(canvas, "SOUND & MUSIC", 176);
            Section(canvas, "MT-32 ROMS", RomFieldY - 30);
            var well = new LauncherRect(ContentX, RomFieldY, 300, RowHeight);
            DrawPlate(canvas, "plate-stone", well, State.Normal, 8, LauncherPalette.Well, LauncherPalette.PlateEdge);
            var roms = Roms;
            var shown = RomFolder + (Settings.Mt32Roms is null ? " (default)" : "");
            small.Draw(canvas, small.Fit(shown, well.Width - 24, middle: true), well.X + 12, well.Y + (well.Height - small.LineHeight) / 2, roms is not null ? LauncherPalette.Ink : LauncherPalette.InkDim);
            DrawRomStatus(canvas, roms, RomFieldY + RowHeight + 8);
            var y = RomFieldY + RowHeight + 8 + 34;
            const string notes = "Automatic plays the music on the emulated MT-32 when your ROMs are found, else on Windows' General MIDI synthesizer (on Linux, the FM synthesizer). No ROM comes with the program: use copies of a module you own. Default is the MT32_ROMS folder beside the program.";
            foreach (var line in caption.Wrap(notes, ContentWidth))
            {
                caption.Draw(canvas, line, ContentX, y, LauncherPalette.InkDim);
                y += caption.LineHeight;
            }
        }
        else if (CurrentTab == LauncherTab.Mods)
        {
            DrawModsPage(canvas);
        }
        else
        {
            Section(canvas, "SWITCHES", 176);
            var y = 208 + 4 * (RowHeight + 6) + 4;
            const string notes = "Frame ticks are the ticks of the game's 96 Hz clock between two pictures of the world: fewer is smoother. Integer scaling keeps every pixel the same size; the 4:3 aspect stretches the picture to the shape of the original's monitors. In the game, Alt+Enter toggles fullscreen.";
            foreach (var line in caption.Wrap(notes, ContentWidth))
            {
                caption.Draw(canvas, line, ContentX, y, LauncherPalette.InkDim);
                y += caption.LineHeight;
            }
            Section(canvas, "SETTINGS FILE", y + 12);
            y += 12 + 28;
            small.Draw(canvas, small.Fit(SettingsPath, ContentWidth, middle: true), ContentX, y, LauncherPalette.Ink);
            caption.Draw(canvas, "Play and Save and quit write it; Esc leaves it as it was.", ContentX, y + small.LineHeight + 2, LauncherPalette.InkDim);
        }
    }

    private static string TabId(LauncherTab tab) => "tab-" + tab.ToString().ToLowerInvariant();

    // as the game folder's line: found (which module), not found, or the folder just refused
    private void DrawRomStatus(LauncherCanvas canvas, Mt32RomFiles? roms, int y)
    {
        var strong = LauncherArt.Face(LauncherArt.Strong, 17);
        var small = LauncherArt.Face(LauncherArt.Text, 16);
        var (label, colour, text) = RomMessage is { } refused ? ("Not taken.", LauncherPalette.Bad, " " + refused)
            : roms is not null ? ("Found", LauncherPalette.Good, $" - {roms.Module} ROMs: the music plays as on a Roland module.")
            : ("Not found.", LauncherPalette.Bad, " Put your own MT-32 ROM files here (see MT32_ROMS\\README.txt).");
        var at = strong.Draw(canvas, label, ContentX, y, colour);
        small.Draw(canvas, small.Fit(text, ContentX + ContentWidth - at), at, y + 1, LauncherPalette.InkDim);
    }

    private void DrawStatus(LauncherCanvas canvas)
    {
        var strong = LauncherArt.Face(LauncherArt.Strong, 17);
        var small = LauncherArt.Face(LauncherArt.Text, 16);
        const int y = 254;
        if (FolderValid && ExecutableSupported)
        {
            var x = strong.Draw(canvas, "Found", ContentX, y, LauncherPalette.Good);
            small.Draw(canvas, " - the game files are there.", x, y + 1, LauncherPalette.InkDim);
            return;
        }
        var label = FolderValid ? "Other version." : "Not found.";
        var lines = small.Wrap(label + " " + Message, ContentWidth);
        var at = strong.Draw(canvas, label, ContentX, y, LauncherPalette.Bad);
        small.Draw(canvas, lines[0].Substring(label.Length), at, y + 1, LauncherPalette.InkDim);
        for (var i = 1; i < Math.Min(lines.Count, 2); i++)
        {
            small.Draw(canvas, small.Fit(lines[i], ContentWidth), ContentX, y + i * (small.LineHeight + 1), LauncherPalette.InkDim);
        }
    }

    private static void Section(LauncherCanvas canvas, string text, int y)
    {
        var face = LauncherArt.Face(LauncherArt.Heading, 15);
        var end = face.Draw(canvas, text, ContentX, y, LauncherPalette.Rust);
        canvas.HLine(end + 12, y + face.LineHeight / 2, ContentX + ContentWidth - end - 12, LauncherPalette.PlateEdge, 140);
    }

    // a thin rule with a small diamond in the middle
    private static void Rule(LauncherCanvas canvas, int x, int y, int width)
    {
        canvas.HLine(x, y, width, LauncherPalette.PlateEdge, 150);
        canvas.Round(new LauncherRect(x + width / 2 - 3, y - 3, 7, 7), 1, LauncherPalette.Rust, 0, 200);
    }

    private static void DrawCard(LauncherCanvas canvas, string art, LauncherRect r)
    {
        canvas.Shadow(r, 16, 14, 8, 150);
        if (LauncherArt.Picture(art) is { } image)
        {
            if (LauncherArt.Slice(art) is { } slice)
            {
                canvas.NineSlice(image, slice, r);
            }
            else
            {
                canvas.Image(image, r);
            }
            return;
        }
        canvas.Round(r, 16, y => LauncherColours.Lerp(LauncherPalette.CardTop, LauncherPalette.CardBottom, y / (double)r.Height));
        canvas.Round(r, 16, LauncherPalette.CardEdge, 2);
        canvas.Round(r.Inset(7), 11, 0xFFA07840, 1, 110);
    }

    private void DrawItem(LauncherCanvas canvas, Item item)
    {
        var enabled = item.Enabled();
        var state = !enabled ? State.Disabled
            : ReferenceEquals(item, _pressed) ? State.Pressed
            : item.Kind == LauncherKind.Tab && item.Id == TabId(CurrentTab) ? State.Selected
            : ReferenceEquals(item, _hover) ? State.Hover
            : State.Normal;
        var bounds = item.Bounds;
        switch (item.Kind)
        {
            case LauncherKind.Play:
                DrawPlay(canvas, item, state);
                break;
            case LauncherKind.Link:
                DrawLink(canvas, item, state);
                break;
            case LauncherKind.Tab:
                DrawPlate(canvas, "plate-small", bounds, state, 9, state == State.Selected ? LauncherPalette.Obsidian : null, state == State.Selected ? LauncherPalette.Ochre : LauncherPalette.PlateEdge);
                var tab = LauncherArt.Face(LauncherArt.Heading, 16);
                var tabLabel = item.Label();
                tab.Draw(canvas, tabLabel, bounds.X + (bounds.Width - tab.Measure(tabLabel)) / 2, bounds.Y + (bounds.Height - tab.LineHeight) / 2,
                    state == State.Selected ? LauncherPalette.Sand : LauncherPalette.Ink);
                break;
            case LauncherKind.Row:
                DrawPlate(canvas, "plate-small", bounds, state, 9, null, LauncherPalette.PlateEdge);
                DrawRow(canvas, item, state);
                break;
            default:
                DrawPlate(canvas, "plate-small", bounds, state, 9, null, LauncherPalette.PlateEdge);
                var strong = LauncherArt.Face(LauncherArt.Strong, 19);
                var label = item.Label();
                strong.Draw(canvas, label, bounds.X + (bounds.Width - strong.Measure(label)) / 2, bounds.Y + (bounds.Height - strong.LineHeight) / 2, state == State.Disabled ? LauncherPalette.InkDim : LauncherPalette.Ink);
                break;
        }
    }

    private static void DrawRow(LauncherCanvas canvas, Item item, State state)
    {
        var strong = LauncherArt.Face(LauncherArt.Strong, 18);
        var bounds = item.Bounds;
        var value = item.Value() ?? "";
        var shown = value switch { "on" => "On", "off" => "Off", _ => value };
        var colour = value switch { "on" => LauncherPalette.Good, "off" => LauncherPalette.InkDim, _ => LauncherPalette.Rust };
        var valueWidth = strong.Measure(shown);
        var top = bounds.Y + (bounds.Height - strong.LineHeight) / 2;
        strong.Draw(canvas, strong.Fit(item.Label(), bounds.Width - 28 - valueWidth - 8), bounds.X + 14, top, state == State.Disabled ? LauncherPalette.InkDim : LauncherPalette.Ink);
        strong.Draw(canvas, shown, bounds.Right - 14 - valueWidth, top, colour);
    }

    private static void DrawLink(LauncherCanvas canvas, Item item, State state)
    {
        var face = LauncherArt.Face(LauncherArt.Strong, BodySize);
        var enabled = state != State.Disabled;
        var colour = !enabled ? LauncherPalette.Ink : state is State.Hover or State.Pressed ? LauncherPalette.RustHot : LauncherPalette.Rust;
        face.Draw(canvas, item.Label(), item.X, item.Y, colour);
        if (enabled)
        {
            canvas.HLine(item.X, item.Y + face.LineHeight + 1, item.W, colour, state == State.Normal ? 130 : 255);
        }
    }

    private static void DrawPlay(LauncherCanvas canvas, Item item, State state)
    {
        var r = item.Bounds;
        var art = state == State.Pressed && LauncherArt.Picture("plate-red-pressed") is not null ? "plate-red-pressed"
            : state == State.Hover && LauncherArt.Picture("plate-red-hover") is not null ? "plate-red-hover"
            : "plate-red";
        canvas.Shadow(r, 16, 10, 6, 140);
        if (LauncherArt.Picture(art) is { } image && LauncherArt.Slice(art) is { } slice)
        {
            canvas.NineSlice(image, slice, r);
        }
        else
        {
            var (top, bottom, edge) = state switch
            {
                State.Disabled => (0xFF4E403Au, 0xFF30251Fu, 0xFF76665Au),
                State.Pressed => (0xFF7A1F10u, 0xFF3A0C06u, 0xFFC98A38u),
                State.Hover => (0xFFC03C22u, 0xFF6A180Du, 0xFFF2BC62u),
                _ => (0xFFA8301Au, 0xFF5A130Bu, LauncherPalette.Ochre),
            };
            canvas.Round(r, 16, y => LauncherColours.Lerp(top, bottom, y / (double)r.Height));
            canvas.Round(r, 16, edge, 3);
            canvas.Round(r.Inset(8), 10, edge, 1, 90);
        }
        var face = LauncherArt.Face(LauncherArt.Display, 40);
        var label = item.Label();
        var shift = state == State.Pressed ? 2 : 0;
        var x = r.X + (r.Width - face.Measure(label)) / 2;
        var y = r.Y + (r.Height - face.LineHeight) / 2 + shift;
        if (state == State.Disabled)
        {
            face.Draw(canvas, label, x, y, 0xFF9C8A76);
        }
        else
        {
            face.Draw(canvas, label, x, y, LauncherPalette.Sand, 2, 0xFF2A0A04);
        }
    }

    // a sandstone plate: its art, sliced, or the code-made one (an optional fill replaces the state's)
    private static void DrawPlate(LauncherCanvas canvas, string art, LauncherRect r, State state, int radius, uint? fill, uint edge)
    {
        var name = state switch
        {
            State.Hover when LauncherArt.Picture(art + "-hover") is not null => art + "-hover",
            State.Pressed when LauncherArt.Picture(art + "-pressed") is not null => art + "-pressed",
            _ => art,
        };
        if (fill is null && LauncherArt.Picture(name) is { } image && LauncherArt.Slice(name) is { } slice)
        {
            canvas.NineSlice(image, slice, r);
            return;
        }
        var colour = fill ?? state switch
        {
            State.Hover => LauncherPalette.PlateHover,
            State.Pressed => LauncherPalette.PlatePressed,
            State.Disabled => 0xFFCDBB95,
            _ => LauncherPalette.Plate,
        };
        canvas.Round(r, radius, y => LauncherColours.Shade(colour, 0.10 - 0.18 * y / r.Height));
        canvas.Round(r, radius, state == State.Disabled ? 0xFFA89472 : edge, 1);
    }
}
