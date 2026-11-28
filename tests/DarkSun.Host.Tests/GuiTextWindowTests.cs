using System.Text;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The script text window on the GUI stack (GuiTextWindow: WIND 3007 text, 3008 menu and 3500 input dialog with the callbacks of overlay 185) over the player's game: the keys and clicks go through the
/// stack's input queue and poll as the SDL host feeds them, one event at a time (the callbacks flush the queue after each message, as the original's do).
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class GuiTextWindowTests
{
    // the USB scan codes SdlInput turns into the BIOS key words
    private const int Digit1 = 30, Digit2 = 31, Enter = 40, Esc = 41, Space = 44, KeyA = 4, KeyB = 5, SdlKeyN = 17, KeyY = 28, Home = 74, PageUp = 75, End = 77, PageDown = 78, Down = 81, Up = 82;

    private sealed class Rig : ITextWindowInput, IGuiTextWindowHost
    {
        private readonly Queue<Action> _script = new();

        public Rig(string folder)
        {
            Stack = GuiStack.Create(GuiGameResources.Open(folder));
            var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
            var palette = Palette.Read(shared.ReadChunk(Palette.PaletteType, 1)!);
            for (var index = 0; index < Palette.Colors; index++)
            {
                Stack.Dac.Write(index, palette[index].Red, palette[index].Green, palette[index].Blue);
            }
            Windows = new GuiTextWindow(Stack, TextWindowArt.Load(GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF"))), shared), this);
            Text = new TextWindow(this);
            Windows.Attach(Text);
            Input = new SdlInput(Stack.Input);
        }

        public GuiStack Stack { get; }

        public GuiTextWindow Windows { get; }

        public TextWindow Text { get; }

        public SdlInput Input { get; }

        public int Redraws { get; private set; }

        /// <summary>What is queued to happen, one action for each pass of the loop.</summary>
        public void Then(params Action[] actions)
        {
            foreach (var action in actions)
            {
                _script.Enqueue(action);
            }
        }

        public Action Key(int scancode) => () =>
        {
            Input.Key(scancode, 0, true);
            Input.Key(scancode, 0, false);
        };

        public Action Click(int x, int y) => () =>
        {
            Input.Move(x, y);
            Input.Button(ButtonLeft, true, x, y);
            Input.Button(ButtonLeft, false, x, y);
        };

        private void Pass()
        {
            if (_script.Count > 0)
            {
                _script.Dequeue()();
            }
            else
            {
                throw new TimeoutException("The window waits and nothing more was scripted.");
            }
            Stack.Step();
        }

        public void WaitForDismiss(TextWindow window)
        {
            Windows.Show(window);
            while (Windows.Waiting)
            {
                Pass();
            }
        }

        public int ChooseItem(TextWindow window)
        {
            Windows.ShowMenu(window);
            while (Windows.Selected < 0)
            {
                Pass();
            }
            return Windows.Finish();
        }

        public byte[] ReadLine(TextWindow window)
        {
            Windows.ShowDialog(window);
            while (!Windows.DialogAccepted)
            {
                Pass();
            }
            return Windows.DialogLine();
        }

        public void TitleChanged(TextWindow window) => Windows.TitleChanged();

        public void PictureChanged(TextWindow window) => Windows.Picture(window.Picture);

        public void Closed(TextWindow window) => Windows.Close();

        public void RedrawBehind()
        {
            Redraws++;
            Array.Clear(Stack.Screen.Pixels);
            Array.Clear(Stack.Screen.Covered);
        }

        public void Refresh() => Stack.Display.Present();

        public string BoxText()
        {
            var buffer = new byte[1024];
            Stack.Manager.GetEditText(Windows.TextWindowOpen!, GuiTextWindow.TextBox, buffer, 1023);
            return Encoding.Latin1.GetString(buffer, 0, Array.IndexOf(buffer, (byte)0));
        }

        public GuiEbox Box() => Windows.TextWindowOpen!.FindEbox(GuiTextWindow.TextBox, Stack.Errors)!;

        public bool Enabled(GuiOpenWindow window, int control) => (window.Controls.Button(control)!.Status & 2) == 0;

        public void Say(string text, string end = "END")
        {
            Text.Print(Encoding.Latin1.GetBytes(text), 0);
            Text.Print(Encoding.Latin1.GetBytes(end), 0);
        }

        public void Menu(string title, params string[] items)
        {
            Text.MenuLine(0, Encoding.Latin1.GetBytes(title));
            for (var i = 0; i < items.Length; i++)
            {
                Text.MenuLine(i + 1, Encoding.Latin1.GetBytes(items[i]));
            }
        }
    }

    private static Rig? Open()
    {
        var folder = GameDirectory.Locate();
        return folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")) || !File.Exists(Path.Combine(folder, "GPLDATA.GFF")) ? null : new Rig(folder);
    }

    private const string Long = "One. Two. Three. Four. Five. Six. Seven. Eight. Nine. Ten. Eleven. Twelve. Thirteen. Fourteen. Fifteen. Sixteen. Seventeen. Eighteen. Nineteen. Twenty. " +
        "Twenty-one. Twenty-two. Twenty-three. Twenty-four. Twenty-five. Twenty-six. Twenty-seven. Twenty-eight. Twenty-nine. Thirty. Thirty-one. Thirty-two. Thirty-three. Thirty-four.";

    [Theory]
    [InlineData(Enter)]
    [InlineData(Esc)]
    [InlineData(Space)]
    public void ShownTextIsInTheTextBoxAndTheDismissKeysEndTheWait(int key)
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(rig.Key(key));
        rig.Say("Welcome, heroes.");
        Assert.False(rig.Windows.Waiting);
        // the window stays up with its text until it is replaced or closed; the shown buffer was handed to the box
        Assert.NotNull(rig.Windows.TextWindowOpen);
        Assert.Equal("Welcome, heroes.", rig.BoxText());
        Assert.Null(rig.Windows.MenuWindowOpen);
        Assert.Equal(GuiTextWindow.TextTemplate, (int)rig.Windows.TextWindowOpen!.Id);
    }

    [Fact]
    public void AClickOnTheTextEndsTheWaitAndAClickOnAnArrowDoesNot()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(rig.Click(310, 30), () => Assert.True(rig.Windows.Waiting, "dismissed by the arrow click"), () => Assert.Equal(5, rig.Box().SelectedLine), rig.Click(100, 30));
        rig.Say(Long);
        // the first click was on the (enabled) down arrow: it scrolled five lines and did not dismiss; the second, on the text, did
        Assert.False(rig.Windows.Waiting);
        Assert.Equal(5, rig.Box().SelectedLine);
    }

    [Fact]
    public void TheTextScrollsWithTheKeysAndTheArrowsFollow()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        var lines = 0;
        rig.Then(
            rig.Key(Down), () => Assert.Equal(1, rig.Box().SelectedLine),
            rig.Key(PageDown), () => Assert.Equal(6, rig.Box().SelectedLine),
            rig.Key(Up), () => Assert.Equal(5, rig.Box().SelectedLine),
            rig.Key(PageUp), () => Assert.Equal(0, rig.Box().SelectedLine),
            rig.Key(End), () =>
            {
                var box = rig.Box();
                lines = box.LineHeights.Count;
                // the end scrolls so that the last line is the first shown line's neighbour: the last line is visible and the down arrow is disabled
                box.VisibleRange(out _, out var last);
                Assert.Equal(lines - 1, last);
            },
            rig.Key(Home), () => Assert.Equal(0, rig.Box().SelectedLine),
            rig.Key(Enter));
        rig.Say(Long);
        Assert.False(rig.Windows.Waiting);
    }

    [Fact]
    public void TheUpArrowIsDisabledAtTheTopAndTheDownArrowAtTheEnd()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(
            () =>
            {
                var window = rig.Windows.TextWindowOpen!;
                Assert.False(rig.Enabled(window, GuiTextWindow.ScrollUp));
                Assert.True(rig.Enabled(window, GuiTextWindow.ScrollDown));
            },
            rig.Key(PageDown),
            () => Assert.True(rig.Enabled(rig.Windows.TextWindowOpen!, GuiTextWindow.ScrollUp)),
            rig.Key(Enter));
        rig.Say(Long);
        rig.Then(rig.Key(Enter));
        rig.Say("Short.");
        // a text that fits needs neither arrow
        Assert.False(rig.Enabled(rig.Windows.TextWindowOpen!, GuiTextWindow.ScrollUp));
        Assert.False(rig.Enabled(rig.Windows.TextWindowOpen!, GuiTextWindow.ScrollDown));
    }

    [Fact]
    public void AnArrowThatBecomesEnabledIsDrawnAtOnce()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        byte[] Arrow() => [.. Enumerable.Range(4, 14).SelectMany(y => Enumerable.Range(305, 14).Select(x => rig.Stack.Screen.Pixels[y * 320 + x]))];
        byte[]? before = null;
        rig.Then(
            () => before = Arrow(),
            rig.Key(PageDown),
            () => Assert.NotEqual(before, Arrow()),
            rig.Key(Enter));
        rig.Say(Long);
    }

    [Fact]
    public void AnEndWithNothingGatheredDoesNotWait()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Text.Print("END"u8, 0);
        Assert.False(rig.Windows.Waiting);
        Assert.Null(rig.Windows.TextWindowOpen);
    }

    [Theory]
    [InlineData(Digit1, 1)]
    [InlineData(Digit2, 2)]
    public void AKeyChoosesAShownItemAndTheTextStaysUp(int key, int answer)
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(rig.Key(key));
        rig.Text.Print("Choose."u8, 0);
        rig.Menu("What now?", "First", "Second", "Third");
        Assert.Equal(answer, rig.Text.MenuChoice());
        Assert.NotNull(rig.Windows.MenuWindowOpen);
        Assert.NotNull(rig.Windows.TextWindowOpen);
        Assert.False(rig.Windows.Waiting);
        Assert.Equal("Choose.", rig.BoxText());
    }

    [Fact]
    public void AClickChoosesTheItemUnderIt()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        // the item buttons are 8 rows apart from the menu window's row 13 (y 153 on the screen)
        rig.Then(rig.Click(40, 140 + 13 + 8 + 3));
        rig.Menu("Pick", "A", "B", "C");
        Assert.Equal(2, rig.Text.MenuChoice());
    }

    [Fact]
    public void TheMenuTitleIsDrawnInCapitalsAndTheItemsAreTheButtonsLabels()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(rig.Key(Digit1));
        rig.Menu("Pick one", "alpha", "beta");
        rig.Text.MenuChoice();
        var menu = rig.Windows.MenuWindowOpen!;
        Assert.Equal("alpha", menu.Controls.Button(GuiTextWindow.FirstItem)!.Label.TrimEnd('\0'));
        Assert.Equal("beta", menu.Controls.Button(GuiTextWindow.FirstItem + 1)!.Label.TrimEnd('\0'));
        // the items that are not there are empty and disabled
        Assert.Equal(string.Empty, menu.Controls.Button(GuiTextWindow.FirstItem + 2)!.Label.TrimEnd('\0'));
        Assert.False(rig.Enabled(menu, GuiTextWindow.FirstItem + 2));
        Assert.True(rig.Enabled(menu, GuiTextWindow.FirstItem));
        Assert.Equal("PICK ONE", Encoding.Latin1.GetString(rig.Text.Title));
    }

    [Theory]
    [InlineData(KeyY, 1)]
    [InlineData(SdlKeyN, 0)]
    public void TheYesNoKeysAnswerTheQuestion(int key, int answer)
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(rig.Key(key));
        Assert.Equal(answer, rig.Text.YesNo());
    }

    [Fact]
    public void AMenuOfMoreThanFiveItemsPagesWithTheArrowKeysAndTheArrowButtons()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Menu("Many", "i1", "i2", "i3", "i4", "i5", "i6", "i7");
        var menu = () => rig.Windows.MenuWindowOpen!;
        rig.Then(
            () =>
            {
                Assert.False(rig.Enabled(menu(), GuiTextWindow.PageUp));
                Assert.True(rig.Enabled(menu(), GuiTextWindow.PageDown));
                Assert.Equal(0, rig.Text.MenuTop);
            },
            rig.Key(Down),
            () =>
            {
                // the seven items less five: the page is cut to the second item
                Assert.Equal(2, rig.Text.MenuTop);
                Assert.True(rig.Enabled(menu(), GuiTextWindow.PageUp));
                Assert.False(rig.Enabled(menu(), GuiTextWindow.PageDown));
                Assert.Equal("i3", menu().Controls.Button(GuiTextWindow.FirstItem)!.Label.TrimEnd('\0'));
            },
            rig.Click(311, 150),
            () => Assert.Equal(0, rig.Text.MenuTop),
            rig.Key(Down),
            rig.Key(Digit1));
        Assert.Equal(3, rig.Text.MenuChoice());
    }

    [Fact]
    public void AMenuOfFiveItemsOrFewerScrollsTheTextWithTheArrowKeys()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Text.Print(Encoding.Latin1.GetBytes(Long), 0);
        rig.Menu("Few", "a", "b");
        rig.Then(
            rig.Key(Down),
            () => Assert.Equal(1, rig.Box().SelectedLine),
            rig.Key(PageDown),
            () => Assert.Equal(6, rig.Box().SelectedLine),
            rig.Key(Digit1));
        Assert.Equal(1, rig.Text.MenuChoice());
    }

    [Fact]
    public void TheInputDialogTakesTheTypedLineAndClosesEveryWindow()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(rig.Key(KeyA), rig.Key(KeyB), rig.Key(Enter));
        rig.Text.Print("Your name?"u8, 0);
        var line = rig.Text.ReadLine();
        Assert.Equal("ab", Encoding.Latin1.GetString(line));
        // the dialog ends with the full close: no window is left and the screen behind is drawn again
        Assert.Null(rig.Windows.TextWindowOpen);
        Assert.Null(rig.Windows.DialogWindowOpen);
        Assert.False(rig.Windows.Open);
        Assert.True(rig.Redraws > 0);
    }

    [Fact]
    public void CloseClosesTheWindowsAndForgetsTheText()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(rig.Key(Enter));
        rig.Say("Text.");
        var before = rig.Redraws;
        rig.Text.Print("CLOSE"u8, 0);
        Assert.False(rig.Windows.Open);
        Assert.True(rig.Redraws > before);
        Assert.False(rig.Text.TextVisible);
        Assert.Empty(rig.Stack.Windows.Windows);
    }

    [Fact]
    public void TheNextTextReplacesTheShownTextInTheSameWindow()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(rig.Key(Enter), rig.Key(Enter));
        rig.Say("First.");
        var window = rig.Windows.TextWindowOpen;
        rig.Say("Second.");
        Assert.Same(window, rig.Windows.TextWindowOpen);
        Assert.Equal("Second.", rig.BoxText());
        Assert.Single(rig.Stack.Windows.Windows);
    }

    [Fact]
    public void ThePortraitFollowsTheNumberTheScriptShows()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Then(rig.Key(Enter));
        rig.Text.ShowPicture(0);
        rig.Say("Hello.");
        var window = rig.Windows.TextWindowOpen!;
        // the portrait's place in the window is inside its frame, whose button (0x82A) is the window's own control
        Assert.NotNull(window.Controls.Button(0x82A));
        Assert.Equal(0, window.Controls.Button(0x82A)!.Status & 2);
    }
}
