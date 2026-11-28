using System.Text.RegularExpressions;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The release notes as the launcher shows them: the items ("- " lines) of the notes' sections up to "Getting started",
/// each reduced to its bold lead when it has one ("- **Crash when the map opens** (...). The seasonal ..." gives
/// "Crash when the map opens"), else to its first sentence (up to a colon when it has one). An item may continue on the indented lines under it.
/// </summary>
// DIVERGENCE: not in the original (the DOS game had no launcher); adapted from the same studio's earlier launcher (GPL-3.0)
internal static partial class LauncherReleaseNotes
{
    private static readonly string[] EndSections = ["getting started", "files", "install"];

    public static IReadOnlyList<string> Items(string markdown)
    {
        var raw = new List<string>();
        foreach (var source in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = source.Trim();
            if (line.StartsWith('#') && EndSections.Any(e => line.TrimStart('#').Trim().StartsWith(e, StringComparison.OrdinalIgnoreCase)))
            {
                break;
            }
            if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                raw.Add(line[2..].Trim());
            }
            else if (raw.Count > 0 && raw[^1].Length > 0 && line.Length > 0 && char.IsWhiteSpace(source[0]))
            {
                raw[^1] += " " + line;
            }
            else if (line.Length == 0 || !char.IsWhiteSpace(source[0]))
            {
                // a blank line or an unindented paragraph ends the item
                raw.Add("");
            }
        }
        return [.. raw.Where(item => item.Length > 0).Select(Short)];
    }

    private static string Short(string item)
    {
        var bold = Bold().Match(item);
        if (bold.Success && bold.Index == 0)
        {
            return Plain(bold.Groups[1].Value).TrimEnd('.', ':');
        }
        var text = Plain(item);
        var end = Sentence().Match(text);
        var sentence = end.Success ? text[..(end.Index + 1)] : text;
        var colon = sentence.IndexOf(':');
        return (colon >= 8 ? sentence[..colon] : sentence).Trim().TrimEnd(',', ';');
    }

    /// <summary>Markdown emphasis, code and links reduced to their text.</summary>
    private static string Plain(string text) => Link().Replace(text, "$1").Replace("**", "").Replace("`", "").Replace("__", "").Replace("*", "");

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"^\*\*(.+?)\*\*")]
    private static partial Regex Bold();

    // the end of the first sentence: a full stop followed by a space and a capital
    [GeneratedRegex(@"[.!?](?=\s+[A-Z])")]
    private static partial Regex Sentence();
}
