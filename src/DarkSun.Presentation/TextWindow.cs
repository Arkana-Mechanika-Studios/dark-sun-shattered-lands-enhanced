using System.Text;
using DarkSun.Core.Scripting;
using DarkSun.Core.Text;

namespace DarkSun.Presentation;

/// <summary>What the text window waits on: the player dismissing the shown text, or choosing a menu item.</summary>
public interface ITextWindowInput
{
    /// <summary>Returns once the player has dismissed the text (Esc, Enter, Space or a click on it).</summary>
    void WaitForDismiss(TextWindow window);

    /// <summary>Returns the chosen item's number from 1 (<see cref="TextWindow.Choose"/> turns a slot into one).</summary>
    int ChooseItem(TextWindow window);

    /// <summary>Returns the line the player typed, without a terminator.</summary>
    byte[] ReadLine(TextWindow window) => throw new ScriptUnsupportedException("This host cannot ask the player to type a line.");

    /// <summary>The first line after a menu was shown (its title) changed; a menu window that is open draws the new title.</summary>
    // orig: sub_84F23 command 0 with DS:1F0D set: a title that differs from the old one is copied and the menu window (DS:4E5F0), when there is one, is shown again (sub_364D8)
    void TitleChanged(TextWindow window)
    {
    }

    /// <summary>A portrait number was set (command 1): the portrait is loaded and, with the window open, drawn at once.</summary>
    // orig: sub_84F23 command 1: sub_85F7F(picture)
    void PictureChanged(TextWindow window)
    {
    }

    /// <summary>The windows were closed ("CLOSE", or the end of the input dialog).</summary>
    // orig: sub_856F5 exe 0x7D655
    void Closed(TextWindow window)
    {
    }
}

/// <summary>
/// The script text window: printed text gathers in a 1 KB buffer and shows when a script prints "END" (then waits
/// for the player) or when a menu opens; "CLOSE" closes everything. A menu is a title and up to ten items, five shown
/// at a time; Continue and the yes/no question are menus too. Shown text stays on screen until it is replaced.
/// </summary>
// orig: the text window command routine sub_84F23 (overlay 185) and its wrappers in overlay 173: print exe 0x6B989,
// print number exe 0x6B9A6, new line exe 0x6B9D4, menu line exe 0x6B93B, menu choice exe 0x6BB7E, continue
// exe 0x6B785, yes/no exe 0x6B7BD, show picture exe 0x6B926, clear picture exe 0x6B900 (docs/TEXT_WINDOW.md);
// tests: TextWindowTests
// orig: sub_15ED2 exe 0xB2D2 (mapped by the gap audit: this reproduces it)
// orig: sub_85E84 exe 0x7DDE4 (mapped by the gap audit: this reproduces it)
public sealed class TextWindow(ITextWindowInput input) : IScriptText
{
    /// <summary>The bytes of printed text the window gathers before it shows them.</summary>
    public const int BufferSize = 1024;

    /// <summary>The most items a menu holds.</summary>
    public const int MaxItems = 10;

    /// <summary>The longest menu title, in bytes.</summary>
    public const int TitleLength = 50;

    /// <summary>The menu items shown at a time.</summary>
    public const int VisibleItems = 5;

    /// <summary>The lines of text shown at a time.</summary>
    public const int VisibleLines = 5;

    private const int MenuTopMask = 0xFF; // the first item shown is the paging position's low byte (a byte in the original)
    private const string DebugPrefix = "DEBUG";
    private static readonly byte[] End = "END"u8.ToArray();
    private static readonly byte[] Close = "CLOSE"u8.ToArray();
    private static readonly byte[] NewLineText = "\n"u8.ToArray();
    private static readonly byte[] ContinueTitle = Encoding.Latin1.GetBytes(OriginalText.Get(OriginalMessage.PressContinue)).ToArray();
    private static readonly byte[] ContinueItem = "Continue"u8.ToArray();
    private static readonly byte[] YesNoTitle = Encoding.Latin1.GetBytes(OriginalText.Get(OriginalMessage.AnswerYesNo)).ToArray();
    private static readonly byte[] Yes = "Yes"u8.ToArray();
    private static readonly byte[] No = "No"u8.ToArray();

    private readonly ITextWindowInput _input = input ?? throw new ArgumentNullException(nameof(input));
    private readonly List<byte> _buffer = [];

    /// <summary>Whether the window corrects the original's faults (<see cref="Core.GameplayMode.Fixed"/>; see <see cref="Core.OriginalFixes"/>).</summary>
    // C: the host sets it from the game's mode; Classic by default
    public Core.GameplayMode Mode { get => ModeSource?.Invoke() ?? _mode; set => _mode = value; }

