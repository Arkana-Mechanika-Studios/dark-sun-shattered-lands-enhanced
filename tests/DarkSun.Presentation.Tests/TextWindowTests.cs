using DarkSun.Core.Text;
using System.Text;
using DarkSun.Content.Graphics;

namespace DarkSun.Presentation.Tests;

public sealed class TextWindowTests
{
    /// <summary>Letters 6 wide, the space 4, byte 200 zero wide (it ends a layout).</summary>
    private static Font TestFont()
    {
        var glyphs = Enumerable.Range(0, 256).Select(c => c switch
        {
            ' ' => new Glyph(4, new byte[4 * 9]),
            200 => new Glyph(0, []),
            _ => new Glyph(6, new byte[6 * 9]),
        }).ToList();
        return new Font(9, 0, 0, new byte[Font.ColorMapSize], glyphs);
    }

    private static byte[] B(string s) => Encoding.Latin1.GetBytes(s);

    private static string[] Lay(string text, int width) =>
        [.. NarrationLayout.Lay(TestFont(), B(text), width).Select(l => Encoding.Latin1.GetString(l.Text))];

    [Fact]
    public void LinesBreakBeforeTheWordThatOverflows()
    {
        Assert.Equal(["aaa bbb ", "ccc"], Lay("aaa bbb ccc", 45));          // the space stays on its line
        Assert.Equal(["aaaaa", "aaaaa"], Lay("aaaaaaaaaa", 30));            // a word alone is split
        Assert.Equal(["a", "\r", "\nb"], Lay("a\r\nb", 100));               // CR and LF each begin a line
        Assert.Equal(["ab"], Lay("abÈcd", 100));                       // a zero-width character ends the layout
        Assert.Equal("ab"u8.ToArray(), NarrationLayout.Drawn(B("%Ca\rb")));
        var heights = NarrationLayout.Lay(TestFont(), B("a\r\nb"), 100).Select(l => l.Height);
        Assert.Equal([9, 7, 9], heights);                                   // a line with nothing to draw is 7 high
    }

    private sealed class Input : ITextWindowInput
    {
        public List<string> Dismissed { get; } = [];
        public Queue<int> Slots { get; } = [];
        public List<string> Menus { get; } = [];

        public void WaitForDismiss(TextWindow window) => Dismissed.Add(Encoding.Latin1.GetString(window.Shown));

        public int ChooseItem(TextWindow window)
        {
            Menus.Add($"{Encoding.Latin1.GetString(window.Title)}: {string.Join("/", window.Items.Select(Encoding.Latin1.GetString))} @{window.MenuTop}");
            return window.Choose(Slots.Dequeue());
        }
    }

    private sealed class Typing : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window) { }
        public int ChooseItem(TextWindow window) => 1;
        public byte[] ReadLine(TextWindow window) => "Tyr"u8.ToArray();
    }

    [Fact]
    public void ALineIsReadFromTheHostOrNotAtAll()
    {
        Assert.Equal("Tyr"u8.ToArray(), new TextWindow(new Typing()).ReadLine());
        Assert.Throws<DarkSun.Core.Scripting.ScriptUnsupportedException>(() => new TextWindow(new Input()).ReadLine());
    }

    [Fact]
    public void PrintedTextShowsOnEndAndIsDismissed()
    {
        var input = new Input();
        var window = new TextWindow(input);
        window.Print(B("Hello, "), 0);
        window.PrintValue(42, 0);
        Assert.False(window.TextVisible);                                    // printing alone shows nothing
        window.Print(B("END"), 0);
        Assert.Equal(["Hello, 42"], input.Dismissed);
        Assert.True(window.TextVisible);                                     // the text stays on screen
        Assert.Empty(window.Buffer);
        window.Print(B("CLOSE"), 0);
        Assert.False(window.TextVisible);
    }

    [Fact]
    public void MenusTakeATitleThenItemsAndReturnTheChosenNumber()
    {
        var input = new Input();
        var window = new TextWindow(input);
        input.Slots.Enqueue(1);
        window.MenuLine(0, B("Talk"));
        window.MenuLine(1, B("A"));
        window.MenuLine(7, B("B"));                                         // the line number is not used
        Assert.Equal(2, window.MenuChoice());
        Assert.Equal(["Talk: A/B @0"], input.Menus);
        Assert.Empty(window.Items);

        input.Slots.Enqueue(0);
        Assert.Equal(1, window.YesNo());
        Assert.True(window.IsYesNo);
        input.Slots.Enqueue(1);
        Assert.Equal(0, window.YesNo());
        input.Slots.Enqueue(0);
        window.Continue();
        Assert.Equal($"{OriginalText.Get(OriginalMessage.PressContinue)}: Continue @0", input.Menus[^1]);
    }

    [Fact]
    public void MenusHoldTenItemsAndKeepTheirPagingPosition()
    {
        var input = new Input();
        var window = new TextWindow(input);
        window.AddLine(B("T"));
        for (var i = 0; i < 12; i++)
        {
            window.AddLine(B(i == 0 ? new string('x', 60) : $"i{i}"));
        }
        Assert.Equal(TextWindow.MaxItems, window.Items.Count);
        Assert.Equal(49, window.Items[0].Length);                            // a long item is cut to 49 characters
        window.PageMenu(1);
        Assert.Equal(5, window.MenuTop);
        Assert.Equal(6, window.Choose(0));
        Assert.Equal(0, window.Choose(5));
        input.Slots.Enqueue(0);
        window.ShowMenu();
        Assert.Equal(0, window.MenuTop);                                     // a menu opens at its first item
        Assert.Equal(5, window.MenuPage);                                    // the paging position is not reset (kept)
        window.AddLine(B("T2"));
        for (var i = 0; i < 7; i++)
        {
            window.AddLine(B($"j{i}"));
        }
        input.Slots.Enqueue(0);
        Assert.Equal(1, window.ShowMenu());                                  // the first item of the first page
        window.AddLine(B("T3"));
        for (var i = 0; i < 7; i++)
        {
            window.AddLine(B($"k{i}"));
        }
        window.PageMenu(1);                                                  // the stale position 5 plus 5 is cut to the seven items less five
        Assert.Equal(2, window.MenuTop);
        window.PageMenu(-1);
        Assert.Equal(0, window.MenuTop);
    }

    [Fact]
    public void TheBufferHolds1023CharactersAndHidesDebugText()
    {
        var input = new Input();
        var window = new TextWindow(input);
        window.Print(B(new string('a', 2000)), 0);
        Assert.Equal(TextWindow.BufferSize - 1, window.Buffer.Count);
        window.Print(B("CLOSE"), 0);
        window.Print(B("debug: x"), 0);
        window.Print(B("END"), 0);
        Assert.Empty(input.Dismissed);
    }
}
