namespace DarkSun.Host.Sdl;

// The left card: what is new, about the project, the problem report and the rights notice. Laid out once from the release notes; the drawing replays the lines.
internal sealed partial class LauncherForm
{
    private const string AboutText = "A free, open-source, fan-made enhanced version of Dark Sun: Shattered Lands. You need your own copy of the game: nothing from it is included, and the program only reads your installation.";
    private const string BuiltInNews = "Plays Dark Sun: Shattered Lands natively, without DOSBox, from your own copy.";
    private const string RightsNotice = "Dark Sun: Shattered Lands (c) 1993 SSI / TSR. Dark Sun is a trademark of its owner. This is an unofficial fan project, not affiliated with or endorsed by them.";

    /// <summary>The most lines one item of the news takes.</summary>
    private const int NewsLines = 2;

    /// <summary>The text styles of the launcher's left card: heading, body and caption.</summary>
    internal enum Style
    {
        Heading,
        Body,
        Caption,
    }

    /// <summary>A line of the left card: its style, its text and where it goes.</summary>
    internal sealed record Line(Style Style, string Text, int X, int Y);

    private readonly List<Line> _lines = [];
    private readonly List<LauncherRect> _dots = [];
    private readonly List<int> _rules = [];

    /// <summary>The lines of the left card (the tests read them).</summary>
    internal IReadOnlyList<Line> Lines => _lines;

    internal const int BodySize = 19;
    internal const int HeadingSize = 22;
    internal const int SubheadingSize = 19;
    internal const int CaptionSize = 15;

    private void BuildLeftCard()
    {
        var x = LeftCard.X + 32;
        var width = LeftCard.Width - 64;
        var heading = LauncherArt.Face(LauncherArt.Heading, HeadingSize);
        var subheading = LauncherArt.Face(LauncherArt.Heading, SubheadingSize);
        var body = LauncherArt.Face(LauncherArt.Text, BodySize);
        var caption = LauncherArt.Face(LauncherArt.Italic, CaptionSize);
        var linkHeight = body.LineHeight + 4;

        // the bottom block first, anchored to the card's foot: the rights notice, the problem report, about
        var rights = caption.Wrap(RightsNotice, width);
        var about = body.Wrap(AboutText, width);
        var communityRows = _context.CommunityLinks.Count;
        var total = subheading.LineHeight + 6 + about.Count * body.LineHeight + 10 + linkHeight + caption.LineHeight + communityRows * linkHeight + 26 + rights.Count * caption.LineHeight;
        var aboutTop = LeftCard.Bottom - 26 - total;

        // the news above it
        var y = LeftCard.Y + 26;
        _lines.Add(new Line(Style.Heading, "What's new in " + _context.Version, x, y));
        y += heading.LineHeight + 10;
        var limit = aboutTop - 22 - (_context.ReleaseNotesPath is null ? 0 : linkHeight + 4);
        var items = _context.ReleaseNotes is { } notes && LauncherReleaseNotes.Items(notes) is { Count: > 0 } found ? found : [BuiltInNews];
        foreach (var item in items)
        {
            var lines = body.Wrap(item, width - 22);
            if (lines.Count > NewsLines)
            {
                lines = [lines[0], body.Fit(string.Join(" ", lines.Skip(1)), width - 22)];
            }
            var height = lines.Count * body.LineHeight + 6;
            if (y + height > limit)
            {
                break;
            }
            _dots.Add(new LauncherRect(x + 2, y + body.LineHeight / 2 - 3, 7, 7));
            foreach (var line in lines)
            {
                _lines.Add(new Line(Style.Body, line, x + 22, y));
                y += body.LineHeight;
            }
            y += 6;
        }
        if (_context.ReleaseNotesPath is { } notesPath)
        {
            AddLink("notes", "All release notes", x, y + 2, () => _context.Open(notesPath), () => true);
        }

        // about, the problem report, the rights notice
        y = aboutTop;
        _rules.Add(y - 12);
        _lines.Add(new Line(Style.Heading, "About this project", x, y));
        y += subheading.LineHeight + 6;
        foreach (var line in about)
        {
            _lines.Add(new Line(Style.Body, line, x, y));
            y += body.LineHeight;
        }
        y += 10;
        AddLink("problems", "Something broken? Make a problem report", x, y, () => _context.ProblemsPath is { } path && _context.Open(path), () => _context.ProblemsPath is not null);
        y += linkHeight;
        _lines.Add(new Line(Style.Caption, "In the game, Ctrl+F12 makes one at once.", x, y));
        y += caption.LineHeight;
        foreach (var (label, url) in _context.CommunityLinks)
        {
            AddLink("community-" + label.ToLowerInvariant().Replace(' ', '-'), label, x, y, () => _context.Open(url), () => true);
            y += linkHeight;
        }
        y += 26;
        _rules.Add(y - 13);
        foreach (var line in rights)
        {
            _lines.Add(new Line(Style.Caption, line, x, y));
            y += caption.LineHeight;
        }
    }

    // a link is a line of text the pointer can click; its plate is only the underline
    private void AddLink(string id, string text, int x, int y, Func<bool> open, Func<bool> enabled)
    {
        var body = LauncherArt.Face(LauncherArt.Strong, BodySize);
        _items.Add(new Item(id, x, y, body.Measure(text), body.LineHeight + 4, LauncherKind.Link, null, () => text, () => null, () => open(), enabled));
    }
}