    /// <summary>Where <see cref="Mode"/> comes from when set: the running game's mode (the host sets it); otherwise the value set last.</summary>
    public Func<Core.GameplayMode>? ModeSource { get; set; }

    private Core.GameplayMode _mode;
    private readonly List<byte[]> _items = [];
    private bool _nextLineIsTitle = true;

    /// <summary>The text the window shows: what the buffer held when it was last shown.</summary>
    public byte[] Shown { get; private set; } = [];

    /// <summary>The first shown line (scrolling).</summary>
    public int TopLine { get; private set; }

    /// <summary>Whether the text is on screen.</summary>
    public bool TextVisible { get; private set; }

    /// <summary>Whether the menu is on screen.</summary>
    public bool MenuVisible { get; private set; }

    /// <summary>The portrait number (0: the empty frame).</summary>
    public int Picture { get; private set; }

    /// <summary>The printed text gathered since it was last shown.</summary>
    public IReadOnlyList<byte> Buffer => _buffer;

    /// <summary>Whether "END" would show something: the buffer holds text.</summary>
    // orig: sub_84F23 command 2: strlen of the buffer 0 skips the whole branch
    public bool EndShowsText => _buffer.Count > 0;

    /// <summary>The menu's title: the first line after a menu was started.</summary>
    public byte[] Title { get; private set; } = [];

    /// <summary>The menu's items.</summary>
    public IReadOnlyList<byte[]> Items => _items;

    /// <summary>The first item shown (the menu opens at its first page).</summary>
    // orig: the byte DS:5502, set to 0 as a menu opens (sub_84F23 command 3) and to the paging position by the paging keys and arrows
    public int MenuTop { get; private set; }

    /// <summary>The paging position of the menu arrows and keys.</summary>
    // orig: the word DS:1F0B: moved by five by the arrows (sub_85A5A, controls 0x82F and 0x830) and copied to DS:5502
    // BUG: the paging position is never reset, so the first paging of a menu starts from where the previous menu left it (kept)
    public int MenuPage { get; private set; }

    /// <summary>Whether this menu is the yes/no question (Y and N then choose).</summary>
    public bool IsYesNo => Encoding.Latin1.GetString(Title).Equals(OriginalText.Get(OriginalMessage.AnswerYesNo), StringComparison.OrdinalIgnoreCase);

    /// <summary>Print: "CLOSE" closes the windows, "END" shows the gathered text and waits, anything else is gathered.</summary>
    /// <param name="mode">not read by the original</param>
    public void Print(ReadOnlySpan<byte> text, int mode)
    {
        if (text.SequenceEqual(Close))
        {
            CloseAll();
        }
        else if (text.SequenceEqual(End))
        {
            if (Display())
            {
                _input.WaitForDismiss(this);
                _buffer.Clear();
            }
        }
        else
        {
            Append(text);
        }
    }

