using DarkSun.Core.Scripting;

namespace DarkSun.Core.Frontend;

/// <summary>Where a window template comes from: the WIND resource of the game's archives, built into a window with its entries and its own picture record.</summary>
// the routine it stands for (replaced.csv: GffArchive.TryFind / ReadChunk for type 'WIND'): sub_6BC2B exe 0x620DB, vm_resource_read('WIND', id)
public interface IWindowTemplates
{
    /// <summary>The window of a template, or null when the game has no such resource (or it cannot be read).</summary>
    /// <param name="id">the WIND resource id (a word)</param>
    GuiOpenWindow? Read(int id);
}

/// <summary>
/// Opening a window: the wait cursor is chosen, the template is read, the window is built at a position (its controls are loaded and set up), it gets its message callback and is
/// shown.
/// </summary>
/// <typeparam name="TBitmap">the host's bitmap type (the cursor's)</typeparam>
/// <param name="cursor">the cursor selector, which shows the wait cursor</param>
/// <param name="templates">the window templates</param>
/// <param name="windows">the window list the builder puts the window in</param>
/// <param name="build">what the builder works through</param>
/// <param name="manager">the GUI manager, which shows the window</param>
/// <param name="errors">the GUI error state a failed build is taken from</param>
/// <param name="fatal">the host's fatal-error exit, called with the message number; the default throws</param>
// orig: sub_6BCD2 exe 0x62182 (Open) and sub_6BC5D exe 0x6210D (Place), both matched (ovl_166/sub_6bbad_sub_6be8e_night_group.c); the callees are sub_6C103 (CursorSelector.Select),
// sub_6BC2B (IWindowTemplates), sub_3617E (GuiWindowList.Build), sub_6BD86 (replaced: the GUI error is taken), sub_36BA7 (GuiWindowCallbacks.SetMessageCallback), sub_364D8
// (GuiManager.ShowWindow) and sub_6B0B8 (the fatal exit, replaced.csv); tests: WindowOpenerTests
public sealed class WindowOpener<TBitmap>(CursorSelector<TBitmap> cursor, IWindowTemplates templates, GuiWindowList windows, GuiWindowBuildServices build, GuiManager manager,
    GuiErrorState errors, Action<int>? fatal = null)
    where TBitmap : class
{
    /// <summary>The resource id and kind of the wait cursor (the high word 1 of 0x1177A names the ICON kind).</summary>
    // orig: sub_6C103(0x1177AL): the resource 0x177A, the kind 1
    public const int WaitCursor = 0x177A;

    /// <summary>The message the fatal exit shows when a window cannot be made.</summary>
    // C: the text of message 0xDAE is not read here; it only reaches the fatal exit
    public const int OpenFailedMessage = 0xDAE;

    private readonly CursorSelector<TBitmap> _cursor = cursor ?? throw new ArgumentNullException(nameof(cursor));
    private readonly IWindowTemplates _templates = templates ?? throw new ArgumentNullException(nameof(templates));
    private readonly GuiWindowList _windows = windows ?? throw new ArgumentNullException(nameof(windows));
    private readonly GuiWindowBuildServices _build = build ?? throw new ArgumentNullException(nameof(build));
    private readonly GuiManager _manager = manager ?? throw new ArgumentNullException(nameof(manager));
    private readonly GuiErrorState _errors = errors ?? throw new ArgumentNullException(nameof(errors));
    private readonly Action<int> _fatal = fatal ?? (message => throw new ScriptFatalException($"Fatal error, message 0x{message:X}: a window could not be opened."));

    /// <summary>
    /// Makes a window of a template, puts it on the screen at a position and gives it a message callback. A template that is missing, a build that fails, a callback that is
    /// refused or a show that fails ends in the fatal exit.
    /// </summary>
    /// <param name="template">the WIND resource id</param>
    /// <param name="x">the window's left edge</param>
    /// <param name="y">the window's top edge</param>
    /// <param name="callback">the window's message callback, or null</param>
    /// <returns>the window, or null (after the host's fatal exit returned)</returns>
    // orig: sub_6BCD2 exe 0x62182 matched: sub_6C103(0x1177A); the template; sub_6BC5D at the position; sub_36BA7 with the callback; sub_364D8; the first nonzero answer (or the missing
    // template) goes to sub_6B0B8(0xDAE) and the routine answers null
    // C: the tests are `a == 0 || b != 0 || c != 0 || d != 0` in that order, so a later step runs only when the earlier ones succeeded
    public GuiOpenWindow? Open(int template, int x, int y, Func<GuiMessage, int>? callback)
    {
        _cursor.Select(WaitCursor, 1);
        var window = _templates.Read((ushort)template);
        if (window is not null && Place(window, x, y) == 0 && GuiWindowCallbacks.SetMessageCallback(window, callback) == 0 && _manager.ShowWindow(window) == 0)
        {
            return window;
        }
        _fatal(OpenFailedMessage);
        return null;
    }

    /// <summary>Builds a window at a position (its controls are loaded and set up).</summary>
    /// <param name="window">the window, or null</param>
    /// <param name="x">the window's left edge</param>
    /// <param name="y">the window's top edge</param>
    /// <returns>-1 for no window, else the builder's answer: 0, or -1 when it failed</returns>
    // orig: sub_6BC5D exe 0x6210D matched: a null window answers -1; sub_3617E builds it and a nonzero answer calls sub_6BD86, which takes the GUI error (sub_35772)
    // DIVERGENCE: sub_6BD86 is replaced by the typed host windows and exceptions (replaced.csv); its one effect on shared state, the GUI error being cleared, is kept
    public int Place(GuiOpenWindow? window, int x, int y)
    {
        if (window is null)
        {
            return -1;
        }
        var answer = _windows.Build(window, x, y, _build);
        if (answer != 0)
        {
            _errors.Take(out _, out _);
        }
        return answer;
    }
}
