using System.Text;
using DarkSun.Core;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The Fixed mode's corrections in the presentation (<see cref="OriginalFixes"/>): each one checked in both modes, the Classic mode keeping the original's step and the
/// Fixed mode correcting it. The catalogue and the `// FIX(id)` markers are reconciled by a tool of the maintainers (not published)
/// </summary>
public sealed class OriginalFixesTests
{
    private static string Justified(GameplayMode mode)
    {
        // a line that starts with spaces after a line feed, then a last word too wide for the line: the justify step takes the spaces out of the line's width (which
        // wraps) and looks for the end of the first word past the text's zero
        var rig = new TextRig(40, 40);
        rig.Context.Source = new TextPointer(TextRig.Bytes("ab\n  cdefghijklmn\0"), 0);
        rig.Context.Alignment = 3;
        rig.Engine.Mode = mode;
        rig.Engine.DrawWrappedText(0);
        return rig.Sink.Text;
    }

    [Fact]
    public void AJustifiedLineReadsPastTheTextsEndInClassicAndStopsAtItInFixed()
    {
        Assert.Equal("ab  cdefghijklmn\0cdefghijklmn", Justified(GameplayMode.Classic));
        Assert.Equal("ab  cdefghijklmncdefghijklmn", Justified(GameplayMode.Fixed));
    }

    private sealed class Input : ITextWindowInput
    {
        public List<int> Pages { get; } = [];

        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window)
        {
            // the first menu is paged down once; the second is answered at once
            if (Pages.Count == 0)
            {
                window.PageMenu(1);
            }
            Pages.Add(window.MenuPage);
            return 1;
        }
    }

    [Fact]
    public void TheMenuPagingPositionIsKeptBetweenMenusInClassicAndResetInFixed()
    {
        foreach (var (mode, second) in new[] { (GameplayMode.Classic, 5), (GameplayMode.Fixed, 0) })
        {
            var input = new Input();
            var window = new TextWindow(input) { Mode = mode };
            for (var menu = 0; menu < 2; menu++)
            {
                window.AddLine(Encoding.Latin1.GetBytes("T"));
                for (var i = 0; i < 10; i++)
                {
                    window.AddLine(Encoding.Latin1.GetBytes($"i{i}"));
                }
                window.ShowMenu();
            }
            // the second menu's paging position is the first menu's in Classic, its own first page in Fixed
            Assert.Equal([5, second], input.Pages);
        }
    }
}