    /// <summary>Gathers a number's digits as text.</summary>
    /// <param name="value">the number</param>
    /// <param name="mode">not read by the original</param>
    public void PrintValue(int value, int mode) =>
        Append(Encoding.Latin1.GetBytes(value.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Gathers a line break.</summary>
    public void NewLine() => Append(NewLineText);

    /// <summary>Shows the one-item "Continue" menu and waits for the choice.</summary>
    public void Continue()
    {
        AddLine(ContinueTitle);
        AddLine(ContinueItem);
        ShowMenu();
    }

    /// <summary>Asks the yes/no question as a menu: 1 for yes, 0 for no.</summary>
    public int YesNo()
    {
        AddLine(YesNoTitle);
        AddLine(Yes);
        AddLine(No);
        return ShowMenu() == 1 ? 1 : 0;
    }

    /// <summary>Sets the portrait the window shows (0 for the empty frame).</summary>
    /// <param name="picture">the portrait number</param>
    public void ShowPicture(int picture)
    {
        Picture = picture;
        _input.PictureChanged(this);
    }

    public void ClearPicture()
    {
        Picture = 0;
        _input.PictureChanged(this);
    }

    /// <param name="line">not read by the original: only the order of the calls matters</param>
    public void MenuLine(int line, ReadOnlySpan<byte> text) => AddLine(text);

    public int MenuChoice() => ShowMenu();

    /// <summary>The line the player types in the input dialog (the ReadText opcode).</summary>
    // orig: sub_74975 exe 0x6B5E5
    // the dialog ends with sub_856F5 (the windows closed and the gathered text given up; the items, the portrait number and the page are kept)
    public byte[] ReadLine()
    {
        try
        {
            return _input.ReadLine(this);
        }
        finally
        {
            CloseWindows();
            _input.Closed(this);
        }
    }

    /// <summary>Command 0: the first line after a menu is shown is the next menu's title, the others its items.</summary>
    public void AddLine(ReadOnlySpan<byte> text)
    {
        if (_items.Count >= MaxItems)
        {
            return;
        }
        if (_nextLineIsTitle)
        {
            _nextLineIsTitle = false;
            var title = text[..Math.Min(text.Length, TitleLength)].ToArray();
            // orig: an unchanged title is not copied and the menu window is not shown again
            if (!title.AsSpan().SequenceEqual(Title))
            {
                Title = title;
                _input.TitleChanged(this);
            }
            return;
        }
        // C: an item longer than 50 characters is cut to 49
        _items.Add(text.Length > TitleLength ? text[..(TitleLength - 1)].ToArray() : text.ToArray());
    }

    /// <summary>Command 3: shows the text and the menu, waits for a choice and returns its number from 1.</summary>
    public int ShowMenu()
    {
        _nextLineIsTitle = true;
        ShowText();
        MenuVisible = true;
        MenuTop = 0;
        // FIX(sub_84F23-paging-not-reset): the paging position starts again at the first page with each menu
        if (Mode == Core.GameplayMode.Fixed)
        {
            MenuPage = 0;
        }
        var chosen = _input.ChooseItem(this);
        _buffer.Clear();
        _items.Clear();
        return chosen;
    }

    /// <summary>The number of the item in a visible slot (0..4), or 0 for an empty slot.</summary>
    public int Choose(int slot) => slot is >= 0 and < VisibleItems && MenuTop + slot < _items.Count ? MenuTop + slot + 1 : 0;

    /// <summary>Pages the menu by five items: the paging position moves by five within the items and the first item shown is the position.</summary>
    // orig: sub_85A5A controls 0x82F (up: DS:1F0B less 5, not below 0) and 0x830 (down: DS:1F0B plus 5, not above the item count less 5, and not below 0); DS:5502 = the low byte
    public void PageMenu(int direction)
    {
        if (direction < 0)
        {
            MenuPage = Math.Max(0, MenuPage - VisibleItems);
        }
        else
        {
            MenuPage += VisibleItems;
            if (_items.Count - VisibleItems < MenuPage)
            {
                MenuPage = Math.Max(0, _items.Count - VisibleItems);
            }
        }
        MenuTop = MenuPage & MenuTopMask;
    }

    /// <summary>Scrolls the shown text; refused when the new first line would leave the text.</summary>
    public void Scroll(int lines, int lineCount)
    {
        var top = TopLine + lines;
        if (top >= 0 && top < lineCount)
        {
            TopLine = top;
        }
    }

    public bool CanScrollUp => TopLine > 0;

    public bool CanScrollDown(int lineCount) => lineCount - 1 > TopLine + VisibleLines - 1;

    public bool CanPageUp => MenuTop > 0;

    public bool CanPageDown => _items.Count - VisibleItems > MenuTop;

    private void Append(ReadOnlySpan<byte> text)
    {
        // C: the buffer holds 1023 characters; the rest is dropped
        var room = Math.Max(0, BufferSize - 1 - _buffer.Count);
        _buffer.AddRange(text[..Math.Min(text.Length, room)].ToArray());
    }

    /// <summary>"END": closes an empty menu and shows the gathered text; true when there is text to wait on.</summary>
    private bool Display()
    {
        if (_items.Count == 0 && MenuVisible)
        {
            MenuVisible = false;
        }
        return ShowText();
    }

    private bool ShowText()
    {
        // C: text beginning with "DEBUG" (any case) shows only in the original's debugging mode
        if (_buffer.Count >= DebugPrefix.Length && Encoding.Latin1.GetString([.. _buffer.Take(DebugPrefix.Length)]).Equals(DebugPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (TextVisible || _buffer.Count > 0)
        {
            TextVisible = true;
            Shown = [.. _buffer];
            TopLine = 0;
        }
        return _buffer.Count > 0;
    }

    // orig: close-all sub_856F5 (overlay 185)
    private void CloseAll()
    {
        CloseWindows();
        _items.Clear();
        Picture = 0;
        _input.Closed(this);
    }

    /// <summary>The windows are freed and the gathered text given up, as every caller of the original's dialog end does (a teleport, a region change, the end of combat).</summary>
    // orig: sub_856F5 (overlay 185); the items, the portrait number and the page are kept, as for the input dialog's close
    public void EndDialogs()
    {
        var open = TextVisible || MenuVisible;
        CloseWindows();
        if (open)
        {
            _input.Closed(this);
        }
    }

    // orig: sub_856F5: the windows are freed, the gathered text given up and the next menu line is a title again
    private void CloseWindows()
    {
        TextVisible = false;
        MenuVisible = false;
        Shown = [];
        _buffer.Clear();
        _nextLineIsTitle = true;
    }
}
